using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using DollMI.Core.Library;
using DollMI.Core.Packaging;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// Adding a mod: from a folder or from a zip, landing as one folder under the disabled prefix so an import
/// turns nothing on. Also the two refusals — a name already in the library, and a package the extractor
/// rejects — each of which must leave the library exactly as it was.
/// </summary>
public class ModImporterTests
{
    private static string ModsDir(TempDir t)
    {
        string mods = t.At("3dmigoto/Mods");
        Directory.CreateDirectory(mods);
        return mods;
    }

    /// <summary>A mod folder on disk, outside the library — what a user drags onto the window.</summary>
    private static string LooseMod(TempDir t, string name, string? sidecar = null)
    {
        string dir = t.At(Path.Combine("downloads", name));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "mod.ini"), "[TextureOverride]");
        File.WriteAllText(Path.Combine(dir, "body.buf"), "data");
        if (sidecar is not null) File.WriteAllText(Path.Combine(dir, "gf2mod.json"), sidecar);
        return dir;
    }

    private static void MakeZip(string path, IEnumerable<(string Name, string Body)> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (name, body) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            var bytes = System.Text.Encoding.UTF8.GetBytes(body);
            s.Write(bytes, 0, bytes.Length);
        }
    }

    // ---- folder import -------------------------------------------------------

    [Fact]
    public void A_folder_lands_under_the_disabled_prefix_so_the_import_turns_nothing_on()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string src = LooseMod(t, "Cool Jacket");

        var outcome = new ModImporter(mods).Import(src);

        Assert.True(outcome.Accepted);
        Assert.Equal("Cool Jacket", outcome.Key);
        Assert.True(Directory.Exists(Path.Combine(mods, "DISABLED_Cool Jacket")));
        Assert.Equal("data", File.ReadAllText(Path.Combine(mods, "DISABLED_Cool Jacket", "body.buf")));

        var card = Assert.Single(new ModLibrary(mods).Cards());
        Assert.False(card.Enabled);
        Assert.Equal(LibraryStatus.Off, card.Status);
    }

    [Fact]
    public void The_users_own_copy_is_left_where_it_stands()
    {
        using var t = new TempDir();
        string src = LooseMod(t, "Cool Jacket");

        new ModImporter(ModsDir(t)).Import(src);

        Assert.True(Directory.Exists(src));   // copied in, never moved
    }

    [Fact]
    public void A_source_folder_already_carrying_the_prefix_does_not_get_a_second_one()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string src = LooseMod(t, "DISABLED_Cool Jacket");

        var outcome = new ModImporter(mods).Import(src);

        Assert.Equal("Cool Jacket", outcome.Key);
        Assert.True(Directory.Exists(Path.Combine(mods, "DISABLED_Cool Jacket")));
    }

    [Fact]
    public void A_dropped_folder_goes_through_the_same_gate_a_zip_does()
    {
        // A folder was unpacked from a package somewhere else, so it is no more trusted than the package
        // was: nothing executable comes across, and what was left out is named.
        using var t = new TempDir();
        string mods = ModsDir(t);
        string src = LooseMod(t, "Cool Jacket");
        File.WriteAllText(Path.Combine(src, "installer.exe"), "MZ");
        File.WriteAllText(Path.Combine(src, "setup.bat"), "echo");

        var outcome = new ModImporter(mods).Import(src);

        Assert.True(outcome.Accepted);
        Assert.Equal(new[] { "installer.exe", "setup.bat" }, outcome.Skipped.OrderBy(s => s).ToArray());
        Assert.False(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "installer.exe")));
        Assert.False(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "setup.bat")));
        Assert.True(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "mod.ini")));
    }

    [Fact]
    public void A_folder_over_the_caps_is_refused_and_the_library_is_left_alone()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string src = LooseMod(t, "Huge");
        for (int i = 0; i < 8; i++) File.WriteAllText(Path.Combine(src, $"tex{i}.dds"), "x");

        // The shipped caps need thousands of files to reach, so the gate is driven directly at test scale.
        var tooMany = Assert.Throws<PackageRejectedException>(
            () => ModImporter.GatedCopy(src, t.At("staged1"), new ArchiveLimits(MaxEntries: 3)));
        Assert.Contains("files and folders", tooMany.Message);

        var tooBig = Assert.Throws<PackageRejectedException>(
            () => ModImporter.GatedCopy(src, t.At("staged2"), new ArchiveLimits(MaxTotalUncompressed: 4)));
        Assert.Contains("MB", tooBig.Message);

        Assert.Empty(Directory.GetDirectories(mods));
    }

    [Fact]
    public void A_junction_inside_a_dropped_folder_is_skipped_not_followed()
    {
        // A naive recursive copy walks through a junction, so a folder holding one that points at an ancestor
        // copies until the path length or the disk gives out. Reparse points are reported and stepped over.
        using var t = new TempDir();
        string src = LooseMod(t, "Cool Jacket");
        string outside = t.At("elsewhere");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "not-mine.dds"), "x");
        MakeJunction(Path.Combine(src, "link"), outside);

        var skipped = ModImporter.GatedCopy(src, t.At("staged"), ArchiveLimits.Default);

        Assert.Contains("link", skipped);
        Assert.False(Directory.Exists(t.At("staged/link")));
        Assert.True(File.Exists(t.At("staged/mod.ini")));    // the real files still came across
    }

    /// <summary>A directory junction, which an ordinary account can create (unlike a symlink). Asserts it
    /// landed rather than skipping the test, so a machine where this fails says so.</summary>
    private static void MakeJunction(string link, string target)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), $"could not create a junction at {link}");
        Assert.True(new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    // ---- zip import ----------------------------------------------------------

    [Fact]
    public void A_zip_wrapping_the_mod_in_one_folder_is_named_after_that_folder()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string zip = t.At("downloads/whatever-1234.zip");
        MakeZip(zip, new[] { ("Cool Jacket/mod.ini", "[TextureOverride]"), ("Cool Jacket/body.buf", "data") });

        var outcome = new ModImporter(mods).Import(zip);

        Assert.True(outcome.Accepted);
        Assert.Equal("Cool Jacket", outcome.Key);   // the wrapper folder names the mod, not the download
        Assert.True(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "mod.ini")));
    }

    [Fact]
    public void A_zip_with_the_mod_at_its_root_is_named_after_the_archive()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string zip = t.At("downloads/Cool Jacket.zip");
        MakeZip(zip, new[] { ("mod.ini", "[TextureOverride]"), ("body.buf", "data") });

        var outcome = new ModImporter(mods).Import(zip);

        Assert.True(outcome.Accepted);
        Assert.Equal("Cool Jacket", outcome.Key);   // nothing inside names it, so the archive does
        Assert.True(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "mod.ini")));
    }

    [Fact]
    public void The_mods_own_subfolders_survive_the_import()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string zip = t.At("downloads/m.zip");
        MakeZip(zip, new[]
        {
            ("Cool Jacket/mod.ini", "[TextureOverride]"),
            ("Cool Jacket/textures/skin.dds", "dds"),
        });

        new ModImporter(mods).Import(zip);

        Assert.True(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "textures", "skin.dds")));
    }

    [Fact]
    public void Files_the_extractor_skipped_are_reported_not_silently_dropped()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string zip = t.At("downloads/Cool Jacket.zip");
        MakeZip(zip, new[] { ("mod.ini", "[x]"), ("installer.exe", "MZ") });

        var outcome = new ModImporter(mods).Import(zip);

        Assert.True(outcome.Accepted);
        Assert.Contains("installer.exe", outcome.Skipped);
        Assert.False(File.Exists(Path.Combine(mods, "DISABLED_Cool Jacket", "installer.exe")));
    }

    [Fact]
    public void A_package_the_extractor_refuses_leaves_the_library_untouched()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string notZip = t.At("downloads/mod.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(notZip)!);
        File.WriteAllText(notZip, "this is not a zip file");

        var outcome = new ModImporter(mods).Import(notZip);

        Assert.False(outcome.Accepted);
        Assert.NotEmpty(outcome.Issues);
        Assert.Empty(Directory.GetDirectories(mods));
    }

    [Fact]
    public void A_path_with_nothing_at_it_is_refused_rather_than_throwing()
    {
        using var t = new TempDir();
        var outcome = new ModImporter(ModsDir(t)).Import(t.At("downloads/gone.zip"));

        Assert.False(outcome.Accepted);
        Assert.NotEmpty(outcome.Issues);
    }

    // ---- the name-already-taken refusal --------------------------------------

    [Fact]
    public void A_name_already_in_the_library_is_refused_and_nothing_is_overwritten()
    {
        // The folder already there may be a different author's mod under the same name, and this app cannot
        // tell which one the user meant to keep — so it refuses instead of clobbering one of them.
        using var t = new TempDir();
        string mods = ModsDir(t);
        var importer = new ModImporter(mods);
        importer.Import(LooseMod(t, "Cool Jacket"));

        string second = t.At("downloads2/Cool Jacket");
        Directory.CreateDirectory(second);
        File.WriteAllText(Path.Combine(second, "mod.ini"), "[TextureOverride]");
        File.WriteAllText(Path.Combine(second, "body.buf"), "different");

        var outcome = importer.Import(second);

        Assert.False(outcome.Accepted);
        Assert.True(outcome.NameTaken);
        Assert.Contains("already in your library", Assert.Single(outcome.Issues));
        Assert.Equal("data", File.ReadAllText(Path.Combine(mods, "DISABLED_Cool Jacket", "body.buf")));
    }

    [Fact]
    public void A_name_taken_by_an_ACTIVE_mod_is_refused_too()
    {
        // Identity ignores the prefix, so an enabled mod claims the name just as an off one does.
        using var t = new TempDir();
        string mods = ModsDir(t);
        Directory.CreateDirectory(Path.Combine(mods, "Cool Jacket"));

        var outcome = new ModImporter(mods).Import(LooseMod(t, "Cool Jacket"));

        Assert.False(outcome.Accepted);
        Assert.True(outcome.NameTaken);
        Assert.Contains("already in your library", Assert.Single(outcome.Issues));
    }

    [Theory]
    [InlineData("Cool Jacket", "Cool Jacket")]
    [InlineData("DISABLED_Cool Jacket", "DISABLED_Cool Jacket")]
    public void A_replace_brings_the_new_version_in_and_keeps_the_mods_on_off_state(string existing, string expected)
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string old = Path.Combine(mods, existing);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "body.buf"), "old");

        var outcome = new ModImporter(mods).Import(LooseMod(t, "Cool Jacket"), replace: true);

        Assert.True(outcome.Accepted);
        Assert.True(outcome.Replaced);
        Assert.Equal(new[] { expected }, Directory.GetDirectories(mods).Select(Path.GetFileName).ToArray());
        Assert.Equal("data", File.ReadAllText(Path.Combine(mods, expected, "body.buf")));
    }

    [Fact]
    public void A_replace_never_picks_between_two_folders_claiming_the_name()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        Directory.CreateDirectory(Path.Combine(mods, "Cool Jacket"));
        Directory.CreateDirectory(Path.Combine(mods, "DISABLED_Cool Jacket"));

        var outcome = new ModImporter(mods).Import(LooseMod(t, "Cool Jacket"), replace: true);

        Assert.False(outcome.Accepted);
        Assert.False(outcome.NameTaken);
        Assert.Equal(2, Directory.GetDirectories(mods).Length);
    }

    [Fact]
    public void Asking_for_a_replace_when_the_name_is_free_is_a_plain_import()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);

        var outcome = new ModImporter(mods).Import(LooseMod(t, "Cool Jacket"), replace: true);

        Assert.True(outcome.Accepted);
        Assert.False(outcome.Replaced);
        Assert.True(Directory.Exists(Path.Combine(mods, "DISABLED_Cool Jacket")));
    }

    // ---- names that a folder cannot carry ------------------------------------

    [Fact]
    public void A_name_with_characters_a_folder_cannot_carry_is_reduced_not_refused()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string zip = t.At("downloads/Cool: Jacket <v2>.zip");
        MakeZip(zip, new[] { ("mod.ini", "[x]") });

        var outcome = new ModImporter(mods).Import(zip);

        Assert.True(outcome.Accepted);
        Assert.DoesNotContain(':', outcome.Key);
        Assert.True(Directory.Exists(Path.Combine(mods, ModLibrary.FolderNameFor(outcome.Key, false))));
    }

    [Fact]
    public void SanitizeKey_dropsTrailingDotsAndSpaces_WindowsWouldSilentlyEatThem()
    {
        Assert.Equal("mod", ModImporter.SanitizeKey("mod. "));
        Assert.Equal("a_b", ModImporter.SanitizeKey("a/b"));
        Assert.Equal("jacket", ModImporter.SanitizeKey("DISABLED_jacket"));
        Assert.Equal("", ModImporter.SanitizeKey("   "));
    }

    [Fact]
    public void SanitizeKey_leavesNoNameTheLibraryWouldNotSee()
    {
        // A dot-prefixed folder is skipped by the library's read, and a folder still saying DISABLED under
        // the prefix this app adds would read as a different mod than the one that was imported. Neither can
        // come out of a name, however the two are stacked or however a replaced character makes one.
        Assert.Equal("jacket", ModImporter.SanitizeKey(".jacket"));
        Assert.Equal("jacket", ModImporter.SanitizeKey("...jacket"));
        Assert.Equal("jacket", ModImporter.SanitizeKey("DISABLED_DISABLED_jacket"));
        Assert.Equal("jacket", ModImporter.SanitizeKey(".DISABLED_.jacket"));
        Assert.Equal("jacket", ModImporter.SanitizeKey("DISABLED/jacket"));   // the slash becomes the prefix
        Assert.Equal("jacket", ModImporter.SanitizeKey("Disabled jacket"));   // the host would skip it as named
        Assert.Equal("", ModImporter.SanitizeKey("..."));                     // nothing left: the caller refuses
    }

    [Fact]
    public void A_doubly_prefixed_folder_is_the_same_mod_as_a_singly_prefixed_one()
    {
        using var t = new TempDir();
        var lib = new ModLibrary(ModsDir(t));
        Directory.CreateDirectory(Path.Combine(lib.ModsDir, "DISABLED_DISABLED_jacket"));

        Assert.Equal("jacket", Assert.Single(lib.Cards()).Key);
    }

    // ---- the outcome the front-end binds to ----------------------------------

    [Fact]
    public void An_accepted_import_carries_the_name_the_card_will_show()
    {
        using var t = new TempDir();
        string mods = ModsDir(t);
        string src = LooseMod(t, "vesna_jacket", """{"name":"Vesna jacket","outfit":"Winter"}""");

        var outcome = new ModImporter(mods).Import(src);

        Assert.Equal("Vesna jacket", outcome.Name);        // the sidecar's name, not the folder's
        Assert.Equal("vesna_jacket", outcome.Key);
        Assert.Equal("Winter", outcome.Entry!.Outfit);
    }

    [Fact]
    public void A_refused_import_has_no_name_to_show()
    {
        using var t = new TempDir();
        var outcome = new ModImporter(ModsDir(t)).Import(t.At("downloads/gone.zip"));

        Assert.False(outcome.Accepted);
        Assert.Null(outcome.Name);
    }
}
