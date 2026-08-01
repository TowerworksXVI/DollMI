using DollMI.Core.Library;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>The forgiving mod-key resolver the library's toggle and remove share: case-insensitive match on
/// key or bare name, and near-match suggestions on a miss.</summary>
public class KeyMatchTests
{
    [Theory]
    [InlineData("Vesna@1.0", "Vesna@1.0", true)]   // exact
    [InlineData("vesna@1.0", "Vesna@1.0", true)]   // case-insensitive key
    [InlineData("VESNA", "Vesna@1.0", true)]       // bare name, case-insensitive
    [InlineData("Vesna", "Vesna@1.0", true)]       // bare name
    [InlineData("Vesn", "Vesna@1.0", false)]       // typo is NOT a match (only a suggestion)
    [InlineData("Vesna@2.0", "Vesna@1.0", false)]  // wrong version
    public void Matches_is_case_insensitive_on_key_or_bare_name(string typed, string key, bool expected)
    {
        string bare = key.Split('@')[0];
        Assert.Equal(expected, KeyMatch.Matches(typed, key, bare));
    }

    [Fact]
    public void Suggest_returns_a_close_key_for_a_typo()
    {
        var keys = new[] { "Vesna@1.0", "Marlow@1.0", "Lenna@2.0" };
        var got = KeyMatch.Suggest("vesnu", keys);   // one-letter typo on the bare name
        Assert.Contains("Vesna@1.0", got);
    }

    [Fact]
    public void Suggest_ranks_a_substring_match_first()
    {
        var keys = new[] { "Marlow recolor@1.0", "Vesna@1.0" };
        var got = KeyMatch.Suggest("recolor", keys);
        Assert.Equal("Marlow recolor@1.0", got[0]);
    }

    [Fact]
    public void Suggest_returns_nothing_for_an_unrelated_query()
    {
        var keys = new[] { "Vesna@1.0", "Marlow@1.0" };
        Assert.Empty(KeyMatch.Suggest("zzzzzzzz", keys));
    }

    [Fact]
    public void Suggest_is_empty_for_a_blank_query()
    {
        Assert.Empty(KeyMatch.Suggest("   ", new[] { "Vesna@1.0" }));
    }

    [Fact]
    public void DidYouMean_names_the_near_match_or_is_empty()
    {
        var keys = new[] { "Vesna@1.0" };
        Assert.Contains("Vesna@1.0", KeyMatch.DidYouMean("vesna1", keys));
        Assert.Equal("", KeyMatch.DidYouMean("zzzzzzzz", keys));
    }
}
