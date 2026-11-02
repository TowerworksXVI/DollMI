using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DollMI.Core.Migoto;

namespace DollMI.Core.Library;

/// <summary>
/// The mod library, and the single view the UI renders. There is no index and no state file: the library IS
/// the host's <c>Mods\</c> folder, one immediate subfolder per mod, and a mod's on/off state is its folder
/// NAME — the host's ini excludes everything under the disabled prefix, so a rename is the whole toggle. That
/// makes the filesystem the only authority: nothing can fall out of sync with it, and a mod dropped in by
/// hand shows up like any other.
///
/// <para>Two folders whose names differ only by the prefix (or by case) claim one mod. Routing a toggle or a
/// delete to an arbitrary one would act on a folder the card doesn't describe, so they are marked
/// <see cref="LibraryStatus.Duplicate"/> and both operations refuse until one remains.</para>
///
/// UI-free by design (it links no UI framework): the front-end calls it.
/// </summary>
public sealed class ModLibrary
{
    /// <summary>The folder-name prefix this app writes to turn a mod off.</summary>
    public const string DisabledPrefix = "DISABLED_";

    /// <summary>What the host ini's <c>exclude_recursive = DISABLED*</c> skips: any name starting with this,
    /// in any case (3DMigoto compiles the glob caseless). A folder reads as off exactly when the host skips
    /// it, so a hand-named <c>DISABLEDthing</c> or <c>disabled thing</c> shows off like the app's own.</summary>
    private const string HostExcludeStem = "DISABLED";

    /// <summary>What may sit between the stem and the mod's own name in a hand-made disabled folder.</summary>
    private static readonly char[] StemSeparators = { '_', ' ', '-', '.' };

    private readonly string _modsDir;

    /// <summary>The library in the bundled host's mods folder — the real-use constructor.</summary>
    public ModLibrary() : this(MigotoHost.ModsDir) { }

    /// <summary>The library in an explicit mods folder — the seam the tests drive against a temp dir.</summary>
    public ModLibrary(string modsDir) => _modsDir = modsDir;

    /// <summary>The mods folder this library reads and writes.</summary>
    public string ModsDir => _modsDir;

    // ----------------------------------------------------------------- names

    /// <summary>True when the host skips a folder by this name, which is when the app shows it off.</summary>
    public static bool IsDisabled(string folderName) =>
        folderName.StartsWith(HostExcludeStem, StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder name reduced to the mod's identity: the name with the disabled stem and the
    /// separators after it stripped, so a mod keeps one key across a toggle and <c>DISABLED thing</c> is the
    /// same mod as <c>thing</c>. The stem is stripped until none remains, so a folder that somehow carries it
    /// twice reads as the same mod as one carrying it once — otherwise a doubled prefix would key a mod under
    /// a name that still says DISABLED, and a toggle would build a third one.</summary>
    public static string KeyOf(string folderName)
    {
        string s = folderName;
        while (IsDisabled(s)) s = s[HostExcludeStem.Length..].TrimStart(StemSeparators);
        return s;
    }

    /// <summary>The folder name a mod with this key must carry to be in the given state.</summary>
    public static string FolderNameFor(string key, bool enabled) => enabled ? key : DisabledPrefix + key;

    // ----------------------------------------------------------------- derive

    /// <summary>The single read the UI renders: the sorted, render-ready cards, derived from the mod folders
    /// alone. Active mods first, then by character and name. Nothing is persisted, and nothing on disk is
    /// touched — this is strictly a read.</summary>
    public IReadOnlyList<LibraryEntry> Cards()
    {
        var byKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in EnumerateModDirs())
        {
            string key = KeyOf(Path.GetFileName(dir));
            if (key.Length == 0) continue;                   // a folder named exactly the prefix names no mod
            if (!byKey.TryGetValue(key, out var dirs)) byKey[key] = dirs = new List<string>();
            dirs.Add(dir);
        }

        var cards = new List<LibraryEntry>();
        foreach (var (key, dirs) in byKey)
        {
            // The first folder is the card's own; a second claiming the same key makes routing ambiguous, so
            // the card reports the hazard and names every folder rather than picking one by enumeration order.
            var entry = FromFolder(key, dirs[0]);
            if (dirs.Count > 1)
            {
                entry.Status = LibraryStatus.Duplicate;
                entry.DuplicateFolders = dirs;
            }
            cards.Add(entry);
        }

        return LibraryOrder.Sort(cards, e => e, LibrarySort.ActiveFirst);
    }

