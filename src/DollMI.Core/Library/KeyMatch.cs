using System;
using System.Collections.Generic;
using System.Linq;

namespace DollMI.Core.Library;

/// <summary>
/// Resolve a mod key/name forgivingly: match is case-insensitive (a key is a folder name, with no meaningful
/// case distinction), and a miss yields near-matches so a caller can say "did you mean …" instead of a bare
/// "not in the library". The single home for the rule every library op shares (toggle, remove).
/// </summary>
public static class KeyMatch
{
    /// <summary>True when a typed token names this candidate (its <paramref name="key"/> or optional
    /// <paramref name="name"/>), case-insensitively.</summary>
    public static bool Matches(string typed, string key, string? name = null) =>
        string.Equals(typed, key, StringComparison.OrdinalIgnoreCase) ||
        (name is not null && string.Equals(typed, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Up to <paramref name="max"/> near-matches to <paramref name="typed"/> among the candidate keys,
    /// nearest first: a case-insensitive substring match either direction ranks ahead of a small typo (edit
    /// distance within a third of the shorter length, but never under 2 — a short key needs the floor to
    /// tolerate a typo at all). Empty when nothing is close.</summary>
    public static IReadOnlyList<string> Suggest(string typed, IEnumerable<string> candidateKeys, int max = 3)
    {
        typed = typed.Trim();
        if (typed.Length == 0) return Array.Empty<string>();
        string q = typed.ToLowerInvariant();

        var scored = new List<(string Key, int Rank, int Dist)>();
        foreach (var key in candidateKeys.Distinct())
        {
            if (string.IsNullOrEmpty(key)) continue;
            string bare = key.Split('@')[0];
            string k = key.ToLowerInvariant();
            string b = bare.ToLowerInvariant();
            bool sub = k.Contains(q) || b.Contains(q) || q.Contains(b);
            int dist = Math.Min(Distance(q, k), Distance(q, b));
            int threshold = Math.Max(2, Math.Min(q.Length, b.Length) / 3);
            if (sub) scored.Add((key, 0, dist));
            else if (dist <= threshold) scored.Add((key, 1, dist));
        }
        return scored
            .OrderBy(s => s.Rank).ThenBy(s => s.Dist).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .Take(max).Select(s => s.Key).ToList();
    }

    /// <summary>A " Did you mean: …?" clause for a miss (leading space, so it appends onto a "not in the
    /// library: X" message), or empty when nothing is close.</summary>
    public static string DidYouMean(string typed, IEnumerable<string> candidateKeys)
    {
        var s = Suggest(typed, candidateKeys);
        return s.Count == 0 ? "" : CoreStrings.KeyMatchDidYouMean(string.Join(CoreStrings.NameSeparator, s));
    }

    /// <summary>Levenshtein edit distance (two-row; the mod-key space is tiny).</summary>
    private static int Distance(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
