using System.Globalization;
using System.IO;
using System.Linq;
using DollMI.App;
using DollMI.App.Views;
using DollMI.Core.Tests.Support;
using DollMI.Core.Text;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>Which language a launch starts in, what the Settings Language row offers and stores, and what
/// the language choice changes at startup.</summary>
public class LanguageTests
{
    [Theory]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-SG", "zh-Hans")]
    [InlineData("zh-Hans", "zh-Hans")]
    [InlineData("en-US", "en")]
    [InlineData("zh-TW", "en")]
    [InlineData("ja-JP", "en")]
    public void With_nothing_stored_a_launch_follows_the_windows_display_language(string system, string expected)
    {
        Assert.Equal(expected, Catalog.Initial(null, CultureInfo.GetCultureInfo(system)));
        Assert.Equal(expected, Catalog.Initial("  ", CultureInfo.GetCultureInfo(system)));
    }

    [Theory]
    [InlineData("en", "zh-CN", "en")]
    [InlineData("zh-Hans", "en-US", "zh-Hans")]
    [InlineData("qps-ploc", "en-US", "qps-ploc")]
    [InlineData("xx", "zh-CN", "en")]
    public void A_stored_choice_wins_over_the_windows_display_language(string stored, string system, string expected)
    {
        Assert.Equal(expected, Catalog.Initial(stored, CultureInfo.GetCultureInfo(system)));
    }

    [Theory]
    [InlineData("en", "English")]
    [InlineData("zh-Hans", "中文（简体）")]
    public void With_nothing_stored_the_row_opens_on_the_language_this_launch_runs_in(string running, string shown)
    {
        var (choices, opened) = LanguageRow.Choices(null, running);

        Assert.Equal(new[] { "English", "中文（简体）" }, choices.Select(c => c.DisplayName));
        Assert.Equal(shown, opened.DisplayName);
    }

    [Theory]
    [InlineData("zh-CN", "中文（简体）")]
    [InlineData("ZH-HANS", "中文（简体）")]
    [InlineData("EN", "English")]
    public void A_stored_tag_opens_on_the_listed_language_it_selects(string stored, string shown)
    {
        var (choices, opened) = LanguageRow.Choices(stored, Catalog.English);

        Assert.Equal(2, choices.Count);
        Assert.Equal(shown, opened.DisplayName);
    }

    [Fact]
    public void A_stored_tag_the_row_does_not_list_opens_on_an_item_showing_it()
    {
        var (choices, opened) = LanguageRow.Choices("qps-ploc", Catalog.English);

        Assert.Equal(3, choices.Count);
        Assert.Equal("qps-ploc", opened.DisplayName);
        Assert.Null(LanguageRow.Stored(opened, opened));
    }

    [Fact]
    public void A_save_stores_nothing_unless_the_row_was_changed_and_stores_english_explicitly()
    {
        var (choices, opened) = LanguageRow.Choices(null, Catalog.SimplifiedChinese);
        var english = choices.Single(c => c.Tag == Catalog.English);

        Assert.Null(LanguageRow.Stored(opened, opened));
        Assert.Null(LanguageRow.Stored(null, opened));
        Assert.Equal("en", LanguageRow.Stored(english, opened));
    }

    [Fact]
    public void Only_a_chinese_session_names_the_simplified_chinese_font()
    {
        var options = Program.ChineseFallback(Catalog.SimplifiedChinese);

        Assert.NotNull(options);
        Assert.Equal("Microsoft YaHei UI", options!.FontFallbacks!.Single().FontFamily.Name);
        Assert.Null(Program.ChineseFallback(Catalog.English));
        Assert.Null(Program.ChineseFallback(Catalog.Pseudo));
    }

    [Theory]
    [InlineData(@"C:\DollMI\DollMI.exe", true)]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void Only_the_apps_own_executable_can_start_it_again(string? processPath, bool expected)
    {
        Assert.Equal(expected, Program.CanRelaunch(processPath));
    }

    [Fact]
    public void The_language_is_remembered_and_a_file_without_one_follows_windows()
    {
        using var temp = new TempDir();
        File.WriteAllText(Path.Combine(temp.Root, "app_config.json"), "{ \"game_dir\": null }");
        var settings = GameSettings.Load(temp.Root);
        Assert.Null(settings.Language);

        settings.Language = Catalog.SimplifiedChinese;
        Assert.True(settings.Save(temp.Root).Persisted);

        Assert.Equal("zh-Hans", GameSettings.Load(temp.Root).Language);
    }
}
