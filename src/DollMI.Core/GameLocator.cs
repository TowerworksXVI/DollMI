using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DollMI.Core;

/// <summary>
/// Locates a GF2 install and resolves any accepted path to the game <b>root</b> (the folder holding
/// <c>GF2_Exilium.exe</c>), without assuming Steam. GF2 ships both via Steam and as a standalone install, so
/// auto-detect tries every Steam library (registry + <c>libraryfolders.vdf</c>) then common standalone roots;
/// the app layers an explicit override and a manual picker around this. A candidate is accepted only when it
/// positively identifies as the supported release — the <c>GF2_Exilium.exe</c> program file with its
/// <c>GF2_Exilium_Data</c> folder beside it — so another game's folder or a partial copy is refused with a
/// reason rather than accepted.
/// </summary>
public static class GameLocator
{
    private const string GameFolder = "GIRLS' FRONTLINE 2 EXILIUM";
    /// <summary>The data folder Unity names after the program file. Both halves of that pair have to be at the
    /// root for it to be this game rather than a folder that merely holds a same-named exe.</summary>
    private const string DataFolder = "GF2_Exilium_Data";
    /// <summary>The supported release's program file. It is what the host attaches to, so a root without it is
    /// not somewhere this app can launch anything.</summary>
    private const string GameExe = "GF2_Exilium.exe";

    private static readonly Regex LibPath = new("\"path\"\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    /// <summary>
    /// Resolve <paramref name="path"/> to the game <b>root</b> — the one canonical location — or null. Accepts a
    /// game root or a Steam <c>common</c> dir (one level above the game folder). Cheap and existence-only (two
    /// file stats — no file contents opened, so a running game can't make its own install fail validation).
    /// Pure filesystem (no registry/env), so it's unit-testable and is the shared accept-test for the override,
    /// a remembered path, a detected path, and a manual pick alike. Manual entry points that owe the user a
    /// reason use <see cref="ValidateDetailed"/>.
    /// </summary>
    public static string? Validate(string? path) => ValidateDetailed(path).Dir;

    /// <summary>Resolve a path (a game root or a Steam <c>common</c> dir) to the game <b>root</b> — the one
    /// canonical location. <c>Problem</c> says why the path was refused when none of its candidates passes. A
    /// path chosen from the OS folder dialog can arrive in a non-literal form (a <c>file://</c> URI or a
    /// percent-encoded string) — <see cref="NormalizePickedPath"/> decodes it so the pick resolves the same as
    /// a typed path.</summary>
    public static (string? Dir, string? Problem) ValidateDetailed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return (null, "No folder given.");
        var literal = ResolveLiteral(path);
        if (literal.Dir is not null) return literal;
        // A decoded pick is tried ONLY when the path as-given failed, and used ONLY if it resolves — so a plain
        // path (which decodes to itself) is never touched, and a real folder whose name contains '%' can't be
        // mis-decoded into a false match. Fixes an OS-dialog pick of the game folder, whose apostrophe and
        // spaces are exactly what gets URI-encoded.
        var normalized = NormalizePickedPath(path);
        if (!string.Equals(normalized, path, StringComparison.Ordinal)
            && ResolveLiteral(normalized) is { Dir: not null } viaNormalized)
            return viaNormalized;
        return literal;
    }

