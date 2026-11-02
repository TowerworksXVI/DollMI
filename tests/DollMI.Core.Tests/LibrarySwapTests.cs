using System;
using System.IO;
using System.Linq;
using DollMI.Core.Library;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The staged copy that lands an imported mod (LibrarySwap.cs): the copy goes to a working directory beside
/// the mods folder, never inside it, and only a completed copy is moved into place. Covers the placement rule
/// the host's configuration depends on, the refusal to overwrite, and the discard of whatever an interrupted
/// import left staged. Pure temp-dir filesystem work; no game data.
/// </summary>
public class LibrarySwapTests
{
    /// <summary>A mods folder in the shape the host has it: a <c>Mods</c> child of the host folder, so the
    /// working directory has a sibling to live in.</summary>
    private static string Mods(TempDir t)
    {
        string mods = Path.Combine(t.At("3dmigoto"), "Mods");
        Directory.CreateDirectory(mods);
        return mods;
    }

    private static void WriteMod(string dir, string marker)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "mod.ini"), "[TextureOverride]");
        File.WriteAllText(Path.Combine(dir, "content.txt"), marker);
    }

    // ---- placement: the working dir is outside the host's scanned tree ----------------------

    [Fact]
    public void The_working_directory_is_a_sibling_of_the_mods_folder_never_a_child()
    {
        // The host's configuration includes the mods folder recursively and excludes only the disabled prefix,
        // so a copy staged inside it would be picked up by the host while it was still being written.
        using var t = new TempDir();
        string mods = Mods(t);

        string working = LibrarySwap.WorkingRootFor(mods)!;

        Assert.NotNull(working);
        Assert.Equal(Path.Combine(Directory.GetParent(mods)!.FullName, LibrarySwap.WorkingFolder), working);
        Assert.False(working.StartsWith(mods + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Commit_StagesOutsideTheModsFolder_AndLeavesOnlyTheModBehind()
    {
        using var t = new TempDir();
        string mods = Mods(t);
        WriteMod(t.At("src"), "v1");

        string dest = LibrarySwap.Commit(mods, t.At("src"), "DISABLED_mod-abc");

        Assert.Equal(Path.Combine(mods, "DISABLED_mod-abc"), dest);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(dest, "content.txt")));
        // the mods folder holds the mod and nothing else — no working dir was ever created inside it
        Assert.Equal(new[] { "DISABLED_mod-abc" },
            Directory.GetDirectories(mods).Select(Path.GetFileName).ToArray());
        Assert.Empty(Directory.GetFiles(mods));
        // and the staged copy is gone from the working dir beside it
        string working = LibrarySwap.WorkingRootFor(mods)!;
        Assert.Empty(Directory.GetDirectories(working));
    }

    [Fact]
    public void Commit_WhenTheModsFolderIsAVolumeRoot_RefusesRatherThanStagingInsideIt()
    {
        // No sibling to stage in means no safe place to stage at all, so the swap is refused instead of
        // falling back to a working dir the host would scan.
        using var t = new TempDir();
        WriteMod(t.At("src"), "v1");
        string volumeRoot = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.Null(LibrarySwap.WorkingRootFor(volumeRoot));

        var ex = Assert.Throws<InvalidOperationException>(
            () => LibrarySwap.Commit(volumeRoot, t.At("src"), "dollmi-swap-test-mod"));
        Assert.Contains("dollmi-swap-test-mod", ex.Message);
        Assert.False(Directory.Exists(Path.Combine(volumeRoot, "dollmi-swap-test-mod")));
    }

    // ---- the refusal to overwrite ------------------------------------------------------------

    [Fact]
    public void Commit_ADestinationAlreadyTaken_IsRefused_AndTheFolderThereIsUntouched()
    {
        using var t = new TempDir();
        string mods = Mods(t);
        WriteMod(t.At("src1"), "v1");
        LibrarySwap.Commit(mods, t.At("src1"), "DISABLED_mod-abc");
        WriteMod(t.At("src2"), "v2");

        var ex = Assert.Throws<InvalidOperationException>(
            () => LibrarySwap.Commit(mods, t.At("src2"), "DISABLED_mod-abc"));

        Assert.Contains("DISABLED_mod-abc", ex.Message);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(mods, "DISABLED_mod-abc", "content.txt")));
        Assert.Empty(Directory.GetDirectories(LibrarySwap.WorkingRootFor(mods)!));   // nothing left staged
    }

    // ---- recovery ----------------------------------------------------------------------------

    [Fact]
    public void Recover_DiscardsWhatAnInterruptedImportLeftStaged()
    {
        // A staged copy is an import that never completed. The folder or zip it was copied from is still
        // wherever the user keeps it, so dropping the copy loses nothing.
        using var t = new TempDir();
        string mods = Mods(t);
        string working = LibrarySwap.WorkingRootFor(mods)!;
        WriteMod(Path.Combine(working, Guid.NewGuid().ToString("N") + "-DISABLED_mod-abc"), "half-copied");
        WriteMod(Path.Combine(mods, "DISABLED_real"), "a real mod");

        LibrarySwap.Recover(mods);

        Assert.False(Directory.Exists(working));
        // the library itself is never touched by recovery
        Assert.Equal("a real mod", File.ReadAllText(Path.Combine(mods, "DISABLED_real", "content.txt")));
    }

    [Fact]
    public void Recover_ThenCommit_LandsTheModTheSecondAttemptBringsIn()
    {
        using var t = new TempDir();
        string mods = Mods(t);
        WriteMod(Path.Combine(LibrarySwap.WorkingRootFor(mods)!, Guid.NewGuid().ToString("N") + "-DISABLED_m"),
                 "half-copied");
        WriteMod(t.At("src"), "v2");

        LibrarySwap.Recover(mods);
        string dest = LibrarySwap.Commit(mods, t.At("src"), "DISABLED_m");

        Assert.Equal("v2", File.ReadAllText(Path.Combine(dest, "content.txt")));
    }

    // ---- replace -----------------------------------------------------------------------------

    [Fact]
    public void Replace_SwapsTheNewCopyIn_AndLeavesNothingBehind()
    {
        using var t = new TempDir();
        string mods = Mods(t);
        WriteMod(Path.Combine(mods, "jacket"), "v1");
        WriteMod(t.At("src"), "v2");

        string dest = LibrarySwap.Replace(mods, t.At("src"), Path.Combine(mods, "jacket"), "jacket");

        Assert.Equal("v2", File.ReadAllText(Path.Combine(dest, "content.txt")));
        Assert.Equal(new[] { "jacket" }, Directory.GetDirectories(mods).Select(Path.GetFileName).ToArray());
        Assert.Empty(Directory.GetDirectories(LibrarySwap.WorkingRootFor(mods)!));
    }

    [Fact]
    public void Replace_WhenTheOldFolderCannotMove_LeavesTheOldModAndNothingStaged()
    {
        // The game holding a file open is the real-world case: the old folder can't be set aside, so nothing
        // changes and the failure carries back to the caller.
        using var t = new TempDir();
        string mods = Mods(t);
        string old = Path.Combine(mods, "jacket");
        WriteMod(old, "v1");
        WriteMod(t.At("src"), "v2");

        using (File.Open(Path.Combine(old, "content.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => LibrarySwap.Replace(mods, t.At("src"), old, "jacket"));
        }

        Assert.Equal("v1", File.ReadAllText(Path.Combine(old, "content.txt")));
        Assert.Empty(Directory.GetDirectories(LibrarySwap.WorkingRootFor(mods)!));
    }

    [Fact]
    public void Recover_PutsBackAModAReplaceSetAsideBeforeTheNewOneLanded()
    {
        // A crash between the two moves leaves the user's only copy of the old mod in the working directory.
        using var t = new TempDir();
        string mods = Mods(t);
        string working = LibrarySwap.WorkingRootFor(mods)!;
        WriteMod(Path.Combine(working, LibrarySwap.RetiredPrefix + "abc", "jacket"), "v1");
        WriteMod(Path.Combine(working, Guid.NewGuid().ToString("N") + "-jacket"), "v2 staged");

        LibrarySwap.Recover(mods);

        Assert.Equal("v1", File.ReadAllText(Path.Combine(mods, "jacket", "content.txt")));
        Assert.False(Directory.Exists(working));
    }

    [Fact]
    public void Recover_DiscardsASetAsideModOnceTheNewOneLanded()
    {
        using var t = new TempDir();
        string mods = Mods(t);
        string working = LibrarySwap.WorkingRootFor(mods)!;
        WriteMod(Path.Combine(working, LibrarySwap.RetiredPrefix + "abc", "DISABLED_jacket"), "v1");
        WriteMod(Path.Combine(mods, "DISABLED_jacket"), "v2");

        LibrarySwap.Recover(mods);

        Assert.Equal("v2", File.ReadAllText(Path.Combine(mods, "DISABLED_jacket", "content.txt")));
        Assert.Single(Directory.GetDirectories(mods));
        Assert.False(Directory.Exists(working));
    }

    [Fact]
    public void Recover_OnAnAbsentModsFolder_IsANoOp()
    {
        using var t = new TempDir();
        LibrarySwap.Recover(Path.Combine(t.At("3dmigoto"), "Mods"));   // never created — must not throw
    }
}
