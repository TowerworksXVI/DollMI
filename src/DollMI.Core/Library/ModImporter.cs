using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DollMI.Core.Migoto;
using DollMI.Core.Packaging;

namespace DollMI.Core.Library;

/// <summary>
/// Adding a mod to the library — a zip (extracted through the hardened <see cref="SecureArchive"/>) or a
/// folder dropped on the window. Either way the mod lands as one folder in the host's mods tree, carrying the
/// disabled prefix: an import turns nothing on, so the user's first sight of a new mod is a card they choose
/// to enable.
///
/// <para>A dropped folder is untrusted for the same reasons a zip is — it was unpacked from one somewhere else
/// — so both routes go through the same gate before anything reaches the library: the extension allowlist,
/// the entry-count and total-size caps, and a refusal to follow reparse points. What the gate turned away is
/// reported, never silently dropped.</para>
///
/// <para>Nothing already in the library is ever overwritten. A mod whose name is already taken is refused and
/// says so — the existing folder may be a different author's mod under the same name, and this app cannot
/// tell which one the user meant to keep.</para>
/// </summary>
public sealed class ModImporter
{
    private readonly string _modsDir;
    private readonly ModLibrary _library;

    /// <summary>Import into the bundled host's mods folder — the real-use constructor.</summary>
    public ModImporter() : this(MigotoHost.ModsDir) { }

    /// <summary>Import into an explicit mods folder — the seam the tests drive against a temp dir.</summary>
    public ModImporter(string modsDir)
    {
        _modsDir = modsDir;
        _library = new ModLibrary(modsDir);
    }

    /// <summary>The result of importing one mod: accepted (added to the library, off) or refused, with the
    /// reasons to show the user either way, and the entries the import gate skipped (surfaced, not silently
    /// dropped, so a package carrying unexpected files can be flagged).</summary>
    public readonly record struct ImportOutcome(
        bool Accepted, string Key, IReadOnlyList<string> Issues, LibraryEntry? Entry,
        IReadOnlyList<string> Skipped)
    {
        /// <summary>The imported mod's display name, or null when the import was refused.</summary>
        public string? Name => Entry?.Name;
    }

    /// <summary>
    /// Import one mod from a zip or a folder. Both are staged into a throwaway dir through the import gate
    /// first; the user's own copy is never moved. The staged copy is then swapped into the mods folder under
    /// the disabled prefix. A refusal (bad archive, a folder over the caps, a name already in the library)
    /// leaves the library untouched and returns the reasons. Throws only on an unexpected I/O failure.
    /// </summary>
    public ImportOutcome Import(string path)
    {
        // Reconcile any crash-interrupted swap before touching the library (under the caller's loader lock).
        // Reads never do this — recovery is a mutation, so it belongs on the locked write paths only.
        LibrarySwap.Recover(_modsDir);

        if (Directory.Exists(path)) return ImportFolder(path);

        if (!File.Exists(path))
            return Reject(NameOf(path), new[] { "there's nothing at that path to import." });

        return ImportArchive(path);
    }

    /// <summary>Import a dropped folder: gated copy into a throwaway dir, then the shared commit. The name
    /// comes from the dropped folder itself unless it turns out to be a wrapper around a single one.</summary>
    private ImportOutcome ImportFolder(string path)
    {
        string temp = TempDir();
        try
        {
            IReadOnlyList<string> skipped;
            try { skipped = GatedCopy(path, temp, ArchiveLimits.Default); }
            catch (PackageRejectedException e)
            {
                return Reject(FolderNameOf(path), new[] { e.Message });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Reject(FolderNameOf(path), new[] { e.Message + Apply.GameBusy.SteerFor(e) });
            }

            string root = SourceRoot(temp);
            string key = string.Equals(root, Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase)
                ? FolderNameOf(path)
                : Path.GetFileName(root);
            return Commit(root, skipped, key);
        }
        finally { TryDeleteDir(temp); }
    }

    /// <summary>Import a zip: extract through <see cref="SecureArchive"/> into a throwaway dir, then the
    /// shared commit.</summary>
    private ImportOutcome ImportArchive(string path)
    {
        string temp = TempDir();
        try
        {
            IReadOnlyList<string> skipped;
            try { skipped = SecureArchive.Extract(path, temp).Skipped; }
            catch (PackageRejectedException e)
            {
                return Reject(NameOf(path), new[] { e.Message });
            }

            // A zip usually wraps the mod in one folder; when it doesn't, the archive root IS the mod. The
            // fallback name for the unwrapped case is the archive's own, since nothing inside names it.
            string root = SourceRoot(temp);
            string key = string.Equals(root, Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase)
                ? NameOf(path)
                : Path.GetFileName(root);
            return Commit(root, skipped, key);
        }
        finally { TryDeleteDir(temp); }
    }