    /// <summary>Build a card from one mod folder: its state from the folder name, its display metadata from
    /// the mod's own sidecar when it ships one, else the folder name.</summary>
    internal static LibraryEntry FromFolder(string key, string modDir)
    {
        var meta = ModSidecar.Read(modDir);
        bool enabled = !IsDisabled(Path.GetFileName(modDir));

        string preview = "";
        if (!string.IsNullOrEmpty(meta?.Preview))
        {
            string cand = Path.Combine(modDir, Path.GetFileName(meta!.Preview!));
            if (File.Exists(cand)) preview = cand;
        }

        return new LibraryEntry
        {
            Key = key,
            Name = Trimmed(meta?.Name) ?? key,
            Version = Trimmed(meta?.Version) ?? "",
            Author = Trimmed(meta?.Author) ?? "",
            Description = Trimmed(meta?.Description) ?? "",
            Character = Trimmed(meta?.Character) ?? "",
            Outfit = Trimmed(meta?.Outfit) ?? "",
            Preview = preview,
            RequiresGpuSkinning = meta?.RequiresGpuSkinning == true,
            ModDir = modDir,
            Enabled = enabled,
            Status = enabled ? LibraryStatus.Active : LibraryStatus.Off,
        };
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The immediate mod folders — strictly READ-ONLY. Skips every <c>.</c>-prefixed folder: an
    /// imported mod can never be named that (the importer strips leading dots), so a dot-folder here belongs
    /// to some tool rather than to a mod. Never mutates the filesystem, so a lock-free read cannot disturb an
    /// import running under the lock.</summary>
    internal IEnumerable<string> EnumerateModDirs()
    {
        if (!Directory.Exists(_modsDir)) yield break;
        foreach (var dir in Directory.GetDirectories(_modsDir))
            if (!Path.GetFileName(dir).StartsWith('.'))
                yield return dir;
    }

    /// <summary>Discard whatever a crash-interrupted import left staged — the mutating prelude every locked
    /// library op shares. Exposed so a front-end can run it as a startup prelude BEFORE the first read-only
    /// <see cref="Cards"/> build. Callers MUST hold the loader lock — recovery is a mutation.</summary>
    public void RecoverInterruptedSwaps() => LibrarySwap.Recover(_modsDir);

    // ----------------------------------------------------------------- toggle

    /// <summary>Why a <see cref="SetEnabled"/> did or didn't happen.</summary>
    public enum ToggleOutcome { Changed, AlreadySet, NotInLibrary, Duplicate, RenameFailed }

    /// <summary>The honest result of a toggle: the outcome, plus a detail line for the failing cases.</summary>
    public readonly record struct ToggleResult(ToggleOutcome Outcome, string? Detail)
    {
        public bool Ok => Outcome is ToggleOutcome.Changed or ToggleOutcome.AlreadySet;
    }

    /// <summary>Turn a mod on or off by renaming its folder into or out of the disabled prefix. The rename is
    /// a single same-directory move, so there is no half-toggled state to recover from: it either happened or
    /// it didn't. A rename that fails is <b>reported</b>, never swallowed — the next <see cref="Cards"/> shows
    /// the state that actually holds. Run under the loader lock, off the UI thread.</summary>
    public ToggleResult SetEnabled(string key, bool enabled)
    {
        // Under the loader lock: clear anything an interrupted import left staged, so a crashed session's
        // copy doesn't sit on the disk until the next import happens to run.
        LibrarySwap.Recover(_modsDir);

        var matches = FoldersFor(key);
        if (matches.Count == 0)
            return new ToggleResult(ToggleOutcome.NotInLibrary,
                CoreStrings.LibraryNotInLibrary(key, KeyMatch.DidYouMean(key, AllKeys())));
        if (matches.Count > 1)
            return new ToggleResult(ToggleOutcome.Duplicate, DuplicateDetail(key, matches));

        string current = matches[0];
        string name = Path.GetFileName(current);
        if (!IsDisabled(name) == enabled) return new ToggleResult(ToggleOutcome.AlreadySet, null);

        string target = Path.Combine(_modsDir, FolderNameFor(KeyOf(name), enabled));
        try { Directory.Move(current, target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new ToggleResult(ToggleOutcome.RenameFailed, e.Message + Apply.GameBusy.SteerFor(e));
        }
        return new ToggleResult(ToggleOutcome.Changed, null);
    }

    // ----------------------------------------------------------------- remove

    /// <summary>Why a <see cref="Remove"/> did or didn't happen.</summary>
    public enum RemoveOutcome { Removed, NotInLibrary, Duplicate, DeleteFailed }

    /// <summary>The honest result of a remove: the outcome, plus a detail line for the failing cases.</summary>
    public readonly record struct RemoveResult(RemoveOutcome Outcome, string? Detail)
    {
        public bool Ok => Outcome == RemoveOutcome.Removed;
    }

    /// <summary>Delete a mod's folder. A delete that fails is <b>reported</b>, never swallowed: the card
    /// legitimately reappears on the next <see cref="Cards"/>, which is the truthful outcome. Run under the
    /// loader lock, off the UI thread.</summary>
    public RemoveResult Remove(string key)
    {
        LibrarySwap.Recover(_modsDir);

        var matches = FoldersFor(key);
        if (matches.Count == 0)
            return new RemoveResult(RemoveOutcome.NotInLibrary,
                CoreStrings.LibraryNotInLibrary(key, KeyMatch.DidYouMean(key, AllKeys())));
        if (matches.Count > 1)
            return new RemoveResult(RemoveOutcome.Duplicate, DuplicateDetail(key, matches));

        try { Directory.Delete(matches[0], recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new RemoveResult(RemoveOutcome.DeleteFailed, e.Message + Apply.GameBusy.SteerFor(e));
        }
        return new RemoveResult(RemoveOutcome.Removed, null);
    }

    // ----------------------------------------------------------------- helpers

    /// <summary>Every folder claiming <paramref name="key"/> — never one picked arbitrarily. More than one is
    /// the ambiguity both mutating ops refuse on.</summary>
    internal List<string> FoldersFor(string key) =>
        EnumerateModDirs().Where(d => KeyMatch.Matches(key, KeyOf(Path.GetFileName(d)))).ToList();

    private IEnumerable<string> AllKeys() =>
        EnumerateModDirs().Select(d => KeyOf(Path.GetFileName(d))).Where(k => k.Length > 0).Distinct();

    private static string DuplicateDetail(string key, IReadOnlyList<string> matches) =>
        CoreStrings.LibraryDuplicateFolders(key, matches.Count, string.Join(", ", matches));
}
