using BetterClipboard.Core.Search;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for FUZZ's matcher (CLAUDE.md §2.78; issue #11): folding, the levels a word reaches and their qualities, whole word,
/// several words, and the wrong-layout alternates — each example the owner was shown when choosing the feature among them.
/// </summary>
public sealed class FuzzyMatcherTests
{
    /// <summary>Case, accents, ligatures, full-width letters, look-alike punctuation and the two slashes fold away, both ways.</summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text it must find as a whole word.</param>
    [Theory]
    [InlineData("cafe", "Coffee at the Café")]
    [InlineData("café", "a cafe nearby")]
    [InlineData("CAFE", "café")]
    [InlineData("strasse", "Neue Straße 1")]
    [InlineData("uber", "Über alles")]
    [InlineData("naive", "a naïve plan")]
    [InlineData("file", "ﬁle")]
    [InlineData("abc", "ＡＢＣ")]
    [InlineData("don't", "I don’t know")]
    [InlineData("\"quoted\"", "say “quoted” now")]
    [InlineData("a-b", "a–b")]
    [InlineData("c:/x/y", @"C:\x\y")]
    [InlineData(@"src\app", "src/app")]
    [InlineData("σοφος", "ο σοφός")]
    [InlineData("ёлка", "Елка")]
    public void Fold_BothSides(string search, string text)
    {
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality(search, text));
    }

    /// <summary>
    /// A Hebrew word typed with its final letter finds the word where that letter stands mid-word ("שלום" in "שלומית"):
    /// final forms fold to their plain letters.
    /// </summary>
    [Fact]
    public void Fold_HebrewFinalLetters()
    {
        Assert.Equal(FuzzyMatcher.WordStartQuality, Quality("שלום", "שלומית כהן"));
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("שלום", "שלום עולם"));
    }

    /// <summary>An as-typed match is 1 as a whole word, 0.99 at a word's or hump's start, 0.98 inside a word.</summary>
    [Fact]
    public void AsTyped_Levels()
    {
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("log", "the log file"));
        Assert.Equal(FuzzyMatcher.WordStartQuality, Quality("log", "login form"));
        Assert.Equal(FuzzyMatcher.WordStartQuality, Quality("user", "getUserById"));
        Assert.Equal(FuzzyMatcher.InsideQuality, Quality("log", "catalog"));

        // The best occurrence counts, wherever it is.
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("log", "catalog and a log"));
    }

    /// <summary>
    /// Typos: one from 5 letters, two from 8, a swap of two neighbors counting as one; British and American spellings meet,
    /// also at the start of a longer word ("colour" in "colorful").
    /// </summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text.</param>
    /// <param name="expected">The quality.</param>
    [Theory]
    [InlineData("colour", "the color red", FuzzyMatcher.OneTypoQuality)]
    [InlineData("color", "the colour red", FuzzyMatcher.OneTypoQuality)]
    [InlineData("centre", "center of town", FuzzyMatcher.OneTypoQuality)]
    [InlineData("organise", "organize it", FuzzyMatcher.OneTypoQuality)]
    [InlineData("recieve", "receive mail", FuzzyMatcher.OneTypoQuality)]
    [InlineData("acomodate", "accommodate", FuzzyMatcher.TwoTyposQuality)]
    [InlineData("clipbaord", "clipboard manager", FuzzyMatcher.OneTypoQuality)]
    [InlineData("colour", "colorful", FuzzyMatcher.OneTypoQuality)]
    public void Typos_ForgivenByLength(string search, string text, double expected)
    {
        Assert.Equal(expected, Quality(search, text));
    }

    /// <summary>
    /// Short words get no typos, and a typo never moves the first letter: "hte" is not "the", "milk" is not "mile" (four letters,
    /// one short of a typo), "xolour" is not "colour", and three typos in a long word are too many.
    /// </summary>
    [Fact]
    public void Typos_NotForShortWordsOrTheFirstLetter()
    {
        Assert.Equal(0, Quality("hte", "the end"));
        Assert.Equal(0, Quality("milk", "mile marker"));
        Assert.Equal(0, Quality("xolour", "colour"));
        Assert.Equal(0, Quality("accxmmxdxte", "accommodate"));
        Assert.Equal(0, Quality("zzzzzzzz", "accommodate"));
    }

    /// <summary>
    /// Abbreviations: separators ignored on either side, camel humps, and letters in order — the examples of the owner's
    /// choice ("clpbrd", "gubi", "foobar"). Camel case folds to the same letters, so "foobar" is a whole word of "fooBar()".
    /// </summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text.</param>
    /// <param name="expected">The quality.</param>
    [Theory]
    [InlineData("foobar", "call foo_bar()", FuzzyMatcher.JoinedQuality)]
    [InlineData("foobar", "the foo-bar thing", FuzzyMatcher.JoinedQuality)]
    [InlineData("foobar", "foo bar", FuzzyMatcher.JoinedQuality)]
    [InlineData("foo_bar", "fooBar", FuzzyMatcher.JoinedQuality)]
    [InlineData("e-mail", "email me", FuzzyMatcher.JoinedQuality)]
    [InlineData("foobar", "fooBar()", FuzzyMatcher.WholeWordQuality)]
    [InlineData("gubi", "GetUserById(42)", FuzzyMatcher.HumpsQuality)]
    [InlineData("gubi", "get_user_by_id", FuzzyMatcher.HumpsQuality)]
    [InlineData("bcl", "BetterClipboard", FuzzyMatcher.HumpsQuality)]
    [InlineData("xpar", "XMLParser", FuzzyMatcher.HumpsQuality)]
    [InlineData("clpbrd", "my clipboard", FuzzyMatcher.InOrderQuality)]
    [InlineData("cnfg", "config.json", FuzzyMatcher.InOrderQuality)]
    public void Abbreviations(string search, string text, double expected)
    {
        Assert.Equal(expected, Quality(search, text));
    }

    /// <summary>
    /// Letters in order stay close together and inside one run of text: not across a space, not spread over a sentence, and
    /// two letters are never an abbreviation.
    /// </summary>
    [Fact]
    public void Abbreviations_StayClose()
    {
        Assert.Equal(0, Quality("clpbrd", "clip the board"));
        Assert.Equal(0, Quality("cfg", "cxxxxxxxxxxxxxxxxxxxxxxfg"));
        Assert.Equal(0, Quality("gubi", "get user by id"));
        Assert.Equal(0, Quality("gu", "get user"));
    }

    /// <summary>
    /// Whole words that sound alike in English, for words of four letters or more whose first letter differs or that a typo
    /// cannot reach. "smyth" finds "Smith" one level higher, as a single typo.
    /// </summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text.</param>
    [Theory]
    [InlineData("kathryn", "Catherine Zeta")]
    [InlineData("filip", "Philip")]
    [InlineData("fotograf", "a photograph")]
    public void SoundsAlike(string search, string text)
    {
        Assert.Equal(FuzzyMatcher.SoundsAlikeQuality, Quality(search, text));
        Assert.Equal(FuzzyMatcher.OneTypoQuality, Quality("smyth", "John Smith"));
    }

    /// <summary>
    /// Sounds compare whole words only ("kathryn" is not the start of "catherinewheel"), and a word whose key is shorter than
    /// three sounds ("nite" is <c>NT</c>) is never matched by sound.
    /// </summary>
    [Fact]
    public void SoundsAlike_WholeWordsAndLongKeysOnly()
    {
        Assert.Equal(0, Quality("kathryn", "catherinewheel"));
        Assert.Equal(0, Quality("nite", "good night"));
    }

    /// <summary>Every word must be found; the text's quality is its weakest word's.</summary>
    [Fact]
    public void SeveralWords_WeakestCounts()
    {
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("john colour", "John's colour"));
        Assert.Equal(FuzzyMatcher.OneTypoQuality, Quality("john colour", "John's color"));
        Assert.Equal(FuzzyMatcher.SoundsAlikeQuality, Quality("kathryn colour", "Catherine's color"));
        Assert.Equal(0, Quality("john paul", "John's colour"));
    }

    /// <summary>"W" keeps only matches that stand alone, at every level.</summary>
    [Fact]
    public void WholeWord_AtEveryLevel()
    {
        Assert.Equal(0, Quality("log", "login form", wholeWord: true));
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("log", "a log", wholeWord: true));
        Assert.Equal(0, Quality("colour", "colorful", wholeWord: true));
        Assert.Equal(FuzzyMatcher.OneTypoQuality, Quality("colour", "a color", wholeWord: true));
        Assert.Equal(0, Quality("log", "my_log", wholeWord: true));
    }

    /// <summary>
    /// A search typed in the wrong keyboard layout finds what its keys spell in another one ("akuo" is "שלום" on the Hebrew
    /// layout, "ghbdtn" is "привет" on the Russian one), below every level of the search as typed.
    /// </summary>
    [Fact]
    public void Alternates_WrongLayout()
    {
        var hebrew = FuzzyMatcher.Create("akuo", wholeWord: false, ["שלום"])!;
        Assert.Equal(FuzzyMatcher.AlternateBase + FuzzyMatcher.AlternateSpan, hebrew.Quality("שלום לכולם"));
        Assert.Equal(FuzzyMatcher.WholeWordQuality, hebrew.Quality("akuo is a word here"));
        Assert.Equal(0, hebrew.Quality("nothing"));

        var russian = FuzzyMatcher.Create("ghbdtn vbh", wholeWord: false, ["привет мир"])!;
        Assert.Equal(FuzzyMatcher.AlternateBase + FuzzyMatcher.AlternateSpan, russian.Quality("Привет, мир!"));

        // An alternate found at a word's start, not as a whole word, ranks a little lower, still above sounds alike.
        double start = hebrew.Quality("שלומי");
        Assert.True(start < FuzzyMatcher.AlternateBase + FuzzyMatcher.AlternateSpan);
        Assert.True(start > FuzzyMatcher.SoundsAlikeQuality);
    }

    /// <summary>An alternate that folds to the search itself is dropped, and at most eight are kept.</summary>
    [Fact]
    public void Alternates_DroppedWhenEqualAndCapped()
    {
        Assert.Equal(0, FuzzyMatcher.Create("abc", false, ["ABC", "abc"])!.AlternateCount);
        var many = Enumerable.Range(0, 20).Select(i => $"alt{i}").ToList();
        Assert.Equal(FuzzyMatcher.MaxAlternates, FuzzyMatcher.Create("abc", false, many)!.AlternateCount);
    }

    /// <summary>A blank search, or one of invisible characters only, is no search; empty texts never match.</summary>
    [Fact]
    public void Blank_IsNoSearch_EmptyNeverMatches()
    {
        Assert.Null(FuzzyMatcher.Create("   ", false, null));
        Assert.Null(FuzzyMatcher.Create("\u200B\u200D", false, null));
        var matcher = FuzzyMatcher.Create("abc", false, null)!;
        Assert.Equal(0, matcher.Quality(null));
        Assert.Equal(0, matcher.Quality(string.Empty));
        Assert.Equal(["abc"], matcher.Words);
    }

    /// <summary>Words of punctuation alone are matched as typed.</summary>
    [Fact]
    public void Punctuation_AsTyped()
    {
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("->", "a -> b"));
        Assert.Equal(0, Quality("=>", "a -> b"));
    }

    /// <summary>
    /// The search box's toggle reaches the matcher through <see cref="SearchMatcher"/>: case and the pattern toggle are
    /// ignored with FUZZ, and <see cref="SearchMatcher.Quality"/> is 1 or 0 without it.
    /// </summary>
    [Fact]
    public void SearchMatcher_Delegates()
    {
        var fuzzy = SearchMatcher.Create("CAFE", SearchOptions.Fuzzy | SearchOptions.MatchCase | SearchOptions.Regex)!;
        Assert.True(fuzzy.IsFuzzy);
        Assert.True(fuzzy.IsMatch("café", TestContext.Current.CancellationToken));
        Assert.Equal(FuzzyMatcher.WholeWordQuality, fuzzy.Quality("café", TestContext.Current.CancellationToken));

        var classic = SearchMatcher.Create("cafe", SearchOptions.WholeWord)!;
        Assert.False(classic.IsFuzzy);
        Assert.Equal(1, classic.Quality("a cafe", TestContext.Current.CancellationToken));
        Assert.Equal(0, classic.Quality("a café", TestContext.Current.CancellationToken));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => fuzzy.Quality("café", cancelled.Token));
    }

    /// <summary>Metaphone's keys for the rules' corner cases.</summary>
    /// <param name="word">A word.</param>
    /// <param name="key">Its key.</param>
    [Theory]
    [InlineData("smith", "SM0")]
    [InlineData("smyth", "SM0")]
    [InlineData("kathryn", "K0RN")]
    [InlineData("catherine", "K0RN")]
    [InlineData("knight", "NT")]
    [InlineData("wright", "RT")]
    [InlineData("phone", "FN")]
    [InlineData("science", "SNS")]
    [InlineData("school", "SKL")]
    [InlineData("church", "XRX")]
    [InlineData("judge", "JJ")]
    [InlineData("lamb", "LM")]
    [InlineData("xavier", "SFR")]
    [InlineData("box", "BKS")]
    [InlineData("white", "WT")]
    [InlineData("nation", "NXN")]
    [InlineData("bigger", "BKR")]
    [InlineData("aero", "ER")]
    [InlineData("sign", "SN")]
    public void Metaphone_Keys(string word, string key)
    {
        Assert.Equal(key, Metaphone.Encode(word));
        Assert.True(Metaphone.Matches(word, key));
        Assert.False(Metaphone.Matches(word, key + "X"));
        Assert.False(Metaphone.Matches(word, key[..^1]));
    }

    /// <summary>The matcher's quality of one text.</summary>
    /// <param name="search">The search.</param>
    /// <param name="text">The text.</param>
    /// <param name="wholeWord">The "W" toggle.</param>
    /// <returns>The quality.</returns>
    private static double Quality(string search, string text, bool wholeWord = false) =>
        FuzzyMatcher.Create(search, wholeWord, null)!.Quality(text);
}

