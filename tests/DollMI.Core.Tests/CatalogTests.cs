using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using DollMI.App;
using DollMI.Core.Text;
using DollMI.Tools.GenStrings;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>The tests that change the process's UI language or turn pseudolocalization on. They run alone,
/// after every parallel test, because every other test reads the catalogs and expects English.</summary>
[CollectionDefinition("UiCulture", DisableParallelization = true)]
public sealed class UiCultureCollection { }

/// <summary>The string catalogs: each generated accessor matches its resx, every entry carries its comment,
/// translations keep the English holes and sentence ends, and the runtime reads and formats as the app
/// expects.</summary>
public class CatalogTests
{
    public static TheoryData<string> Catalogs => new() { nameof(CoreStrings), nameof(Strings) };

    private static Type Accessor(string catalog) => catalog switch
    {
        nameof(CoreStrings) => typeof(CoreStrings),
        nameof(Strings) => typeof(Strings),
        _ => throw new ArgumentOutOfRangeException(nameof(catalog)),
    };

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DollMI.slnx")))
            dir = dir.Parent;
        Assert.True(dir is not null, "no DollMI.slnx above " + AppContext.BaseDirectory + "; the test layout moved");
        return dir!.FullName;
    }

    private static string ResxPath(string fileName) => Path.Combine(AppContext.BaseDirectory, "catalog", fileName);

    private static IReadOnlyList<CatalogEntry> Entries(string catalog)
    {
        var (entries, problems) = ResxCatalog.Read(ResxPath(catalog + ".resx"), catalog);
        Assert.Empty(problems);
        return entries;
    }

    private static ResourceManager Rm(string catalog) =>
        (ResourceManager)Accessor(catalog).GetField("Rm", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private static IEnumerable<PropertyInfo> Properties(Type accessor) =>
        accessor.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

    private static IEnumerable<MethodInfo> Methods(Type accessor) =>
        accessor.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName);

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void The_accessor_has_exactly_one_member_per_resx_entry(string catalog)
    {
        var keys = Entries(catalog).Select(entry => entry.Key).Order(StringComparer.Ordinal);
        var accessor = Accessor(catalog);
        var members = Properties(accessor).Select(p => p.Name).Concat(Methods(accessor).Select(m => m.Name))
            .Order(StringComparer.Ordinal);

        Assert.Equal(keys, members);
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void An_entry_with_holes_is_a_method_taking_one_argument_per_hole_and_a_plain_entry_is_a_property(
        string catalog)
    {
        var accessor = Accessor(catalog);
        var properties = Properties(accessor).ToDictionary(p => p.Name);
        var methods = Methods(accessor).ToDictionary(m => m.Name);
        foreach (var entry in Entries(catalog))
        {
            var holes = ResxCatalog.Holes(entry.Value);
            if (holes.Count == 0)
            {
                Assert.True(properties.ContainsKey(entry.Key), $"{entry.Key} has no holes and must be a property.");
                continue;
            }
            Assert.True(methods.TryGetValue(entry.Key, out var method), $"{entry.Key} has holes and must be a method.");
            Assert.Equal(holes.Max + 1, method!.GetParameters().Length);
        }
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void Every_entry_comment_is_in_the_catalog_shape_and_describes_every_hole(string catalog)
    {
        var (entries, problems) = ResxCatalog.Read(ResxPath(catalog + ".resx"), catalog);

        Assert.Empty(problems);
        Assert.NotEmpty(entries);
    }

    [Fact]
    public void A_comment_that_leaves_a_hole_undescribed_or_breaks_the_shape_is_a_problem_naming_the_key()
    {
        string path = Path.Combine(Path.GetTempPath(), "dollmi-tests", "catalog-" + Guid.NewGuid().ToString("N") + ".resx");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="TwoHoles" xml:space="preserve">
                <value>{0} of {1}</value>
                <comment>surface: label · where: a window · params: {0}=mod · budget: short</comment>
              </data>
              <data name="NoComment" xml:space="preserve">
                <value>Plain</value>
              </data>
              <data name="Misshapen" xml:space="preserve">
                <value>Plain</value>
                <comment>a label somewhere</comment>
              </data>
              <data name="Catalog" xml:space="preserve">
                <value>Plain</value>
                <comment>surface: label · where: a window · budget: short</comment>
              </data>
            </root>
            """);
        try
        {
            var (_, problems) = ResxCatalog.Read(path, "Strings");

            Assert.Contains(problems, p => p.StartsWith("TwoHoles:", StringComparison.Ordinal) && p.Contains("{1}"));
            Assert.Contains(problems, p => p.StartsWith("NoComment:", StringComparison.Ordinal));
            Assert.Contains(problems, p => p.StartsWith("Misshapen:", StringComparison.Ordinal));
            Assert.Contains(problems, p => p.StartsWith("Catalog:", StringComparison.Ordinal));
        }
        finally { File.Delete(path); }
    }

    private static readonly IReadOnlyDictionary<string, (string Folder, string Namespace, string BaseName)> Generated =
        new Dictionary<string, (string, string, string)>
        {
            [nameof(CoreStrings)] = ("DollMI.Core", "DollMI.Core", "DollMI.Core.Text.CoreStrings"),
            [nameof(Strings)] = ("DollMI.App", "DollMI.App", "DollMI.App.Text.Strings"),
        };

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void The_committed_accessor_is_what_the_generator_writes_from_the_committed_resx(string catalog)
    {
        var (folder, ns, baseName) = Generated[catalog];
        string committed = File.ReadAllText(Path.Combine(RepoRoot(), "src", folder, "Text", catalog + ".cs"))
            .Replace("\r\n", "\n");

        string generated = ResxCatalog.Generate(Entries(catalog), "Text/" + catalog + ".resx", ns, catalog, baseName);

        Assert.True(committed == generated,
            $"{catalog}.cs is not what tools/GenStrings writes from {catalog}.resx; re-run the generator.");
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void The_assembly_embeds_the_catalog_under_the_base_name_its_accessor_reads(string catalog)
    {
        var rm = Rm(catalog);

        Assert.Contains(rm.BaseName + ".resources", Accessor(catalog).Assembly.GetManifestResourceNames());
        Assert.Equal(Generated[catalog].BaseName, rm.BaseName);
    }

    /// <summary>Plural pairs whose singular sentence leaves the count out, as "catalog: base key" and the
    /// count's hole. Each one is a reviewed exception for that one hole: every other hole still has to match,
    /// and a translation of the pair still has to keep each entry's own holes.</summary>
    private static readonly Dictionary<string, int> PluralHoleAllowlist = new(StringComparer.Ordinal)
    {
        // "an active mod needs it" names one mod without a number
        ["Strings: GpuWarning"] = 0,
    };

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void Every_one_entry_has_an_other_entry_with_the_same_holes_and_the_reverse(string catalog)
    {
        var values = Entries(catalog).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            string? baseKey = key.EndsWith("_One", StringComparison.Ordinal) ? key[..^4]
                : key.EndsWith("_Other", StringComparison.Ordinal) ? key[..^6]
                : null;
            if (baseKey is null) continue;
            string twin = baseKey + (key.EndsWith("_One", StringComparison.Ordinal) ? "_Other" : "_One");
            Assert.True(values.TryGetValue(twin, out var other), $"{catalog}: '{key}' has no '{twin}'.");
            var holes = ResxCatalog.Holes(value);
            var twinHoles = ResxCatalog.Holes(other!);
            if (PluralHoleAllowlist.TryGetValue($"{catalog}: {baseKey}", out int countHole))
            {
                holes.Remove(countHole);
                twinHoles.Remove(countHole);
            }
            Assert.True(holes.SetEquals(twinHoles), $"{catalog}: '{key}' and '{twin}' do not use the same holes.");
        }
    }

    /// <summary>Read as bytes: an XML parse turns a CRLF into LF, so it cannot see the carriage return a
    /// checkout's line-ending conversion would put into a value. An encoded carriage return is refused too.</summary>
    [Fact]
    public void No_catalog_file_contains_a_carriage_return()
    {
        foreach (string resx in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "catalog"), "*.resx"))
        {
            byte[] bytes = File.ReadAllBytes(resx);
            Assert.False(Array.IndexOf(bytes, (byte)'\r') >= 0, $"{Path.GetFileName(resx)} contains a carriage return.");
            string text = System.Text.Encoding.UTF8.GetString(bytes);
            foreach (string encoded in new[] { "&#13;", "&#xD;", "&#xd;", "&#x0D;", "&#x0d;" })
                Assert.False(text.Contains(encoded, StringComparison.Ordinal),
                    $"{Path.GetFileName(resx)} contains an encoded carriage return.");
        }
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public void The_simplified_chinese_catalog_translates_every_entry_and_nothing_else(string catalog)
    {
        var english = ResxCatalog.ReadRaw(ResxPath(catalog + ".resx")).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        var chinese = ResxCatalog.ReadRaw(ResxPath(catalog + ".zh-Hans.resx")).Select(entry => entry.Key).ToList();

        Assert.Equal(chinese.Count, chinese.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(english.Except(chinese, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Empty(chinese.Except(english, StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_translation_has_only_keys_the_english_has_and_the_same_holes_in_each()
    {
        foreach (string translation in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "catalog"), "*.zh-Hans.resx"))
        {
            string neutralName = Path.GetFileName(translation).Split('.')[0];
            var neutral = ResxCatalog.ReadRaw(ResxPath(neutralName + ".resx"))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
            foreach (var (key, value, _, typed) in ResxCatalog.ReadRaw(translation))
            {
                Assert.False(typed, $"{Path.GetFileName(translation)} '{key}' is not a string.");
                Assert.True(neutral.TryGetValue(key, out var english),
                    $"{Path.GetFileName(translation)} has '{key}', which {neutralName}.resx does not.");
                Assert.True(ResxCatalog.Holes(english!).SetEquals(ResxCatalog.Holes(value)),
                    $"{Path.GetFileName(translation)} '{key}' does not use the same holes as the English.");
            }
        }
    }

    /// <summary>A Chinese entry ends a sentence exactly where its English does, with the full-width twin of
    /// the English mark: a clause the English leaves open for the code to embed stays open, so the frame's
    /// own sentence end is the only one. A closing quote after the mark counts as the mark.</summary>
    [Theory]
    [MemberData(nameof(Catalogs))]
    public void Every_chinese_entry_ends_a_sentence_where_its_english_does_with_the_full_width_mark(string catalog)
    {
        var twin = new Dictionary<char, char> { ['.'] = '。', ['?'] = '？', ['!'] = '！', ['…'] = '…', [':'] = '：' };
        var english = ResxCatalog.ReadRaw(ResxPath(catalog + ".resx"))
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var (key, value, _, _) in ResxCatalog.ReadRaw(ResxPath(catalog + ".zh-Hans.resx")))
        {
            char? englishEnd = End(english[key]);
            char? chineseEnd = End(value);
            char? expected = englishEnd is { } mark && twin.TryGetValue(mark, out char full) ? full : null;
            bool chineseCloses = chineseEnd is { } c && twin.ContainsValue(c);
            if (expected is null ? chineseCloses : chineseEnd != expected) wrong.Add(key);
        }
        Assert.Empty(wrong);

        // The last mark, looking through one closing quote that follows a sentence mark.
        static char? End(string text)
        {
            string value = text.TrimEnd();
            if (value.Length == 0) return null;
            char last = value[^1];
            bool quoteAfterMark = last is '\'' or '"' or '’' or '”' && value.Length > 1
                && value[^2] is '.' or '?' or '!' or '…' or ':' or '。' or '？' or '！' or '：';
            return quoteAfterMark ? value[^2] : last;
        }
    }

    [Fact]
    public void Reading_an_entry_the_catalog_does_not_have_throws_naming_the_key()
    {
        var missingKey = Assert.Throws<InvalidOperationException>(() => Catalog.Get(Rm(nameof(CoreStrings)), "NoSuchEntry"));
        Assert.Contains("NoSuchEntry", missingKey.Message, StringComparison.Ordinal);
        Assert.Contains("DollMI.Core.Text.CoreStrings", missingKey.Message, StringComparison.Ordinal);

        var missingCatalog = Assert.Throws<InvalidOperationException>(() =>
            Catalog.Get(new ResourceManager("DollMI.Core.Text.NoSuchCatalog", typeof(CoreStrings).Assembly), "SentenceEnd"));
        Assert.Contains("SentenceEnd", missingCatalog.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plural_picks_the_one_sentence_only_for_a_count_of_one()
    {
        Assert.Equal("one", Catalog.Plural(1, "one", "other"));
        Assert.Equal("other", Catalog.Plural(0, "one", "other"));
        Assert.Equal("other", Catalog.Plural(2, "one", "other"));
    }
}

/// <summary>What selecting a language does to the process. Every test puts English back.</summary>
[Collection("UiCulture")]
public class CatalogLanguageTests
{
    private static ResourceManager AppRm => Strings.Rm;

    [Fact]
    public void A_read_in_a_named_language_ignores_the_language_the_process_runs_in()
    {
        try
        {
            string chineseRestart = Catalog.In(Catalog.SimplifiedChinese, AppRm, nameof(Strings.RestartLanguageConfirm));
            Catalog.Apply(Catalog.SimplifiedChinese);
            Assert.Equal(Strings.RestartLanguageConfirm, chineseRestart);
            Assert.NotEqual("Restart", chineseRestart);

            Assert.Equal("Restart", Catalog.In(Catalog.English, AppRm, nameof(Strings.RestartLanguageConfirm)));
            Assert.Equal("Restart", Catalog.In("en-US", AppRm, nameof(Strings.RestartLanguageConfirm)));

            Catalog.Apply(Catalog.Pseudo);
            Assert.Equal("Restart", Catalog.In(Catalog.English, AppRm, nameof(Strings.RestartLanguageConfirm)));
            Assert.Equal("[Restart]", Catalog.In(Catalog.Pseudo, AppRm, nameof(Strings.RestartLanguageConfirm)));
            Assert.Throws<InvalidOperationException>(() => Catalog.In(Catalog.English, AppRm, "NoSuchEntry"));
        }
        finally { Catalog.Apply(Catalog.English); }
    }

    [Fact]
    public void Pseudolocalization_brackets_every_entry_and_keeps_a_formatted_entrys_arguments()
    {
        try
        {
            Catalog.Apply(Catalog.Pseudo);

            Assert.True(Catalog.Pseudolocalize);
            Assert.Equal("[Settings]", Strings.SettingsTitle);
            Assert.Equal("[Added Jacket.]", Strings.ImportAddedNamed("Jacket"));
            Assert.Equal(CultureInfo.GetCultureInfo("en"), CultureInfo.CurrentUICulture);
        }
        finally { Catalog.Apply(Catalog.English); }

        Assert.False(Catalog.Pseudolocalize);
        Assert.Equal("Settings", Strings.SettingsTitle);
    }

    [Fact]
    public void Core_text_follows_the_selected_language()
    {
        try
        {
            Catalog.Apply(Catalog.SimplifiedChinese);

            Assert.Equal("。", CoreStrings.SentenceEnd);
            Assert.Equal("第3行的节名称为空。请把名称写在[和]之间。", CoreStrings.PasteEmptySection(3));
        }
        finally { Catalog.Apply(Catalog.English); }

        Assert.Equal("Line 3 has an empty section name. Put the name between [ and ].", CoreStrings.PasteEmptySection(3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("xx")]
    [InlineData("en")]
    public void No_tag_or_an_unknown_tag_selects_english(string? tag)
    {
        try
        {
            Catalog.Apply(Catalog.SimplifiedChinese);
            Catalog.Apply(tag);

            Assert.Equal(Catalog.English, Catalog.CurrentTag);
            Assert.Equal(CultureInfo.GetCultureInfo("en"), CultureInfo.CurrentUICulture);
            Assert.Equal(CultureInfo.GetCultureInfo("en"), CultureInfo.DefaultThreadCurrentUICulture);
            Assert.False(Catalog.Pseudolocalize);
        }
        finally { Catalog.Apply(Catalog.English); }
    }

    [Theory]
    [InlineData("zh-Hans")]
    [InlineData("zh-hans")]
    [InlineData("ZH-HANS")]
    [InlineData("zh-CN")]
    [InlineData("zh-SG")]
    public void A_tag_whose_culture_reaches_simplified_chinese_selects_it_whatever_its_case(string tag)
    {
        try
        {
            Catalog.Apply(tag);

            Assert.Equal(Catalog.SimplifiedChinese, Catalog.CurrentTag);
            Assert.Equal(CultureInfo.GetCultureInfo("zh-Hans"), CultureInfo.CurrentUICulture);
        }
        finally { Catalog.Apply(Catalog.English); }
    }

    [Theory]
    [InlineData("zh-TW", "en")]
    [InlineData("zh-Hant", "en")]
    [InlineData("QPS-PLOC", "qps-ploc")]
    [InlineData("EN", "en")]
    public void Resolve_reads_the_tag_case_insensitively_and_keeps_traditional_chinese_on_english(string tag, string expected)
    {
        Assert.Equal(expected, Catalog.Resolve(tag));
    }

    [Fact]
    public void Selecting_simplified_chinese_changes_only_the_ui_culture()
    {
        var formatting = CultureInfo.CurrentCulture;
        var defaultFormatting = CultureInfo.DefaultThreadCurrentCulture;
        try
        {
            Catalog.Apply(Catalog.SimplifiedChinese);

            Assert.Equal(Catalog.SimplifiedChinese, Catalog.CurrentTag);
            Assert.Equal(CultureInfo.GetCultureInfo("zh-Hans"), CultureInfo.CurrentUICulture);
            Assert.Equal(CultureInfo.GetCultureInfo("zh-Hans"), CultureInfo.DefaultThreadCurrentUICulture);
            Assert.Same(formatting, CultureInfo.CurrentCulture);
            Assert.Same(defaultFormatting, CultureInfo.DefaultThreadCurrentCulture);
        }
        finally { Catalog.Apply(Catalog.English); }

        Assert.Equal(Catalog.English, Catalog.CurrentTag);
        Assert.Equal(CultureInfo.GetCultureInfo("en"), CultureInfo.CurrentUICulture);
    }
}
