using System;
using System.IO;
using System.Linq;
using DollMI.Core;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// Game auto-detect: the pure, filesystem-only pieces — the accept-test (<see cref="GameLocator.Validate"/>,
/// which asks only whether a folder holds the program file and its data folder), <c>libraryfolders.vdf</c>
/// path parsing, and the Steam-root → <c>common</c> expansion. The registry read in <c>Find</c> is thin glue
/// exercised live, not here. Synthetic trees only — no real game data.
/// </summary>
public class GameLocatorTests
{
    /// <summary>An install at game root <paramref name="root"/>: the <c>GF2_Exilium.exe</c> program file and
    /// the <c>GF2_Exilium_Data</c> folder Unity names after it, side by side. Nothing deeper is created — an
    /// install with no bundle cache under it still validates, because nothing this app does reads one.</summary>
    private static string MakeInstall(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "GF2_Exilium_Data"));
        File.WriteAllText(Path.Combine(root, "GF2_Exilium.exe"), "MZ");
        return root;
    }

    // The real game folder is "GIRLS' FRONTLINE 2 EXILIUM" — an apostrophe and spaces, exactly the characters
    // an OS folder dialog can hand back percent-encoded or as a file:// URI. Each of these decodes to the same
    // literal path, so the pick must resolve just like a typed one.

    [Fact]
    public void Validate_AcceptsAFileUriFromTheFolderPicker()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "GIRLS' FRONTLINE 2 EXILIUM");
        MakeInstall(root);
        var uri = new Uri(root).AbsoluteUri;   // file:///…/GIRLS'%20FRONTLINE%202%20EXILIUM
        Assert.Contains("file:", uri);
        Assert.Equal(Path.GetFullPath(root), GameLocator.Validate(uri));
    }

    [Fact]
    public void Validate_AcceptsAPercentEncodedPathFromTheFolderPicker()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "GIRLS' FRONTLINE 2 EXILIUM");
        MakeInstall(root);
        var encoded = root.Replace("'", "%27").Replace(" ", "%20");
        Assert.Equal(Path.GetFullPath(root), GameLocator.Validate(encoded));
    }

    [Fact]
    public void Validate_DoesNotDecodeAPercentPath_IntoAnInstallThatIsntThere()
    {
        using var g = new TempDir();
        var root = Path.Combine(g.Root, "GIRLS' FRONTLINE 2 EXILIUM");
        MakeInstall(root);
        // Encodes to a sibling that doesn't exist: the decode must not rescue a path with no install behind it.
        var encodedMissing = Path.Combine(g.Root, "OTHER%20GAME").Replace(" ", "%20");
        Assert.Null(GameLocator.Validate(encodedMissing));
    }

    [Fact]
    public void Validate_RejectsAFolderMissingTheExe()
    {
        using var g = new TempDir();
        var root = MakeInstall(Path.Combine(g.Root, "GF2 install"));
        File.Delete(Path.Combine(root, "GF2_Exilium.exe"));   // data folder present, but no program file
        Assert.Null(GameLocator.Validate(root));
        Assert.Contains("GF2_Exilium.exe", GameLocator.ValidateDetailed(root).Problem);
    }

    [Fact]
    public void Validate_RejectsAFolderMissingTheDataFolder()
    {
        // A same-named exe on its own doesn't make a folder this game: the pair is the test.
        using var g = new TempDir();
        var root = MakeInstall(Path.Combine(g.Root, "GF2 install"));
        Directory.Delete(Path.Combine(root, "GF2_Exilium_Data"));
        Assert.Null(GameLocator.Validate(root));
        Assert.NotNull(GameLocator.ValidateDetailed(root).Problem);
    }

    [Fact]
    public void Validate_RejectsAnUnrelatedFolder_WithAReasonThatNamesWhatToPick()
    {
        using var g = new TempDir();
        var other = Path.Combine(g.Root, "Some Other Game");
        Directory.CreateDirectory(other);
        Assert.Null(GameLocator.Validate(other));
        Assert.Contains("GF2_Exilium.exe", GameLocator.ValidateDetailed(other).Problem);
    }

    [Fact]
    public void Validate_ReadsNoFileContents_TheExeAndTheDataFolderAreTheWholeTest()
    {
        // Recognising the install is existence-only: the running game holds its own exe open with a share mode
        // that denies other readers, and validation must not hinge on winning that race.
        using var g = new TempDir();
        MakeInstall(g.Root);
        using (File.Open(Path.Combine(g.Root, "GF2_Exilium.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(Path.GetFullPath(g.Root), GameLocator.Validate(g.Root));
    }

    [Fact]
    public void Validate_ResolvesFromAGameRoot()
    {
        using var g = new TempDir();   // g.Root stands in for the game root
        MakeInstall(g.Root);
        Assert.Equal(Path.GetFullPath(g.Root), GameLocator.Validate(g.Root));
    }

    [Fact]
    public void Validate_ResolvesFromASteamCommonDir()
    {
        using var g = new TempDir();   // g.Root stands in for steamapps/common
        var root = Path.Combine(g.Root, "GIRLS' FRONTLINE 2 EXILIUM");
        MakeInstall(root);
        Assert.Equal(Path.GetFullPath(root), GameLocator.Validate(g.Root));
    }

    [Fact]
    public void Validate_RejectsNullEmptyOrMissing_WithAReason()
    {
        Assert.Null(GameLocator.Validate(null));
        Assert.Null(GameLocator.Validate("   "));
        Assert.Null(GameLocator.Validate(@"Z:\nope\does\not\exist"));
        Assert.NotNull(GameLocator.ValidateDetailed(@"Z:\nope\does\not\exist").Problem);
    }

    [Fact]
    public void ParseLibraryPaths_ExtractsAndUnescapes()
    {
        // a trimmed libraryfolders.vdf; Steam doubles the backslashes, which we un-escape
        var vdf = "\"libraryfolders\"\n{\n" +
                  "  \"0\" { \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\" }\n" +
                  "  \"1\" { \"path\"\t\t\"D:\\\\SteamLibrary\" }\n}";
        Assert.Equal(
            new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" },
            GameLocator.ParseLibraryPaths(vdf).ToArray());
    }

    [Fact]
    public void ParseLibraryPaths_EmptyOrNull_YieldsNothing()
    {
        Assert.Empty(GameLocator.ParseLibraryPaths(null));
        Assert.Empty(GameLocator.ParseLibraryPaths("no path keys in here"));
    }

    [Fact]
    public void SteamCommonDirsFrom_RootPlusVdfLibraries_DedupesRoots_InOrder()
    {
        var vdf = "\"libraryfolders\" { \"1\" { \"path\" \"D:\\\\Games\\\\Steam\" } }";
        string? Read(string p) =>
            string.Equals(p, Path.Combine(@"C:\Steam", "steamapps", "libraryfolders.vdf"), StringComparison.OrdinalIgnoreCase)
                ? vdf : null;

        // the same root passed twice (with/without trailing slash) must collapse to one
        var got = GameLocator.SteamCommonDirsFrom(new[] { @"C:\Steam", @"C:\Steam\" }, Read);

        Assert.Equal(
            new[]
            {
                Path.Combine(@"C:\Steam", "steamapps", "common"),         // the root's own library
                Path.Combine(@"D:\Games\Steam", "steamapps", "common"),  // the extra library from the vdf
            },
            got.ToArray());
    }

    [Fact]
    public void SteamCommonDirsFrom_NoVdf_StillReturnsRootCommon()
    {
        var got = GameLocator.SteamCommonDirsFrom(new[] { @"C:\Steam" }, _ => null);
        Assert.Equal(new[] { Path.Combine(@"C:\Steam", "steamapps", "common") }, got.ToArray());
    }
}