/// <summary>
/// Tests for FUZZ's two orders (<see cref="SearchRanking"/>): the parts, the pins within them, and the one score's promise —
/// a close spelling from today before an exact hit from last month, never before an exact hit from today.
/// </summary>
public sealed class SearchRankingTests
{
    /// <summary>Best matches first: the part first, then the pin (only while pins go first), then the time.</summary>
    [Fact]
    public void Parts_ThenPins_ThenTime()
    {
        var now = TestData.Now;
        var ranking = new SearchRanking(blend: false, pinnedFirst: true, now);
        long exactOld = ranking.Key(1.0, false, now.AddDays(-300));
        long exactNew = ranking.Key(0.98, false, now);
        long closePinned = ranking.Key(0.85, true, now.AddDays(-400));
        long closeNew = ranking.Key(0.78, false, now);
        long sound = ranking.Key(0.5, true, now);

        Assert.True(exactNew > exactOld);
        Assert.True(exactOld > closePinned);
        Assert.True(closePinned > closeNew);
        Assert.True(closeNew > sound);

        var noPins = new SearchRanking(blend: false, pinnedFirst: false, now);
        Assert.True(noPins.Key(0.85, false, now) > noPins.Key(0.85, true, now.AddDays(-1)));
    }

    /// <summary>The parts' floors.</summary>
    [Fact]
    public void PartOf_Floors()
    {
        Assert.Equal(2, SearchRanking.PartOf(1.0));
        Assert.Equal(2, SearchRanking.PartOf(SearchRanking.AsTypedFloor));
        Assert.Equal(1, SearchRanking.PartOf(0.85));
        Assert.Equal(1, SearchRanking.PartOf(SearchRanking.CloseFloor));
        Assert.Equal(0, SearchRanking.PartOf(0.6));
        Assert.Equal(0, SearchRanking.PartOf(0.5));
    }

