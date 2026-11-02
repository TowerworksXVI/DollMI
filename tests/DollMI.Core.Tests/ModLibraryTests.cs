using System.IO;
using System.Linq;
using DollMI.Core.Library;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The library derived from the mods folder alone: a mod is one folder, its on/off state is the disabled
/// prefix on its name, and the toggle is that rename. Also the fail-closed rule — two folders claiming one
/// mod refuse both mutating ops rather than acting on whichever the enumeration happened to hand back first.
/// Synthetic folders in a temp dir; the shipped host is never touched.
/// </summary>
public class ModLibraryTests
{
    /// <summary>A mod folder, optionally with the sidecar a built mod ships.</summary>
    private static string WriteMod(string modsDir, string folderName, string? sidecar = null)
    {
        string dir = Path.Combine(modsDir, folderName);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "mod.ini"), "[TextureOverride]");
        if (sidecar is not null) File.WriteAllText(Path.Combine(dir, "gf2mod.json"), sidecar);
        return dir;
    }

    private static ModLibrary At(TempDir t)
    {
        string mods = t.At("3dmigoto/Mods");
        Directory.CreateDirectory(mods);
        return new ModLibrary(mods);
    }

    // ---- cards ---------------------------------------------------------------

    [Fact]
    public void A_plain_folder_is_a_card_named_after_itself()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "Cool Jacket");

        var card = Assert.Single(lib.Cards());

        Assert.Equal("Cool Jacket", card.Key);
        Assert.Equal("Cool Jacket", card.Name);       // no sidecar: the folder name is the whole identity
        Assert.Equal("", card.Version);
        Assert.True(card.Enabled);
        Assert.Equal(LibraryStatus.Active, card.Status);
    }

    [Fact]
    public void The_disabled_prefix_is_the_off_state_and_never_part_of_the_identity()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "DISABLED_Cool Jacket");

        var card = Assert.Single(lib.Cards());

        Assert.Equal("Cool Jacket", card.Key);        // the key is the same mod either way
        Assert.False(card.Enabled);
        Assert.Equal(LibraryStatus.Off, card.Status);
    }

    [Theory]
    [InlineData("DISABLEDCool Jacket")]
    [InlineData("DISABLED Cool Jacket")]
    [InlineData("disabled_Cool Jacket")]
    [InlineData("Disabled-Cool Jacket")]
    public void Any_name_the_host_skips_reads_off_under_the_mods_own_name(string folder)
    {
        // The host's exclude_recursive = DISABLED* is caseless and needs no separator, so every one of these
        // is skipped in game; the card has to say so rather than show it active.
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, folder);

        var card = Assert.Single(lib.Cards());

        Assert.Equal("Cool Jacket", card.Key);
        Assert.False(card.Enabled);
    }

    [Fact]
    public void A_hand_named_disabled_folder_turns_on_under_the_mods_own_name()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "DISABLED jacket");

        Assert.True(lib.SetEnabled("jacket", true).Ok);

        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "jacket")));
        Assert.True(Assert.Single(lib.Cards()).Enabled);
    }

    [Fact]
    public void The_sidecar_names_the_card_when_the_mod_ships_one()
    {
        using var t = new TempDir();
        var lib = At(t);
        string dir = WriteMod(lib.ModsDir, "vesna_jacket",
            """
            {"schema":1,"name":"Vesna jacket","version":"2.1","author":"TestAuthor",
             "description":"A recoloured jacket.","character":"Vesna","outfit":"Winter Coat",
             "preview":"preview.png"}
            """);
        File.WriteAllText(Path.Combine(dir, "preview.png"), "x");

        var card = Assert.Single(lib.Cards());

        Assert.Equal("vesna_jacket", card.Key);       // identity stays the folder; only the display changes
        Assert.Equal("Vesna jacket", card.Name);
        Assert.Equal("2.1", card.Version);
        Assert.Equal("TestAuthor", card.Author);
        Assert.Equal("A recoloured jacket.", card.Description);
        Assert.Equal("Vesna", card.Character);
        Assert.Equal("Winter Coat", card.Outfit);
        Assert.Equal(Path.Combine(dir, "preview.png"), card.Preview);
    }

    [Fact]
    public void A_preview_named_with_a_path_is_taken_as_a_name_and_never_followed_out_of_the_mod()
    {
        // The preview sits at the root of the mod's own folder. A sidecar naming a path is read for the file
        // name alone, so nothing points the card at an image somewhere else on the disk.
        using var t = new TempDir();
        var lib = At(t);
        string dir = WriteMod(lib.ModsDir, "m", """{"preview":"../../elsewhere/preview.png"}""");
        File.WriteAllText(Path.Combine(dir, "preview.png"), "x");

        Assert.Equal(Path.Combine(dir, "preview.png"), Assert.Single(lib.Cards()).Preview);
    }

    [Fact]
    public void A_sidecar_far_too_large_to_be_one_is_not_read_at_all()
    {
        // Metadata for one mod is a few hundred bytes. Anything at this size is not a sidecar, and the way to
        // find that out must not be to load it into memory first.
        using var t = new TempDir();
        var lib = At(t);
        string dir = WriteMod(lib.ModsDir, "hand made");
        File.WriteAllText(Path.Combine(dir, "gf2mod.json"),
            """{"name":"Ignored","description":" """ + new string('x', 1_100_000) + """ "}""");

        Assert.Equal("hand made", Assert.Single(lib.Cards()).Name);   // still a mod; just no metadata
    }

    [Fact]
    public void A_sidecar_with_missing_or_blank_fields_falls_back_to_the_folder_name()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "karst_body", """{"schema":1,"name":"   ","character":null}""");

        var card = Assert.Single(lib.Cards());

        Assert.Equal("karst_body", card.Name);        // every field is nullable; nothing invents a value
        Assert.Equal("", card.Character);
        Assert.Equal("", card.Preview);
    }

    [Fact]
    public void An_unreadable_sidecar_still_shows_the_mod()
    {
        // A mod whose metadata can't be parsed is still a mod the host will load; hiding it behind a parse
        // error would make a working folder invisible.
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "hand made", "{ not valid json");

        var card = Assert.Single(lib.Cards());
        Assert.Equal("hand made", card.Name);
    }

    [Fact]
    public void A_preview_the_sidecar_names_but_the_mod_did_not_ship_is_not_offered()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "m", """{"preview":"preview.png"}""");

        Assert.Equal("", Assert.Single(lib.Cards()).Preview);
    }

    [Fact]
    public void Cards_puts_active_mods_first_then_orders_by_character_and_name()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "DISABLED_b_off", """{"character":"Alpha"}""");
        WriteMod(lib.ModsDir, "z_on", """{"character":"Zeta"}""");
        WriteMod(lib.ModsDir, "a_on", """{"character":"Alpha"}""");

        Assert.Equal(new[] { "a_on", "z_on", "b_off" }, lib.Cards().Select(c => c.Key).ToArray());
    }

    [Fact]
    public void Dot_folders_are_not_mods()
    {
        // An imported mod can never be named with a leading dot, so a dot-folder in here belongs to some
        // tool rather than to a mod.
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "real");
        WriteMod(lib.ModsDir, ".git");

        Assert.Equal("real", Assert.Single(lib.Cards()).Key);
    }

    // ---- toggle --------------------------------------------------------------

    [Fact]
    public void Turning_a_mod_off_renames_its_folder_under_the_prefix()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "jacket");

        Assert.True(lib.SetEnabled("jacket", false).Ok);

        Assert.False(Directory.Exists(Path.Combine(lib.ModsDir, "jacket")));
        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "DISABLED_jacket")));
        Assert.False(Assert.Single(lib.Cards()).Enabled);
    }

    [Fact]
    public void Turning_a_mod_on_takes_the_prefix_back_off()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "DISABLED_jacket");

        Assert.True(lib.SetEnabled("jacket", true).Ok);

        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "jacket")));
        Assert.True(Assert.Single(lib.Cards()).Enabled);
    }

    [Fact]
    public void A_toggle_to_the_state_it_is_already_in_changes_nothing_and_is_not_a_failure()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "jacket");

        var r = lib.SetEnabled("jacket", true);

        Assert.Equal(ModLibrary.ToggleOutcome.AlreadySet, r.Outcome);
        Assert.True(r.Ok);
        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "jacket")));
    }

    [Fact]
    public void A_toggle_of_a_mod_that_is_not_there_says_so_and_suggests_the_near_miss()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "jacket");

        var r = lib.SetEnabled("jackt", false);

        Assert.Equal(ModLibrary.ToggleOutcome.NotInLibrary, r.Outcome);
        Assert.False(r.Ok);
        Assert.Contains("jacket", r.Detail!);
    }

    // ---- remove --------------------------------------------------------------

    [Fact]
    public void Remove_deletes_the_folder_whatever_state_it_is_in()
    {
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "on_one");
        WriteMod(lib.ModsDir, "DISABLED_off_one");

        Assert.True(lib.Remove("on_one").Ok);
        Assert.True(lib.Remove("off_one").Ok);

        Assert.Empty(lib.Cards());
    }

    [Fact]
    public void Remove_of_a_mod_that_is_not_there_says_so()
    {
        using var t = new TempDir();
        var lib = At(t);

        var r = lib.Remove("nothing");

        Assert.Equal(ModLibrary.RemoveOutcome.NotInLibrary, r.Outcome);
        Assert.False(r.Ok);
    }

    // ---- the fail-closed duplicate rule --------------------------------------

    [Fact]
    public void Two_folders_claiming_one_mod_are_a_duplicate_and_both_mutating_ops_refuse()
    {
        // A mod present both on and off is ambiguous: the card describes one folder and a toggle would act on
        // whichever the enumeration handed back first. Fail closed, name both folders, and let the user pick.
        using var t = new TempDir();
        var lib = At(t);
        WriteMod(lib.ModsDir, "jacket");
        WriteMod(lib.ModsDir, "DISABLED_jacket");

        var card = Assert.Single(lib.Cards());
        Assert.Equal(LibraryStatus.Duplicate, card.Status);
        Assert.Equal(2, card.DuplicateFolders.Count);

        var toggled = lib.SetEnabled("jacket", false);
        Assert.Equal(ModLibrary.ToggleOutcome.Duplicate, toggled.Outcome);
        Assert.Contains("jacket", toggled.Detail!);

        var removed = lib.Remove("jacket");
        Assert.Equal(ModLibrary.RemoveOutcome.Duplicate, removed.Outcome);

        // nothing was touched — both folders survive the refusal
        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "jacket")));
        Assert.True(Directory.Exists(Path.Combine(lib.ModsDir, "DISABLED_jacket")));
    }

    [Fact]
    public void A_mods_folder_that_is_not_there_yet_reads_as_an_empty_library()
    {
        using var t = new TempDir();
        Assert.Empty(new ModLibrary(t.At("never-created")).Cards());
    }
}
