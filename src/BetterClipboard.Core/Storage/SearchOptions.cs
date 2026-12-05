namespace BetterClipboard.Core.Storage;

/// <summary>
/// How <see cref="ClipQuery.SearchText"/> matches: the toggles inside the panel's search box ("Aa", "W", ".*", "FUZZ").
/// Flags, so they combine like an IDE's find box (e.g. a case-sensitive regular expression).
/// </summary>
/// <remarks>
/// <see cref="None"/> is the classic search: words ANDed, case-insensitive substrings, answered by the trigram index
/// alone. Any other value runs every candidate entry's indexed text through <see cref="SearchMatcher"/> inside the
/// query. That is exact, but slower: <see cref="Regex"/> scans the whole slice (the index cannot narrow a pattern),
/// while the other two still let the index narrow the candidates first. Only the indexed text is searched, cut at
/// <see cref="Content.ContentClassifier.SearchMaxChars"/> like the classic search.
/// </remarks>
[Flags]
public enum SearchOptions
{
    /// <summary>The classic search (see the enum remarks).</summary>
    None = 0,

    /// <summary>
    /// "Aa": upper and lower case must match exactly (<c>Foo</c> no longer finds <c>foo</c>). For a regular
    /// expression it drops <see cref="System.Text.RegularExpressions.RegexOptions.IgnoreCase"/>.
    /// </summary>
    MatchCase = 1,

    /// <summary>
    /// "W": each word must stand alone (<c>log</c> finds "the log" and "log.txt", not "login" or "my_log").
    /// The boundary rule is VS Code's: see <see cref="SearchMatcher.IsWholeWord"/>.
    /// </summary>
    WholeWord = 2,

    /// <summary>
    /// ".*": the whole search text is one .NET regular expression instead of words — spaces are part of the pattern,
    /// <c>^</c>/<c>$</c> match at every line, and an invalid pattern is refused with
    /// <see cref="SearchPatternException"/> instead of matching nothing.
    /// </summary>
    Regex = 4,

    /// <summary>
    /// "FUZZ" (CLAUDE.md §2.78; issue #11): words found however they are spelled — case, accents and look-alike punctuation
    /// never matter, and typos, abbreviations, words that sound alike and words typed in another keyboard layout still match
    /// (<see cref="Search.FuzzyMatcher"/>) — and the list ordered by how well each entry matched
    /// (<see cref="Search.SearchRanking"/>): as typed first, then close spellings, then the rest, pinned and newest first
    /// within each part. Overrides <see cref="MatchCase"/> and <see cref="Regex"/>; <see cref="WholeWord"/> still applies.
    /// </summary>
    /// <remarks>
    /// The trigram index cannot narrow a search that forgives spelling, so every entry of the slice is matched (the store
    /// remembers the qualities while the same search is paged: <see cref="Search.FuzzyMemo"/>).
    /// </remarks>
    Fuzzy = 8,

    /// <summary>
    /// FUZZ's second state (its ↑): one score from match quality and recency together instead of the parts
    /// (<see cref="Search.SearchRanking.Blend"/>). Means nothing without <see cref="Fuzzy"/>.
    /// </summary>
    FuzzyBlend = 16,
}
