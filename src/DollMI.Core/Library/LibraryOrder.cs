using System;
using System.Collections.Generic;
using System.Linq;

namespace DollMI.Core.Library;

/// <summary>The orders the library can be shown in.</summary>
public enum LibrarySort
{
    /// <summary>Active mods first, then by character and name — the default.</summary>
    ActiveFirst,
    /// <summary>By name.</summary>
    Name,
    /// <summary>Newest first, by when each mod was added.</summary>
    RecentlyAdded,
    /// <summary>By character, then name; mods naming no character last.</summary>
    Character,
}

/// <summary>The one home for how the library is ordered and filtered, so the default order the library reads
/// in and every order the window offers agree.</summary>
public static class LibraryOrder
{
    /// <summary><paramref name="items"/> in <paramref name="sort"/> order. <paramref name="entry"/> reads each
    /// item's card; <paramref name="added"/> answers when a mod was added, for
    /// <see cref="LibrarySort.RecentlyAdded"/>. Ties fall back to name, then key, so the order is stable.</summary>
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> items, Func<T, LibraryEntry> entry, LibrarySort sort,
        Func<string, DateTime>? added = null)
    {
        var e = items.Select(i => (Item: i, Card: entry(i)));
        var ordered = sort switch
        {
            LibrarySort.Name => e.OrderBy(x => 0),
            LibrarySort.RecentlyAdded => e.OrderByDescending(x => added?.Invoke(x.Card.Key) ?? DateTime.MinValue),
            LibrarySort.Character => e.OrderBy(x => x.Card.Character.Length == 0 ? 1 : 0)
                                      .ThenBy(x => x.Card.Character.ToLowerInvariant(), StringComparer.Ordinal),
            _ => e.OrderBy(x => x.Card.Enabled ? 0 : 1)
                  .ThenBy(x => x.Card.Character.ToLowerInvariant(), StringComparer.Ordinal),
        };
        return ordered
            .ThenBy(x => x.Card.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ThenBy(x => x.Card.Key, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Item)
            .ToList();
    }

    /// <summary>The characters the library's mods name, each once, in order — what the character filter
    /// offers.</summary>
    public static IReadOnlyList<string> Characters(IEnumerable<LibraryEntry> cards) =>
        cards.Select(c => c.Character)
             .Where(c => c.Length > 0)
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .OrderBy(c => c.ToLowerInvariant(), StringComparer.Ordinal)
             .ToList();
}
