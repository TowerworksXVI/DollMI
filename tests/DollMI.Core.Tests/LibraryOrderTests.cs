using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DollMI.Core.Library;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The library's orders and filter choices (LibraryOrder.cs), and the record of when each mod was added
/// (LibraryDates.cs) that the Recently added order reads. Synthetic cards and temp dirs only.
/// </summary>
public class LibraryOrderTests
{
    private static LibraryEntry Card(string name, string character = "", bool enabled = false) =>
        new() { Key = name, Name = name, Character = character, Enabled = enabled };

    private static string[] Names(IEnumerable<LibraryEntry> cards) => cards.Select(c => c.Name).ToArray();

    private static readonly LibraryEntry[] Library =
    {
        Card("delta", "Bravo"),
        Card("alpha", "", enabled: true),
        Card("charlie", "Alpha", enabled: true),
        Card("bravo", "Alpha"),
    };

    [Fact]
    public void Active_first_puts_active_mods_first_then_orders_by_character_and_name()
    {
        Assert.Equal(new[] { "alpha", "charlie", "bravo", "delta" },
            Names(LibraryOrder.Sort(Library, c => c, LibrarySort.ActiveFirst)));
    }

    [Fact]
    public void Name_ignores_state_and_character()
    {
        Assert.Equal(new[] { "alpha", "bravo", "charlie", "delta" },
            Names(LibraryOrder.Sort(Library, c => c, LibrarySort.Name)));
    }

    [Fact]
    public void Character_puts_mods_naming_no_character_last()
    {
        Assert.Equal(new[] { "bravo", "charlie", "delta", "alpha" },
            Names(LibraryOrder.Sort(Library, c => c, LibrarySort.Character)));
    }

    [Fact]
    public void Recently_added_is_newest_first_and_ties_fall_back_to_name()
    {
        var added = new Dictionary<string, DateTime>
        {
            ["alpha"] = new(2026, 1, 1), ["bravo"] = new(2026, 3, 1),
            ["charlie"] = new(2026, 2, 1), ["delta"] = new(2026, 2, 1),
        };

        Assert.Equal(new[] { "bravo", "charlie", "delta", "alpha" },
            Names(LibraryOrder.Sort(Library, c => c, LibrarySort.RecentlyAdded, k => added[k])));
    }

    [Fact]
    public void The_character_filter_offers_each_named_character_once_in_order()
    {
        var cards = Library.Append(Card("echo", "alpha"));
        Assert.Equal(new[] { "Alpha", "Bravo" }, LibraryOrder.Characters(cards));
    }

    // ---- the date-added record ------------------------------------------------

    private static LibraryEntry Folder(string mods, string key)
    {
        string dir = Path.Combine(mods, key);
        Directory.CreateDirectory(dir);
        return new LibraryEntry { Key = key, Name = key, ModDir = dir };
    }

    [Fact]
    public void A_mod_with_no_record_is_dated_by_its_folder_and_the_record_survives_a_reload()
    {
        using var t = new TempDir();
        var card = Folder(t.At("Mods"), "jacket");
        var created = new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Directory.SetCreationTimeUtc(card.ModDir, created);

        var dates = LibraryDates.Load(t.At("data"));
        Assert.True(dates.Reconcile(new[] { card }));
        Assert.Null(dates.Save(t.At("data")));

        var back = LibraryDates.Load(t.At("data"));
        Assert.Equal(created, back.AddedOf("JACKET"));            // keys match as the library's do, caselessly
        Assert.False(back.Reconcile(new[] { card }));             // already recorded: nothing changes
    }

    [Fact]
    public void A_recorded_date_outlives_its_folder_being_recreated()
    {
        // The point of the record: a copied or re-extracted folder gets a new creation time, the mod does not.
        using var t = new TempDir();
        var card = Folder(t.At("Mods"), "jacket");
        var dates = new LibraryDates();
        dates.MarkAdded("jacket", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Directory.SetCreationTimeUtc(card.ModDir, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        dates.Reconcile(new[] { card });

        Assert.Equal(new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), dates.AddedOf("jacket"));
    }

    [Fact]
    public void A_mod_no_longer_in_the_library_loses_its_record_so_adding_it_again_dates_it_afresh()
    {
        using var t = new TempDir();
        var dates = new LibraryDates();
        dates.MarkAdded("gone", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.True(dates.Reconcile(Array.Empty<LibraryEntry>()));
        Assert.Equal(DateTime.MinValue, dates.AddedOf("gone"));
    }

    [Fact]
    public void A_mod_whose_folder_cannot_be_read_stays_undated_until_it_can()
    {
        using var t = new TempDir();
        var card = new LibraryEntry { Key = "gone", Name = "gone", ModDir = t.At("Mods/gone") };   // never created
        var dates = new LibraryDates();

        Assert.False(dates.Reconcile(new[] { card }));
        Assert.Equal(DateTime.MinValue, dates.AddedOf("gone"));

        Directory.CreateDirectory(card.ModDir);
        Assert.True(dates.Reconcile(new[] { card }));
        Assert.NotEqual(DateTime.MinValue, dates.AddedOf("gone"));
    }

    [Fact]
    public void An_unreadable_record_reads_as_empty()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.At("data"));
        File.WriteAllText(Path.Combine(t.At("data"), LibraryDates.FileName), "{ not json");

        Assert.Equal(DateTime.MinValue, LibraryDates.Load(t.At("data")).AddedOf("anything"));
    }

    // ---- the remembered sort --------------------------------------------------

    [Fact]
    public void The_sort_is_remembered_and_a_file_without_one_reads_as_active_first()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.At("data"));
        File.WriteAllText(Path.Combine(t.At("data"), "app_config.json"), """{ "game_dir": null }""");
        Assert.Equal(LibrarySort.ActiveFirst, GameSettings.Load(t.At("data")).Sort);

        new GameSettings { Sort = LibrarySort.RecentlyAdded }.Save(t.At("data"));

        Assert.Equal(LibrarySort.RecentlyAdded, GameSettings.Load(t.At("data")).Sort);
    }
}