    /// <summary>The literal accept-test: try <paramref name="path"/> as-is, then the game folder inside it (so
    /// a Steam <c>common</c> dir resolves too), with no decoding. <c>Problem</c> names why it was refused: a
    /// path that doesn't exist at all is a different mistake from one that exists but holds another
    /// game.</summary>
    private static (string? Dir, string? Problem) ResolveLiteral(string path)
    {
        bool anyExisted = false;
        foreach (var c in new[] { path, Path.Combine(path, GameFolder) })
        {
            if (!Directory.Exists(c)) continue;
            anyExisted = true;
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(c));
            if (IsGameRoot(full)) return (full, null);
        }
        return (null, anyExisted
            ? "That folder isn't a GIRLS' FRONTLINE 2 EXILIUM install. Pick the folder holding GF2_Exilium.exe."
            : "That folder doesn't exist. Pick the folder holding GF2_Exilium.exe.");
    }

    /// <summary>True when <paramref name="dir"/> is the game's own root: the program file and the data folder
    /// Unity names after it, side by side. Existence only — no file CONTENTS are opened, so recognising an
    /// install never races the running game for a read.</summary>
    private static bool IsGameRoot(string dir) =>
        File.Exists(Path.Combine(dir, GameExe)) && Directory.Exists(Path.Combine(dir, DataFolder));

    /// <summary>Decode an OS-dialog folder path from a non-literal form — a <c>file://</c> URI or a
    /// percent-encoded string — to the plain local path the filesystem APIs match. An already-literal path
    /// round-trips unchanged, so the caller (which only consults this after the literal path failed) can safely
    /// prefer it without altering a path that already works.</summary>
    private static string NormalizePickedPath(string raw)
    {
        var p = raw.Trim();
        if (p.Contains("://", StringComparison.Ordinal)
            && Uri.TryCreate(p, UriKind.Absolute, out var uri) && uri.IsFile)
            return uri.LocalPath;                       // file:// URI → decoded local path
        if (p.Contains('%')) return Uri.UnescapeDataString(p);   // bare percent-encoded path
        return p;
    }

    /// <summary>Best-effort auto-detect → the game root, or null. Searches every Steam library first, then
    /// common standalone roots. The explicit override / remembered path / env override are the caller's
    /// concern (the App resolves those before falling back to this).</summary>
    public static string? Find()
    {
        foreach (var common in SteamCommonDirs())
            if (Validate(Path.Combine(common, GameFolder)) is { } v) return v;
        foreach (var root in StandaloneRoots())
            if (Validate(Path.Combine(root, GameFolder)) is { } v) return v;
        return null;
    }

    /// <summary>The library paths inside a <c>libraryfolders.vdf</c> body (<c>"path" "..."</c> entries).
    /// VDF escapes path separators as <c>\\</c>, so we un-escape to a real path. Pure — unit-testable.</summary>
    public static IEnumerable<string> ParseLibraryPaths(string? vdfText)
    {
        foreach (Match m in LibPath.Matches(vdfText ?? ""))
            yield return m.Groups[1].Value.Replace("\\\\", "\\");
    }

    /// <summary>
    /// Expand Steam install roots into their <c>steamapps/common</c> dirs — the root's own plus every
    /// extra library named in its <c>libraryfolders.vdf</c>. <paramref name="readVdf"/> returns a vdf
    /// body (or null if absent), injected so the registry/file I/O can be faked in tests. Roots are
    /// de-duplicated case-insensitively.
    /// </summary>
    public static IReadOnlyList<string> SteamCommonDirsFrom(
        IEnumerable<string> steamRoots, Func<string, string?> readVdf)
    {
        var outp = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var steam in steamRoots)
        {
            if (string.IsNullOrWhiteSpace(steam)) continue;
            var root = Path.GetFullPath(steam.TrimEnd(Path.DirectorySeparatorChar));
            if (!seen.Add(root)) continue;
            outp.Add(Path.Combine(root, "steamapps", "common"));
            if (readVdf(Path.Combine(root, "steamapps", "libraryfolders.vdf")) is not { } vdf) continue;
            foreach (var lib in ParseLibraryPaths(vdf))
            {
                if (string.IsNullOrWhiteSpace(lib)) continue;
                var libRoot = Path.GetFullPath(lib.TrimEnd(Path.DirectorySeparatorChar));
                outp.Add(Path.Combine(libRoot, "steamapps", "common"));
            }
        }
        return outp;
    }

    /// <summary>Every Steam library's <c>steamapps/common</c>, from the registry + each library's vdf.</summary>
    public static IReadOnlyList<string> SteamCommonDirs() =>
        SteamCommonDirsFrom(SteamRootsFromRegistry(), ReadFileOrNull);

    private static string? ReadFileOrNull(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static IEnumerable<string> SteamRootsFromRegistry()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var (hive, key, val) in new[]
        {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
        })
        {
            string? root = null;
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(val) is string s && !string.IsNullOrWhiteSpace(s)) root = s;
            }
            catch (Exception) { /* registry unreadable → skip this source */ }
            if (root is not null) yield return root;
        }
    }

    private static IEnumerable<string> StandaloneRoots()
    {
        foreach (var v in new[] { "ProgramFiles", "ProgramFiles(x86)" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } r) yield return r;
        yield return @"C:\Games";
        yield return @"D:\Games";
        yield return @"E:\Games";
        yield return @"C:\";
        yield return @"D:\";
    }
}
