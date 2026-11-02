using System;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;
using System.Threading;

namespace DollMI.Core.Text;

/// <summary>The runtime behind both string catalogs: which UI language is in force, and how a catalog entry
/// is read and formatted. The generated accessors (<see cref="CoreStrings"/> and the App's <c>Strings</c>)
/// read every entry through here.</summary>
public static class Catalog
{
    public const string English = "en";
    public const string SimplifiedChinese = "zh-Hans";

    /// <summary>A diagnostic language: every catalog string comes back bracketed, so text that is not read
    /// through a catalog stands out on screen.</summary>
    public const string Pseudo = "qps-ploc";

    /// <summary>The languages the app offers, in menu order: tag and the name shown for it, written in that
    /// language.</summary>
    public static IReadOnlyList<(string Tag, string DisplayName)> Languages { get; } =
        [(English, "English"), (SimplifiedChinese, "中文（简体）")];

    public static string CurrentTag { get; private set; } = English;

    public static bool Pseudolocalize { get; private set; }

    /// <summary>The language a launch starts in: the stored choice when there is one, otherwise Simplified
    /// Chinese when the Windows display language selects it (<paramref name="system"/>), otherwise
    /// English.</summary>
    public static string Initial(string? stored, CultureInfo system) =>
        !string.IsNullOrWhiteSpace(stored) ? Resolve(stored)
        : Resolve(system.Name) == SimplifiedChinese ? SimplifiedChinese
        : English;

    /// <summary>Selects the UI language for this process. The app calls it once at startup, before any window
    /// or background work exists. The UI culture flows with each piece of work's execution context, so a
    /// later call reaches only work started after it; that is why a language change made in Settings applies
    /// the next time the app starts.
    /// <para>The tag is read case-insensitively. A culture whose parent chain reaches <c>zh-Hans</c>
    /// (<c>zh-CN</c>, <c>zh-SG</c>) selects Simplified Chinese; null, empty or any other tag means English.
    /// Sets CultureInfo.DefaultThreadCurrentUICulture and CurrentThread.CurrentUICulture only; CurrentCulture
    /// is never touched, so numbers, dates and file names format as before.</para></summary>
    public static void Apply(string? tag)
    {
        string applied = Resolve(tag);
        var culture = CultureInfo.GetCultureInfo(applied == SimplifiedChinese ? SimplifiedChinese : English);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        Pseudolocalize = applied == Pseudo;
        CurrentTag = applied;
    }

    /// <summary>The language <see cref="Apply"/> selects for <paramref name="tag"/>: one of
    /// <see cref="English"/>, <see cref="SimplifiedChinese"/> or <see cref="Pseudo"/>.</summary>
    public static string Resolve(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return English;
        if (string.Equals(tag, Pseudo, StringComparison.OrdinalIgnoreCase)) return Pseudo;
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(tag); }
        catch (CultureNotFoundException) { return English; }
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
            if (string.Equals(c.Name, SimplifiedChinese, StringComparison.OrdinalIgnoreCase)) return SimplifiedChinese;
        return English;
    }

    /// <summary>One entry in the current UI language. An entry the current language does not translate comes
    /// back in English (the resource manager's own fallback to the neutral set). An entry the catalog does
    /// not have at all throws: a missing string is a defect, and an empty one on screen would hide it.</summary>
    public static string Get(ResourceManager rm, string key)
    {
        string value = Read(rm, key, culture: null);
        return Pseudolocalize ? "[" + value + "]" : value;
    }

    private static string Read(ResourceManager rm, string key, CultureInfo? culture)
    {
        string? value;
        try { value = rm.GetString(key, culture); }
        catch (MissingManifestResourceException e)
        {
            throw new InvalidOperationException(
                $"The string catalog '{rm.BaseName}' is not embedded, so '{key}' cannot be read.", e);
        }
        if (value is null)
            throw new InvalidOperationException($"The string catalog '{rm.BaseName}' has no entry '{key}'.");
        return value;
    }

    /// <summary>One entry in the language <see cref="Resolve"/> selects for <paramref name="tag"/>, whatever
    /// language the process runs in: for text that speaks the language the user just picked. Bracketed only
    /// when the tag is the pseudolocale. A missing entry throws, as in <see cref="Get"/>.</summary>
    public static string In(string? tag, ResourceManager rm, string key)
    {
        string applied = Resolve(tag);
        string value = Read(rm, key,
            CultureInfo.GetCultureInfo(applied == SimplifiedChinese ? SimplifiedChinese : English));
        return applied == Pseudo ? "[" + value + "]" : value;
    }

    /// <summary>An entry with its holes filled. Arguments format under CurrentCulture, which the language
    /// choice never changes.</summary>
    public static string Format(ResourceManager rm, string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(rm, key), args);

    /// <summary>Picks the sentence for <paramref name="count"/>. Callers pass sentences already formatted from
    /// a <c>_One</c>/<c>_Other</c> entry pair, so both are read and formatted and one is discarded: the cost
    /// of keeping every plural a plain pair of entries.</summary>
    public static string Plural(int count, string one, string other) => count == 1 ? one : other;
}