    /// <summary>
    /// One score: a close spelling made today comes before an exact hit from last month, never before an exact hit made within
    /// the last 24 hours (the weakest as-typed match, inside a word, included).
    /// </summary>
    [Fact]
    public void Blend_ThePromise()
    {
        var now = TestData.Now;
        var ranking = new SearchRanking(blend: true, pinnedFirst: false, now);
        long closeToday = ranking.Key(FuzzyMatcher.OneTypoQuality, false, now);
        Assert.True(closeToday > ranking.Key(FuzzyMatcher.WholeWordQuality, false, now.AddDays(-30)));
        for (int minutes = 0; minutes <= 24 * 60; minutes += 30)
        {
            Assert.True(ranking.Key(FuzzyMatcher.InsideQuality, false, now.AddMinutes(-minutes)) > closeToday, $"{minutes} min");
        }

        // A time ahead of the ranking (a clock that moved) counts as age 0, and pins still go first when asked.
        Assert.Equal(ranking.Key(0.85, false, now), ranking.Key(0.85, false, now.AddDays(3)));
        var pinned = new SearchRanking(blend: true, pinnedFirst: true, now);
        Assert.True(pinned.Key(0.5, true, now.AddYears(-5)) > pinned.Key(1.0, false, now));
    }

    /// <summary>Keys are never negative and grow with quality and recency, across the whole range of times.</summary>
    [Fact]
    public void Keys_NonNegativeAndMonotone()
    {
        foreach (bool blend in new[] { false, true })
        {
            var ranking = new SearchRanking(blend, pinnedFirst: true, TestData.Now);
            foreach (var time in new[] { DateTimeOffset.MinValue, TestData.Now.AddYears(-200), TestData.Now, DateTimeOffset.MaxValue })
            {
                foreach (double quality in new[] { 0.01, 0.5, 0.78, 0.85, 1.0 })
                {
                    Assert.True(ranking.Key(quality, true, time) >= 0);
                    Assert.True(ranking.Key(quality, false, time) >= 0);
                    Assert.True(ranking.Key(quality, true, time) > ranking.Key(quality, false, time));
                }
            }

            Assert.True(ranking.Key(1.0, false, TestData.Now) >= ranking.Key(0.85, false, TestData.Now));
            Assert.True(ranking.Key(0.85, false, TestData.Now) > ranking.Key(0.85, false, TestData.Now.AddDays(-2)));
        }
    }

    /// <summary>The ranking a query's toggles ask for: none without FUZZ, the one score with its ↑.</summary>
    [Fact]
    public void For_TheToggles()
    {
        Assert.Null(SearchRanking.For(SearchOptions.WholeWord, true, TestData.Now));
        Assert.False(SearchRanking.For(SearchOptions.Fuzzy, true, TestData.Now)!.Blend);
        Assert.True(SearchRanking.For(SearchOptions.Fuzzy | SearchOptions.FuzzyBlend, false, TestData.Now)!.Blend);
        Assert.Null(SearchRanking.For(SearchOptions.FuzzyBlend, true, TestData.Now));
    }
}
