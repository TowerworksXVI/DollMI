using System.IO;
using DollMI.Core;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// Which exe an install root names, and whether it launches through Steam or straight off that exe. All pure
/// path/text work on synthetic trees — starting the process is thin glue over the OS and is exercised live,
/// not here.
/// </summary>
public class GameLauncherTests
{
    /// <summary>A Unity install root: the <c>&lt;Name&gt;_Data</c> ↔ <c>&lt;Name&gt;.exe</c> pair plus the
    /// crash handler a Unity build ships.</summary>
    private static string MakeGameRoot(string parent, string folderName, string baseName = "TestGame")
    {
        var root = Path.Combine(parent, folderName);
        Directory.CreateDirectory(Path.Combine(root, baseName + "_Data"));
        File.WriteAllText(Path.Combine(root, baseName + ".exe"), "x");
        File.WriteAllText(Path.Combine(root, "UnityCrashHandler64.exe"), "x");
        return root;
    }

    [Fact]
    public void The_game_exe_comes_from_the_data_folder_name()
    {
        using var g = new TempDir();
        var root = MakeGameRoot(g.Root, "SomeGame");
        Assert.Equal(Path.Combine(root, "TestGame.exe"), GameLauncher.FindExe(root));
    }

    [Fact]
    public void With_no_matching_data_pair_the_crash_handler_is_skipped()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "SomeGame");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "UnityCrashHandler64.exe"), "x");
        File.WriteAllText(Path.Combine(root, "TheGame.exe"), "x");
        Assert.Equal(Path.Combine(root, "TheGame.exe"), GameLauncher.FindExe(root));
    }

    [Fact]
    public void A_data_folder_whose_exe_is_gone_does_not_hand_back_the_dump_tool()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "SomeGame");
        Directory.CreateDirectory(Path.Combine(root, "TestGame_Data"));   // the pair's exe is absent
        File.WriteAllText(Path.Combine(root, "UnityCrashHandler64.exe"), "x");
        File.WriteAllText(Path.Combine(root, "KernelDumpAnalyzer.exe"), "x");

        // Nothing here is the game, so nothing is named: the caller reports no executable rather than
        // starting a diagnostic tool as if it were the game.
        Assert.Null(GameLauncher.FindExe(root));
        Assert.Null(GameLauncher.Resolve(root));

        // and the filter must not eat the game once it IS there
        File.WriteAllText(Path.Combine(root, "TestGame.exe"), "x");
        Assert.Equal(Path.Combine(root, "TestGame.exe"), GameLauncher.FindExe(root));
    }

    [Fact]
    public void With_several_data_folders_the_one_whose_exe_exists_names_the_game()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "SomeGame");
        // AaaTool_Data sorts first and has no exe; the game's pair is complete. The stray launcher is what
        // the fallback would hand back if a toolless _Data were allowed to shadow the real pair.
        Directory.CreateDirectory(Path.Combine(root, "AaaTool_Data"));
        Directory.CreateDirectory(Path.Combine(root, "TestGame_Data"));
        File.WriteAllText(Path.Combine(root, "AaaLauncher.exe"), "x");
        File.WriteAllText(Path.Combine(root, "TestGame.exe"), "x");
        Assert.Equal(Path.Combine(root, "TestGame.exe"), GameLauncher.FindExe(root));
    }

    [Fact]
    public void With_no_complete_data_pair_at_all_the_fallback_still_runs()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "SomeGame");
        Directory.CreateDirectory(Path.Combine(root, "AaaTool_Data"));
        Directory.CreateDirectory(Path.Combine(root, "TestGame_Data"));
        File.WriteAllText(Path.Combine(root, "TheGame.exe"), "x");
        Assert.Equal(Path.Combine(root, "TheGame.exe"), GameLauncher.FindExe(root));
    }

    [Fact]
    public void An_absent_root_resolves_to_nothing()
    {
        using var g = new TempDir();
        Assert.Null(GameLauncher.FindExe(Path.Combine(g.Root, "not-here")));
        Assert.Null(GameLauncher.FindExe(null));
        Assert.Null(GameLauncher.Resolve(Path.Combine(g.Root, "not-here")));
    }

    // ---- Steam vs direct ------------------------------------------------------

    /// <summary>A Steam library shape: <c>steamapps/common/&lt;folder&gt;</c>, with the manifests the
    /// caller asks for written into <c>steamapps</c>.</summary>
    private static string MakeSteamRoot(string parent, string folderName, params (string AppId, string InstallDir)[] manifests)
    {
        var steamApps = Path.Combine(parent, "steamapps");
        var common = Path.Combine(steamApps, "common");
        Directory.CreateDirectory(common);
        foreach (var (appId, installDir) in manifests)
            File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{appId}.acf"),
                "\"AppState\"\n{\n\t\"appid\"\t\"" + appId + "\"\n\t\"installdir\"\t\"" + installDir + "\"\n}\n");
        return MakeGameRoot(common, folderName);
    }

    [Fact]
    public void A_steam_install_with_a_matching_manifest_launches_through_steam()
    {
        using var g = new TempDir();
        var root = MakeSteamRoot(g.Root, "Some Game Folder",
            ("111000", "Another Game"), ("480123", "Some Game Folder"));

        var plan = GameLauncher.Resolve(root)!.Value;
        Assert.True(plan.ViaSteam);
        Assert.Equal("steam://rungameid/480123", plan.Target);
        Assert.Null(plan.Note);   // nothing fell back, so nothing to report
        // through Steam the started process is the client's, so the exe is the only thing that names the
        // game's own process. One resolve answers both, or a watch could follow another exe entirely.
        Assert.Equal(Path.Combine(root, "TestGame.exe"), plan.Exe);
        Assert.Equal("TestGame", plan.ProcessName);
    }

    [Fact]
    public void A_steam_shaped_install_with_no_matching_manifest_falls_back_to_the_exe_and_says_so()
    {
        using var g = new TempDir();
        var root = MakeSteamRoot(g.Root, "Some Game Folder", ("111000", "Another Game"));

        var plan = GameLauncher.Resolve(root)!.Value;
        Assert.False(plan.ViaSteam);
        Assert.Equal(Path.Combine(root, "TestGame.exe"), plan.Target);
        Assert.Contains("Steam install", plan.Note!);
    }

    [Fact]
    public void A_standalone_install_launches_the_exe_with_nothing_to_report()
    {
        using var g = new TempDir();
        var root = MakeGameRoot(Path.Combine(g.Root, "Games"), "Some Game Folder");

        var plan = GameLauncher.Resolve(root)!.Value;
        Assert.False(plan.ViaSteam);
        Assert.Equal(Path.Combine(root, "TestGame.exe"), plan.Target);
        Assert.Null(plan.Note);
        Assert.Equal(plan.Target, plan.Exe);   // launched directly: the target IS the exe
        Assert.Equal("TestGame", plan.ProcessName);
    }

    [Fact]
    public void The_appid_is_read_from_the_manifest_and_matched_case_insensitively()
    {
        var (appId, installDir) = GameLauncher.ParseAppManifest(
            "\"AppState\"\n{\n\t\"appid\"\t\"480123\"\n\t\"installdir\"\t\"Some Game Folder\"\n}\n");
        Assert.Equal("480123", appId);
        Assert.Equal("Some Game Folder", installDir);

        Assert.Equal("480123", GameLauncher.MatchAppId("SOME GAME FOLDER", new[] { (appId, installDir) }));
        Assert.Null(GameLauncher.MatchAppId("Another Folder", new[] { (appId, installDir) }));
        // a manifest missing either key can't name an install — it must not match by default
        Assert.Null(GameLauncher.MatchAppId("Some Game Folder", new[] { ((string?)null, installDir) }));
    }
}
