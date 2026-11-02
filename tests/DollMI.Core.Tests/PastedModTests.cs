using System.IO;
using DollMI.Core.Library;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// A mod made from pasted ini text (PastedMod.cs): the shallow check that refuses text that cannot be a mod,
/// and the folder it writes, imported through the ordinary importer. Temp dirs only.
/// </summary>
public class PastedModTests
{
    private const string Hide = "[TextureOverrideHair]\nhash = 0123abcd\nhandling = skip\n";

    [Theory]
    [InlineData(Hide)]
    [InlineData("; a hide\r\n\r\n[TextureOverrideHair]\r\nhash = 0123abcd\r\nhandling = skip")]
    [InlineData("[Constants]\nglobal $x = 1\n[KeyX]\nkey = VK_F7\n$x = 0,1\n")]
    public void Ini_text_with_sections_is_accepted(string text)
    {
        Assert.Null(PastedMod.Problem("Hair hide", text));
    }

    [Theory]
    [InlineData("", "Give the mod a name.")]
    [InlineData("...", "Give the mod a name.")]
    public void A_name_with_nothing_usable_is_refused(string name, string expected)
    {
        Assert.Equal(expected, PastedMod.Problem(name, Hide));
    }

    [Theory]
    [InlineData("   \n  ", "Paste the mod's ini text.")]
    [InlineData("; only a comment", "The text has no [section]. Paste the whole ini, from its first [section] line.")]
    [InlineData("hash = 0123abcd\n[TextureOverrideHair]", "Line 1 comes before any [section]. Start the text with a [section] line.")]
    [InlineData("[TextureOverrideHair\nhash = 1", "Line 1 has no closing ]. Add one after the section name.")]
    [InlineData("[TextureOverrideHair]\n[ ]", "Line 2 has an empty section name. Put the name between [ and ].")]
    public void Text_that_cannot_be_a_mod_is_refused_with_the_line(string text, string expected)
    {
        Assert.Equal(expected, PastedMod.Problem("Hair hide", text));
    }

    [Fact]
    public void A_pasted_mod_lands_off_with_its_name_and_character()
    {
        using var t = new TempDir();
        string mods = t.At("3dmigoto/Mods");
        Directory.CreateDirectory(mods);

        string dir = PastedMod.Write(t.At("paste"), "Hair: hide", Hide, " Alpha ");
        var outcome = new ModImporter(mods).Import(dir);

        Assert.True(outcome.Accepted);
        Assert.Equal("Hair_ hide", outcome.Key);                     // the name made safe for a folder
        Assert.Equal("Hair: hide", outcome.Entry!.Name);              // the card shows the name as typed
        Assert.Equal("Alpha", outcome.Entry.Character);
        Assert.False(outcome.Entry.Enabled);
        Assert.Equal(Hide.Replace("\n", "\r\n"),
            File.ReadAllText(Path.Combine(mods, "DISABLED_Hair_ hide", PastedMod.IniName)));
    }

    [Fact]
    public void A_pasted_mod_whose_name_is_taken_asks_like_any_import()
    {
        using var t = new TempDir();
        string mods = t.At("3dmigoto/Mods");
        Directory.CreateDirectory(Path.Combine(mods, "Hair hide"));

        var outcome = new ModImporter(mods).Import(PastedMod.Write(t.At("paste"), "Hair hide", Hide, null));

        Assert.False(outcome.Accepted);
        Assert.True(outcome.NameTaken);
    }
}
