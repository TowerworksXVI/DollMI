using System.IO;
using DollMI.Core;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The remembered game-folder setting (<c>app_config.json</c>): atomic, OBSERVABLE persistence. A successful
/// save round-trips through <see cref="GameSettings.Load"/>; a save that can't reach disk is reported (not
/// swallowed) so the front-end stops announcing durable state a relaunch would forget.
/// </summary>
public class GameSettingsTests
{
    [Fact]
    public void Save_PersistsAtomically_AndRoundTrips()
    {
        using var t = new TempDir();
        string dataDir = t.At("data");

        var result = new GameSettings { GameDir = @"C:\games\gf2" }.Save(dataDir);

        Assert.True(result.Persisted);
        Assert.Null(result.Error);
        Assert.Equal(@"C:\games\gf2", GameSettings.Load(dataDir).GameDir);
        Assert.False(File.Exists(Path.Combine(dataDir, "app_config.json.tmp")));   // no temp left behind
    }

    [Fact]
    public void Load_WithNothingSaved_RemembersNothing()
    {
        using var t = new TempDir();
        Assert.Null(GameSettings.Load(t.At("never-written")).GameDir);
    }

    [Fact]
    public void Load_WithACorruptFile_RemembersNothing_RatherThanThrowing()
    {
        using var t = new TempDir();
        string dataDir = t.At("data");
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, "app_config.json"), "{ not valid json");

        Assert.Null(GameSettings.Load(dataDir).GameDir);
    }

    [Fact]
    public void Save_WhenTheDataDirCannotBeWritten_ReportsSessionOnly_NotSuccess()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.Root);
        // A FILE occupying the data-dir path makes CreateDirectory (and any write under it) fail — the save
        // must say so rather than announce the folder as remembered.
        string dataDir = t.At("data-is-a-file");
        File.WriteAllText(dataDir, "occupied");

        var result = new GameSettings { GameDir = @"C:\games\gf2" }.Save(dataDir);

        Assert.False(result.Persisted);
        Assert.NotNull(result.Error);
        Assert.Contains("session", result.Error!);   // labelled session-only, with the remedy
    }
}
