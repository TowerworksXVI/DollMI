using System;
using System.IO;
using System.Linq;
using System.Text;
using DollMI.Core.Library;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The game's GPU skinning setting (GpuSkinning.cs): finding the byte by the field stored before it, refusing
/// any file that isn't framed as expected, and changing it with a backup and a hash check. Synthetic game
/// folders only; the real install is never touched.
/// </summary>
public class GpuSkinningTests
{
    /// <summary>A settings file with the anchor framed as the game stores it: a 4-byte length of 25, the text,
    /// zero padding to a 4-byte boundary, then the setting. <paramref name="lead"/> shifts the anchor so the
    /// padding length varies.</summary>
    private static byte[] Settings(byte value, int lead = 8, int? length = null, byte pad = 0)
    {
        var bytes = new System.Collections.Generic.List<byte>(Enumerable.Repeat((byte)0xAB, lead));
        bytes.AddRange(BitConverter.GetBytes(length ?? GpuSkinning.Anchor.Length));
        bytes.AddRange(Encoding.ASCII.GetBytes(GpuSkinning.Anchor));
        while (bytes.Count % 4 != 0) bytes.Add(pad);
        bytes.Add(value);
        bytes.AddRange(Enumerable.Repeat((byte)0xCD, 64));
        return bytes.ToArray();
    }

    /// <summary>An install root holding Game.exe and Game_Data\globalgamemanagers.</summary>
    private static (string Root, string File) Install(TempDir t, byte[] settings)
    {
        string root = t.At("game");
        Directory.CreateDirectory(Path.Combine(root, "Game_Data"));
        File.WriteAllBytes(Path.Combine(root, "Game.exe"), new byte[] { 0x4D, 0x5A });
        string file = Path.Combine(root, "Game_Data", GpuSkinning.FileName);
        File.WriteAllBytes(file, settings);
        return (root, file);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public void The_setting_is_read_after_the_anchor_whatever_its_padding(int lead)
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(1, lead));
        Assert.Equal(new GpuSkinningStatus(GpuSkinningState.On, null), GpuSkinning.Read(root));
    }

    [Fact]
    public void A_file_without_the_expected_framing_is_unknown_and_says_why()
    {
        using var t = new TempDir();
        foreach (var bad in new[]
        {
            Settings(0, length: 24),                                  // wrong length prefix
            Settings(0, lead: 9, pad: 7),                             // non-zero padding
            Settings(0).Concat(Settings(0)).ToArray(),                // the anchor twice
            Encoding.ASCII.GetBytes("no anchor here at all, nothing"),
        })
        {
            var (root, _) = Install(t, bad);
            var status = GpuSkinning.Read(root);
            Assert.Equal(GpuSkinningState.Unknown, status.State);
            Assert.Equal("The game's settings file isn't one DollMI recognizes.", status.Problem);
        }
    }

    [Fact]
    public void A_setting_holding_neither_0_nor_1_is_refused()
    {
        using var t = new TempDir();
        var (root, file) = Install(t, Settings(7));
        Assert.Equal(GpuSkinningState.Unknown, GpuSkinning.Read(root).State);
        Assert.NotNull(GpuSkinning.Set(root, true, t.At("data"), () => false));
        Assert.Equal(Settings(7), File.ReadAllBytes(file));
    }

    [Fact]
    public void Turning_it_on_changes_that_one_byte_and_backs_up_the_file_as_it_was()
    {
        using var t = new TempDir();
        var before = Settings(0);
        var (root, file) = Install(t, before);

        Assert.Null(GpuSkinning.Set(root, true, t.At("data"), () => false));

        var after = File.ReadAllBytes(file);
        Assert.Equal(GpuSkinningState.On, GpuSkinning.Read(root).State);
        Assert.Equal(1, before.Zip(after).Count(p => p.First != p.Second));
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
        Assert.Equal(before, File.ReadAllBytes(backup));
        Assert.False(File.Exists(file + ".dollmi-tmp"));
    }

    [Fact]
    public void Switching_back_and_forth_keeps_one_backup_per_distinct_file_and_never_overwrites_one()
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(0));

        GpuSkinning.Set(root, true, t.At("data"), () => false);
        GpuSkinning.Set(root, false, t.At("data"), () => false);
        GpuSkinning.Set(root, true, t.At("data"), () => false);

        var backups = Directory.GetFiles(Path.Combine(t.At("data"), GpuSkinning.BackupFolder))
            .Select(File.ReadAllBytes).ToList();
        Assert.Equal(2, backups.Count);                                 // the off file and the on file
        Assert.Contains(backups, b => b.SequenceEqual(Settings(0)));
        Assert.Contains(backups, b => b.SequenceEqual(Settings(1)));
    }

    [Fact]
    public void A_change_while_the_game_runs_is_refused_and_nothing_is_written()
    {
        using var t = new TempDir();
        var (root, file) = Install(t, Settings(0));

        string? problem = GpuSkinning.Set(root, true, t.At("data"), () => true);

        Assert.Equal("Cannot turn on GPU skinning while the game is running. Close the game and try again.", problem);
        Assert.Equal(Settings(0), File.ReadAllBytes(file));
        Assert.False(Directory.Exists(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
    }

    [Fact]
    public void Setting_it_to_what_it_already_is_writes_nothing_and_never_asks_about_the_game()
    {
        using var t = new TempDir();
        var (root, _) = Install(t, Settings(1));

        Assert.Null(GpuSkinning.Set(root, true, t.At("data"),
            () => throw new InvalidOperationException("not asked when nothing changes")));
        Assert.False(Directory.Exists(Path.Combine(t.At("data"), GpuSkinning.BackupFolder)));
    }

    [Fact]
    public void No_game_folder_reads_as_unknown_with_the_fix()
    {
        Assert.Equal(new GpuSkinningStatus(GpuSkinningState.Unknown, "No game folder is set. Set it in Settings."),
            GpuSkinning.Read(null));
    }

    // ---- the mod's marker ------------------------------------------------------

    [Theory]
    [InlineData("""{ "requires_gpu_skinning": true }""", true)]
    [InlineData("""{ "requires_gpu_skinning": false }""", false)]
    [InlineData("""{ "name": "x" }""", false)]
    public void A_mod_needs_GPU_skinning_only_when_its_sidecar_says_so(string sidecar, bool expected)
    {
        using var t = new TempDir();
        string dir = t.At("Mods/jacket");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModSidecar.FileName), sidecar);

        Assert.Equal(expected, ModLibrary.FromFolder("jacket", dir).RequiresGpuSkinning);
    }
}
