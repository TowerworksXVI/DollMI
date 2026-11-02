using System;
using System.IO;

namespace DollMI.Core.Apply;

/// <summary>
/// Resolves the app's filesystem layout: the game root and the durable data root. Durable state (settings)
/// lives <b>beside the exe</b> in the portable release — outside the game dir so a game update can't clobber
/// it, and outside the user profile so the whole install travels as one folder (extract-over-the-old-folder
/// is the update story). Regenerable caches live apart under <see cref="CacheDir"/>. Every path is injectable
/// so the app is unit-testable against throwaway temp dirs with no real game data.
/// </summary>
public sealed class LoaderPaths
{
    /// <summary>The game root (the folder holding <c>GF2_Exilium.exe</c>) — the one canonical game path,
    /// stored and shown.</summary>
    public required string GameDir { get; init; }

    /// <summary>Durable root (settings), beside the exe in the portable release, outside
    /// <see cref="GameDir"/>.</summary>
    public required string DataDir { get; init; }

    /// <summary>Regenerable-cache root, kept apart from <see cref="DataDir"/> under the user profile: safe to
    /// lose, so it stays out of the portable release (nothing to bloat the extract-over update). No cache is
    /// written here today — the split is declared so a future one lands off the durable root, never beside it.</summary>
    public string CacheDir => DefaultCacheRoot();

    /// <summary>Resolve the real-use layout: <c>DOLLMI_GAME_DIR</c>/<paramref name="gameDirOverride"/> →
    /// auto-detect; durable data root from <c>DOLLMI_DATA_DIR</c> → <see cref="DurableRoot"/>. Returns null
    /// game dir if none is found (the app then prompts). Tests construct <see cref="LoaderPaths"/> directly.</summary>
    public static LoaderPaths Resolve(string? gameDirOverride = null)
    {
        string? game = GameLocator.Validate(gameDirOverride)
                       ?? GameLocator.Validate(Environment.GetEnvironmentVariable("DOLLMI_GAME_DIR"))
                       ?? GameLocator.Find();

        return new LoaderPaths { GameDir = game ?? "", DataDir = DataRoot };
    }

    /// <summary>The durable data root alone, without the game search <see cref="Resolve"/> runs:
    /// <c>DOLLMI_DATA_DIR</c> when set, else <see cref="DurableRoot"/>.</summary>
    public static string DataRoot =>
        Environment.GetEnvironmentVariable("DOLLMI_DATA_DIR") is { Length: > 0 } d ? d : DurableRoot;

    /// <summary>Durable-state root: the folder holding the app EXE. In the release layout the exe sits alone
    /// at the root with the assemblies in an <c>app</c> subfolder (so the user's state — the bundled host's
    /// mods, the settings — stays at the root they see); in a flat layout the exe's folder and
    /// <see cref="AppContext.BaseDirectory"/> are the same place. A foreign host process (the test runner)
    /// fails the structural guard and stays on the base directory.</summary>
    public static string DurableRoot => DurableRootFor(Environment.ProcessPath, AppContext.BaseDirectory);

    /// <summary>The <see cref="DurableRoot"/> rule on explicit inputs: the exe's folder when the base
    /// directory IS that folder or sits directly under it, else the base directory. The direct-child shape is
    /// the release layout (<c>exe + app\</c>); anything looser would follow an unrelated host process to its
    /// own folder.</summary>
    public static string DurableRootFor(string? exePath, string baseDir)
    {
        string? exeDir;
        try { exeDir = Path.GetDirectoryName(exePath); }
        catch (ArgumentException) { return baseDir; }
        if (string.IsNullOrEmpty(exeDir)) return baseDir;
        var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
        var e = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exeDir));
        if (string.Equals(b, e, StringComparison.OrdinalIgnoreCase)) return baseDir;
        if (string.Equals(Path.GetDirectoryName(b), e, StringComparison.OrdinalIgnoreCase)) return exeDir;
        return baseDir;
    }

    /// <summary>The regenerable-cache root under the user profile (<c>%LOCALAPPDATA%\DollMI\cache</c>) —
    /// deliberately off the portable durable root so a wiped cache never touches durable state.</summary>
    private static string DefaultCacheRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DollMI", "cache");
}