    /// <summary>
    /// Copy a folder tree under the same gate the archive route applies: only the allowed extensions are
    /// written, the entry-count and total-size caps hold, and reparse points (junctions, symlinks) are skipped
    /// rather than followed. Returns the relative paths that were skipped; throws
    /// <see cref="PackageRejectedException"/> when a cap is crossed, so an oversized folder is refused exactly
    /// as an oversized zip is.
    ///
    /// <para>The walk is explicit rather than a recursive enumeration because a recursive one descends through
    /// junctions: a folder containing a junction to one of its own ancestors would copy until the path length
    /// or the disk gave out. Sizes come from each file's own length, so there is no declared figure to distrust
    /// the way an archive's is.</para>
    ///
    /// <para>Internal so the caps can be driven at test scale: the shipped ones would need a folder of
    /// thousands of files, or hundreds of megabytes, to reach.</para>
    /// </summary>
    internal static IReadOnlyList<string> GatedCopy(string srcDir, string destDir, ArchiveLimits lim)
    {
        string srcFull = Path.GetFullPath(srcDir);
        var skipped = new List<string>();
        var pending = new Stack<string>();
        int entries = 0;
        long total = 0;

        Directory.CreateDirectory(destDir);
        pending.Push(srcFull);

        while (pending.Count > 0)
        {
            string dir = pending.Pop();

            foreach (string sub in Directory.GetDirectories(dir))
            {
                CountEntry(ref entries, lim);
                string rel = Path.GetRelativePath(srcFull, sub);
                if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    skipped.Add(rel);
                    continue;
                }
                Directory.CreateDirectory(Path.Combine(destDir, rel));
                pending.Push(sub);
            }

            foreach (string file in Directory.GetFiles(dir))
            {
                CountEntry(ref entries, lim);
                string rel = Path.GetRelativePath(srcFull, file);
                var info = new FileInfo(file);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || !SecureArchive.AllowedExtensions.Contains(Path.GetExtension(file)))
                {
                    skipped.Add(rel);
                    continue;
                }

                total += info.Length;
                if (total > lim.MaxTotalUncompressed)
                    throw new PackageRejectedException(
                        $"that folder holds more than {lim.MaxTotalUncompressed / (1024 * 1024)} MB of mod files.");

                string target = Path.Combine(destDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        }

        return skipped;
    }

    private static void CountEntry(ref int entries, ArchiveLimits lim)
    {
        if (++entries > lim.MaxEntries)
            throw new PackageRejectedException($"that folder holds more than {lim.MaxEntries} files and folders.");
    }

    /// <summary>Strip one redundant wrapper folder: a tree whose root holds exactly one entry, a directory,
    /// is that directory's mod under a wrapper. Anything else is taken as-is — a mod's own subfolders are its
    /// business, and descending past a single level would rename the mod after an inner folder.</summary>
    private static string SourceRoot(string dir)
    {
        string full = Path.GetFullPath(dir);
        try
        {
            var entries = Directory.GetFileSystemEntries(full);
            if (entries.Length == 1 && Directory.Exists(entries[0])) return Path.GetFullPath(entries[0]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return full;
    }

    /// <summary>Stage the source into the library under the disabled prefix, refusing a name already claimed.
    /// <paramref name="keyOverride"/> names the mod when the source folder's own name doesn't (an unwrapped
    /// archive).</summary>
    private ImportOutcome Commit(string srcDir, IReadOnlyList<string> skipped, string? keyOverride = null)
    {
        string key = SanitizeKey(keyOverride ?? Path.GetFileName(srcDir.TrimEnd(Path.DirectorySeparatorChar)));
        if (key.Length == 0)
            return Reject(key, new[] { "that mod's folder has no usable name." }, skipped);

        var taken = _library.FoldersFor(key);
        if (taken.Count > 0)
            return Reject(key, new[]
            {
                $"'{key}' is already in your library. Delete it first if you're replacing it.",
            }, skipped);

        string destName = ModLibrary.FolderNameFor(key, enabled: false);
        string dest;
        try { dest = LibrarySwap.Commit(_modsDir, srcDir, destName); }
        catch (InvalidOperationException e) { return Reject(key, new[] { e.Message }, skipped); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Reject(key, new[] { e.Message + Apply.GameBusy.SteerFor(e) }, skipped);
        }

        return new ImportOutcome(true, key, Array.Empty<string>(), ModLibrary.FromFolder(key, dest), skipped);
    }

    private static ImportOutcome Reject(string key, IReadOnlyList<string> issues,
        IReadOnlyList<string>? skipped = null) =>
        new(false, key, issues, null, skipped ?? Array.Empty<string>());

    /// <summary>A mod name reduced to a usable folder name: every character a Windows path can't carry
    /// replaced, then the disabled prefix and any leading dots stripped, then the trailing dots/spaces Windows
    /// silently drops removed — so the folder that lands is the folder that was asked for.
    ///
    /// <para>The strip runs until the name stops changing, and it runs <b>after</b> the character replacement,
    /// because either step can expose work for the other: a name like <c>DISABLED/x</c> only becomes prefixed
    /// once the slash is replaced, and a leading dot can hide a prefix behind it. What must not survive is a
    /// name that would land as a dot-folder (invisible to the library, which skips them) or as a folder still
    /// saying DISABLED under the prefix this app adds itself. A name with nothing left is refused by the
    /// caller, never guessed at.</para></summary>
    internal static string SanitizeKey(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string s = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        string prev;
        do
        {
            prev = s;
            s = ModLibrary.KeyOf(s).TrimStart('.').Trim();
        }
        while (!string.Equals(s, prev, StringComparison.Ordinal));
        s = s.TrimEnd('.', ' ');
        return s.Length > 96 ? s[..96].TrimEnd('.', ' ') : s;
    }

    /// <summary>An archive path's mod name: its file name without the extension.</summary>
    private static string NameOf(string path) => Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar));

    /// <summary>A dropped folder's mod name: the folder's own name, extension and all — a mod folder called
    /// "Jacket v1.2" is named that, not "Jacket v1".</summary>
    private static string FolderNameOf(string path) => Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "dollmi-import-" + Guid.NewGuid().ToString("N"));

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
    }
}
