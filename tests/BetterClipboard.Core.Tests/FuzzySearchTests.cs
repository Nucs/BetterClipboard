using BetterClipboard.Core.Search;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The qualities FUZZ is expected to give (CLAUDE.md §2.78; the matcher's remarks, "Closer in length is closer to exact"):
/// a level less the word's length term for the word it matched, then less the text's length term for the whole text. Built
/// from the matcher's own formula pieces, so a test states only what it is about — the level a word reached and the word it
/// landed in — and the arithmetic comes out bit for bit as the matcher's.
/// </summary>
internal static class FuzzyExpect
{
    /// <summary>A word's quality at a level, for the word it matched.</summary>
    /// <param name="level">The level reached (<see cref="FuzzyMatcher.WholeWordQuality"/>, …).</param>
    /// <param name="word">The search word as typed (folded here).</param>
    /// <param name="matched">
    /// The text's word or words the match lies in, as written (folded here): for a whole word the word itself, for "log" in
    /// "login" the whole "login", for a camel-hump abbreviation the whole identifier.
    /// </param>
    /// <returns>The word's quality.</returns>
    public static double Word(double level, string word, string matched) =>
        FuzzyMatcher.WordQuality(level, FuzzyMatcher.Closeness(FuzzyFold.Fold(word).Length, FuzzyFold.Fold(matched).Length));

    /// <summary>A text's quality from its words' (the weakest counts), for its length against the whole search's.</summary>
    /// <param name="search">The whole search as typed.</param>
    /// <param name="text">The text matched, as written.</param>
    /// <param name="words">Each word's quality (<see cref="Word"/>, or a level for a whole word, which loses nothing).</param>
    /// <returns>The text's quality.</returns>
    /// <exception cref="InvalidOperationException">No word quality was given.</exception>
    public static double Text(string search, string text, params double[] words)
    {
        // The search's length as the matcher measures it: its folded, de-duplicated words and one space between each two.
        var folded = FuzzyMatcher.Create(search, wholeWord: false, null)!.Words;
        int query = folded.Sum(w => w.Length) + folded.Count - 1;
        return FuzzyMatcher.TextQuality(words.Min(), FuzzyMatcher.Closeness(query, FuzzyFold.Fold(text).Trim().Length));
    }

    /// <summary>A one-word search's quality in a text, its word having reached a level in the word or words matched.</summary>
    /// <param name="level">The level reached.</param>
    /// <param name="search">The one-word search as typed.</param>
    /// <param name="text">The text matched, as written.</param>
    /// <param name="matched">The word or words the match lies in, as written (see <see cref="Word"/>).</param>
    /// <returns>The text's quality.</returns>
    public static double Of(double level, string search, string text, string matched) => Text(search, text, Word(level, search, matched));

    /// <summary>A text found by a wrong-layout reading of the search: the reading's own quality moved under every level.</summary>
    /// <param name="reading">The reading's quality in the text (<see cref="Text"/> of the reading).</param>
    /// <returns>The text's quality.</returns>
    public static double Alternate(double reading) => FuzzyMatcher.AlternateBase + (FuzzyMatcher.AlternateSpan * reading);
}

/// <summary>
/// Tests for FUZZ's matcher (CLAUDE.md §2.78; issue #11): folding, the levels a word reaches and their qualities, the length
/// terms (closer in length is closer to exact), whole word, several words, and the wrong-layout alternates — each example the
/// owner was shown when choosing the feature among them.
/// </summary>
public sealed class FuzzyMatcherTests
{
    /// <summary>Case, accents, ligatures, full-width letters, look-alike punctuation and the two slashes fold away, both ways.</summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text it must find as a whole word (which loses only the text's length term).</param>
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
        Assert.Equal(FuzzyExpect.Text(search, text, FuzzyMatcher.WholeWordQuality), Quality(search, text));
    }

    /// <summary>
    /// A Hebrew word typed with its final letter finds the word where that letter stands mid-word ("שלום" in "שלומית"):
    /// final forms fold to their plain letters.
    /// </summary>
    [Fact]
    public void Fold_HebrewFinalLetters()
    {
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.WordStartQuality, "שלום", "שלומית כהן", "שלומית"), Quality("שלום", "שלומית כהן"));
        Assert.Equal(FuzzyExpect.Text("שלום", "שלום עולם", FuzzyMatcher.WholeWordQuality), Quality("שלום", "שלום עולם"));
    }

    /// <summary>
    /// An as-typed match is 1 as a whole word, 0.99 at a word's or hump's start, 0.98 inside a word, each less the length
    /// of the word it lies in (a camel hump lies in its whole identifier) and of the text.
    /// </summary>
    [Fact]
    public void AsTyped_Levels()
    {
        Assert.Equal(FuzzyExpect.Text("log", "the log file", FuzzyMatcher.WholeWordQuality), Quality("log", "the log file"));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.WordStartQuality, "log", "login form", "login"), Quality("log", "login form"));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.WordStartQuality, "user", "getUserById", "getUserById"), Quality("user", "getUserById"));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.InsideQuality, "log", "catalog", "catalog"), Quality("log", "catalog"));

        // The best occurrence counts, wherever it is.
        Assert.Equal(FuzzyExpect.Text("log", "catalog and a log", FuzzyMatcher.WholeWordQuality), Quality("log", "catalog and a log"));
    }

    /// <summary>
    /// Typos: one from 5 letters, two from 8, a swap of two neighbors counting as one; British and American spellings meet,
    /// also at the start of a longer word ("colour" in "colorful", whose length counts).
    /// </summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text.</param>
    /// <param name="level">The level reached.</param>
    /// <param name="matched">The word the typo landed in.</param>
    [Theory]
    [InlineData("colour", "the color red", FuzzyMatcher.OneTypoQuality, "color")]
    [InlineData("color", "the colour red", FuzzyMatcher.OneTypoQuality, "colour")]
    [InlineData("centre", "center of town", FuzzyMatcher.OneTypoQuality, "center")]
    [InlineData("organise", "organize it", FuzzyMatcher.OneTypoQuality, "organize")]
    [InlineData("recieve", "receive mail", FuzzyMatcher.OneTypoQuality, "receive")]
    [InlineData("acomodate", "accommodate", FuzzyMatcher.TwoTyposQuality, "accommodate")]
    [InlineData("clipbaord", "clipboard manager", FuzzyMatcher.OneTypoQuality, "clipboard")]
    [InlineData("colour", "colorful", FuzzyMatcher.OneTypoQuality, "colorful")]
    public void Typos_ForgivenByLength(string search, string text, double level, string matched)
    {
        Assert.Equal(FuzzyExpect.Of(level, search, text, matched), Quality(search, text));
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
    /// <param name="level">The level reached.</param>
    /// <param name="matched">The word or words the match lies in (a joined match its whole span, separators included).</param>
    [Theory]
    [InlineData("foobar", "call foo_bar()", FuzzyMatcher.JoinedQuality, "foo_bar")]
    [InlineData("foobar", "the foo-bar thing", FuzzyMatcher.JoinedQuality, "foo-bar")]
    [InlineData("foobar", "foo bar", FuzzyMatcher.JoinedQuality, "foo bar")]
    [InlineData("foo_bar", "fooBar", FuzzyMatcher.JoinedQuality, "fooBar")]
    [InlineData("e-mail", "email me", FuzzyMatcher.JoinedQuality, "email")]
    [InlineData("foobar", "fooBar()", FuzzyMatcher.WholeWordQuality, "fooBar")]
    [InlineData("gubi", "GetUserById(42)", FuzzyMatcher.HumpsQuality, "GetUserById")]
    [InlineData("gubi", "get_user_by_id", FuzzyMatcher.HumpsQuality, "get_user_by_id")]
    [InlineData("bcl", "BetterClipboard", FuzzyMatcher.HumpsQuality, "BetterClipboard")]
    [InlineData("xpar", "XMLParser", FuzzyMatcher.HumpsQuality, "XMLParser")]
    [InlineData("clpbrd", "my clipboard", FuzzyMatcher.InOrderQuality, "clipboard")]
    [InlineData("cnfg", "config.json", FuzzyMatcher.InOrderQuality, "config")]
    public void Abbreviations(string search, string text, double level, string matched)
    {
        Assert.Equal(FuzzyExpect.Of(level, search, text, matched), Quality(search, text));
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
    /// <param name="matched">The whole word that sounds alike.</param>
    [Theory]
    [InlineData("kathryn", "Catherine Zeta", "Catherine")]
    [InlineData("filip", "Philip", "Philip")]
    [InlineData("fotograf", "a photograph", "photograph")]
    public void SoundsAlike(string search, string text, string matched)
    {
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.SoundsAlikeQuality, search, text, matched), Quality(search, text));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "smyth", "John Smith", "Smith"), Quality("smyth", "John Smith"));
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

    /// <summary>Every word must be found; the text's quality is its weakest word's, less the text's length term.</summary>
    [Fact]
    public void SeveralWords_WeakestCounts()
    {
        var colour = FuzzyExpect.Word(FuzzyMatcher.OneTypoQuality, "colour", "color");
        Assert.Equal(
            FuzzyExpect.Text("john colour", "John's colour", FuzzyMatcher.WholeWordQuality, FuzzyMatcher.WholeWordQuality),
            Quality("john colour", "John's colour"));
        Assert.Equal(
            FuzzyExpect.Text("john colour", "John's color", FuzzyMatcher.WholeWordQuality, colour),
            Quality("john colour", "John's color"));
        Assert.Equal(
            FuzzyExpect.Text("kathryn colour", "Catherine's color", FuzzyExpect.Word(FuzzyMatcher.SoundsAlikeQuality, "kathryn", "Catherine"), colour),
            Quality("kathryn colour", "Catherine's color"));
        Assert.Equal(0, Quality("john paul", "John's colour"));

        // A search of several words is as long as its words and the spaces between them: a card that is exactly it loses nothing.
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("unit test", "Unit Test"));
    }

    /// <summary>"W" keeps only matches that stand alone, at every level.</summary>
    [Fact]
    public void WholeWord_AtEveryLevel()
    {
        Assert.Equal(0, Quality("log", "login form", wholeWord: true));
        Assert.Equal(FuzzyExpect.Text("log", "a log", FuzzyMatcher.WholeWordQuality), Quality("log", "a log", wholeWord: true));
        Assert.Equal(0, Quality("colour", "colorful", wholeWord: true));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.OneTypoQuality, "colour", "a color", "color"), Quality("colour", "a color", wholeWord: true));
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
        Assert.Equal(
            FuzzyExpect.Alternate(FuzzyExpect.Text("שלום", "שלום לכולם", FuzzyMatcher.WholeWordQuality)),
            hebrew.Quality("שלום לכולם"));
        Assert.Equal(
            FuzzyExpect.Text("akuo", "akuo is a word here", FuzzyMatcher.WholeWordQuality),
            hebrew.Quality("akuo is a word here"));
        Assert.Equal(0, hebrew.Quality("nothing"));

        // A reading that is the whole text loses nothing to length: the most an alternate gets.
        Assert.Equal(FuzzyExpect.Alternate(FuzzyMatcher.WholeWordQuality), hebrew.Quality("שלום"));

        var russian = FuzzyMatcher.Create("ghbdtn vbh", wholeWord: false, ["привет мир"])!;
        Assert.Equal(
            FuzzyExpect.Alternate(FuzzyExpect.Text("привет мир", "Привет, мир!", FuzzyMatcher.WholeWordQuality, FuzzyMatcher.WholeWordQuality)),
            russian.Quality("Привет, мир!"));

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
        Assert.Equal(FuzzyExpect.Text("->", "a -> b", FuzzyMatcher.WholeWordQuality), Quality("->", "a -> b"));
        Assert.Equal(0, Quality("=>", "a -> b"));
    }

    /// <summary>
    /// The owner's example of 2026-12-05 ("FUZZ is supposed to also match closer by length"; the order they approved), for
    /// "test": the card that is the search, a short card with the word, the word one letter longer, a long text with the word,
    /// the longer words that start with it, the word at the end of another, a long text with it only inside a word — and every
    /// one still found as typed (length reorders within a part, never across).
    /// </summary>
    [Fact]
    public void Length_CloserIsBetter_TheOwnersExample()
    {
        string[] best =
        [
            "test",
            "test suite",
            "tests",
            "Run the unit test suite before every release, then tag the build and publish the notes.",
            "testing",
            "testament",
            "contest",
            "The testament of the last release notes was long, and every reader skipped most of it.",
        ];

        var qualities = best.Select(text => Quality("test", text)).ToArray();
        Assert.Equal(FuzzyMatcher.WholeWordQuality, qualities[0]);
        for (int i = 1; i < best.Length; i++)
        {
            Assert.True(qualities[i] < qualities[i - 1], $"\"{best[i]}\" ({qualities[i]}) must come after \"{best[i - 1]}\" ({qualities[i - 1]})");
            Assert.Equal(2, SearchRanking.PartOf(qualities[i]));
        }
    }

    /// <summary>
    /// The word's length term: of every occurrence, the one in the word closest in length counts, also across levels ("log"
    /// inside "blog" beats its start in "logarithmically"); a close spelling takes the anchor whose word is closest; and of a
    /// typo's ends with as few typos, the one closest in length ("colours" against "colour s": "colour", "colour " and
    /// "colour s" are each one typo away, and "colour " is exactly as long, so the word loses nothing).
    /// </summary>
    [Fact]
    public void Length_TheClosestWordCounts()
    {
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.InsideQuality, "log", "logarithmically blog", "blog"), Quality("log", "logarithmically blog"));
        Assert.Equal(FuzzyExpect.Of(FuzzyMatcher.InsideQuality, "log", "catalogue and catalog", "catalog"), Quality("log", "catalogue and catalog"));
        Assert.Equal(
            FuzzyExpect.Of(FuzzyMatcher.InOrderQuality, "clpbrd", "clipboardmanager clipboard", "clipboard"),
            Quality("clpbrd", "clipboardmanager clipboard"));
        Assert.Equal(FuzzyExpect.Text("colours", "colour s", FuzzyMatcher.OneTypoQuality), Quality("colours", "colour s"));
    }

    /// <summary>
    /// The text's length term: the same whole word ranks a shorter card above a longer one; a card that is the search (white
    /// space at either end aside) loses nothing.
    /// </summary>
    [Fact]
    public void Length_TheShorterCardCounts()
    {
        Assert.Equal(FuzzyMatcher.WholeWordQuality, Quality("test", "  test \n"));
        Assert.Equal(FuzzyExpect.Text("test", "a test", FuzzyMatcher.WholeWordQuality), Quality("test", "a test"));
        Assert.True(Quality("test", "a test") > Quality("test", "a test here"));
    }

    /// <summary>
    /// The length terms never move a match out of its part (the ranking's floors), never lift an alternate reading to a close
    /// spelling nor drop it to a sound, and never let two typos beat one in the same word; also at the extremes (two letters
    /// inside a word of 10,002 characters, letters in order in a run of 5,009).
    /// </summary>
    [Fact]
    public void Length_StaysWithinItsPart()
    {
        double rooms = FuzzyMatcher.WordLengthRoom + FuzzyMatcher.TextLengthRoom;
        double lowestClose = FuzzyMatcher.InOrderQuality - rooms;
        Assert.True(FuzzyMatcher.InsideQuality - rooms >= SearchRanking.AsTypedFloor);
        Assert.True(lowestClose >= SearchRanking.CloseFloor);
        Assert.True(FuzzyExpect.Alternate(lowestClose) > FuzzyMatcher.SoundsAlikeQuality);
        Assert.True(FuzzyExpect.Alternate(FuzzyMatcher.WholeWordQuality) < SearchRanking.CloseFloor);
        Assert.True(FuzzyMatcher.WordQuality(FuzzyMatcher.OneTypoQuality, closeness: 0) > FuzzyMatcher.TwoTyposQuality);

        string huge = new('x', 5000);
        Assert.InRange(Quality("ab", huge + "ab" + huge), SearchRanking.AsTypedFloor, FuzzyMatcher.InsideQuality);
        Assert.InRange(Quality("clpbrd", "clipboard" + huge), SearchRanking.CloseFloor, FuzzyMatcher.InOrderQuality);
    }

    /// <summary>How close two lengths are: the shorter over the longer, 1 when equal, 0 for a length that is not positive; a level at closeness 1 keeps its value exactly.</summary>
    [Fact]
    public void Length_Closeness()
    {
        Assert.Equal(1, FuzzyMatcher.Closeness(4, 4));
        Assert.Equal(0.5, FuzzyMatcher.Closeness(3, 6));
        Assert.Equal(0.5, FuzzyMatcher.Closeness(6, 3));
        Assert.Equal(0, FuzzyMatcher.Closeness(0, 5));
        Assert.Equal(0, FuzzyMatcher.Closeness(5, 0));
        Assert.Equal(FuzzyMatcher.WordStartQuality, FuzzyMatcher.WordQuality(FuzzyMatcher.WordStartQuality, 1));
        Assert.Equal(FuzzyMatcher.InOrderQuality, FuzzyMatcher.TextQuality(FuzzyMatcher.InOrderQuality, 1));
        Assert.Equal(FuzzyMatcher.InsideQuality - FuzzyMatcher.WordLengthRoom, FuzzyMatcher.WordQuality(FuzzyMatcher.InsideQuality, 0));
    }

    /// <summary>
    /// The cases of <see cref="StartsWords_WordAndHumpStarts"/>: a search, a text, whether "W" is on, and whether every word
    /// of the search starts a word or a camel hump of the text. Kept here, not in <c>InlineData</c> rows, so each case can
    /// say what it shows (CLAUDE.md §4).
    /// </summary>
    public static TheoryData<string, string, bool, bool> StartsWordsCases => new()
    {
        { "book", "Books", false, true },          // a word's start
        { "book", "Address book", false, true },   // a whole word
        { "ook", "Books", false, false },          // inside a word
        { "user", "GetUserById", false, true },    // a camel hump's start
        { "ser", "GetUserById", false, false },    // inside a hump
        { "cs", "file.cs", false, true },          // after punctuation
        { "cafe", "Café au lait", false, true },   // folded
        { "termnal", "Terminal", false, false },   // a typo is no start
        { "bo ad", "Address book", false, true },  // every word, in any order
        { "bo xy", "Address book", false, false }, // one word missing
        { "book", "Books", true, false },          // "W": only whole words
        { "book", "Address book", true, true },    // "W": a whole word
    };

    /// <summary>
    /// Whether every word starts a word or a camel hump of a text, as typed, whatever the lengths (the group icon picker's
    /// question, CLAUDE.md §2.81): with "W" only whole words; inside matches and typos never count.
    /// </summary>
    /// <param name="search">What is typed.</param>
    /// <param name="text">The text.</param>
    /// <param name="wholeWord">Whether "W" is on.</param>
    /// <param name="expected">Whether every word of the search starts a word of the text.</param>
    [Theory]
    [MemberData(nameof(StartsWordsCases))]
    public void StartsWords_WordAndHumpStarts(string search, string text, bool wholeWord, bool expected) =>
        Assert.Equal(expected, FuzzyMatcher.Create(search, wholeWord, null)!.StartsWords(text));

    /// <summary>
    /// Why the picker asks <see cref="FuzzyMatcher.StartsWords"/>: with the length terms a word's start in a long word scores
    /// below a match inside a short one, so no quality tells the two apart; the wrong-layout alternates are not asked, and an
    /// empty text starts nothing.
    /// </summary>
    [Fact]
    public void StartsWords_NotFromTheQuality()
    {
        var test = FuzzyMatcher.Create("test", wholeWord: false, null)!;
        Assert.True(test.Quality("testamentary") < test.Quality("contest"));
        Assert.True(test.StartsWords("testamentary"));
        Assert.False(test.StartsWords("contest"));

        var hebrew = FuzzyMatcher.Create("akuo", wholeWord: false, ["שלום"])!;
        Assert.True(hebrew.Quality("שלום") > 0);
        Assert.False(hebrew.StartsWords("שלום"));

        Assert.False(test.StartsWords(null));
        Assert.False(test.StartsWords(string.Empty));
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
/// Tests for FUZZ's two orders (<see cref="SearchRanking"/>): the parts, the pins within them, the steps of quality (closer in
/// length first) with the newest first within a step, and the one score's promise — a close spelling from today before an
/// exact hit from last month, never before an exact hit from today.
/// </summary>
public sealed class SearchRankingTests
{
    /// <summary>
    /// Best matches first: the part first, then the pin (only while pins go first), then the quality's step, then the time —
    /// within a step the newest first (the owner's "Both orders", 2026-12-05).
    /// </summary>
    [Fact]
    public void Parts_ThenPins_ThenSteps_ThenTime()
    {
        var now = TestData.Now;
        var ranking = new SearchRanking(blend: false, pinnedFirst: true, now);
        long[] order =
        [
            ranking.Key(0.91, true, now.AddDays(-400)), // part 2, pinned: before every unpinned match found as typed
            ranking.Key(1.0, false, now.AddDays(-300)), // step 50: the card that is the search, whatever its age
            ranking.Key(0.99, false, now), // step 49
            ranking.Key(0.98, false, now.AddDays(-1)), // step 49 too: after the newer one
            ranking.Key(0.95, false, now), // step 47
            ranking.Key(0.85, true, now.AddDays(-400)), // part 1, pinned
            ranking.Key(0.78, false, now),
            ranking.Key(0.5, true, now), // part 0
        ];

        for (int i = 1; i < order.Length; i++)
        {
            Assert.True(order[i - 1] > order[i], $"rank {i}");
        }

        var noPins = new SearchRanking(blend: false, pinnedFirst: false, now);
        Assert.True(noPins.Key(0.85, false, now) > noPins.Key(0.85, true, now.AddDays(-1)));
        Assert.True(noPins.Key(1.0, false, now.AddDays(-300)) > noPins.Key(0.91, true, now));
    }

    /// <summary>
    /// Each level's own quality falls in its own step, also where a double rounds under a step's boundary (0.58 × 50 is a hair
    /// under 29); steps are clamped, and a quality that is no number is step 0, never a negative key.
    /// </summary>
    [Fact]
    public void StepOf_TheLevels()
    {
        Assert.Equal(50, SearchRanking.StepOf(FuzzyMatcher.WholeWordQuality));
        Assert.Equal(49, SearchRanking.StepOf(FuzzyMatcher.WordStartQuality));
        Assert.Equal(49, SearchRanking.StepOf(FuzzyMatcher.InsideQuality));
        Assert.Equal(42, SearchRanking.StepOf(FuzzyMatcher.OneTypoQuality));
        Assert.Equal(40, SearchRanking.StepOf(FuzzyMatcher.TwoTyposQuality));
        Assert.Equal(39, SearchRanking.StepOf(FuzzyMatcher.InOrderQuality));
        Assert.Equal(25, SearchRanking.StepOf(FuzzyMatcher.SoundsAlikeQuality));
        Assert.Equal(29, SearchRanking.StepOf(0.58));
        for (int k = 0; k <= SearchRanking.StepsPerUnit; k++)
        {
            Assert.Equal(k, SearchRanking.StepOf(k / (double)SearchRanking.StepsPerUnit));
        }

        Assert.Equal(0, SearchRanking.StepOf(-1));
        Assert.Equal(SearchRanking.StepsPerUnit, SearchRanking.StepOf(2));
        Assert.Equal(0, SearchRanking.StepOf(double.NaN));
        Assert.True(new SearchRanking(blend: false, pinnedFirst: true, TestData.Now).Key(double.NaN, true, TestData.Now) >= 0);
    }

    /// <summary>
    /// Both of the owner's orders weigh the length, on cards of the length example
    /// (<see cref="FuzzyMatcherTests.Length_CloserIsBetter_TheOwnersExample"/>): best matches first puts the card that is the
    /// search first whatever its age, then each step newest first; one score from both, all cards of one age, follows the
    /// qualities themselves.
    /// </summary>
    [Fact]
    public void BothOrders_WeighTheLength()
    {
        var now = TestData.Now;
        var matcher = FuzzyMatcher.Create("test", wholeWord: false, null)!;
        (string Text, double Days)[] cards = [("test", 30), ("test suite", 3), ("tests", 1), ("testing", 0.5), ("testament", 2)];

        // The cards in a ranking's order: each at its own age, or every one a day old.
        string[] Order(SearchRanking ranking, bool sameAge) => cards
            .OrderByDescending(c => ranking.Key(matcher.Quality(c.Text), pinned: false, now.AddDays(sameAge ? -1 : -c.Days)))
            .Select(c => c.Text)
            .ToArray();

        Assert.Equal(["test", "tests", "test suite", "testing", "testament"], Order(new SearchRanking(blend: false, pinnedFirst: true, now), sameAge: false));
        Assert.Equal(["test", "test suite", "tests", "testing", "testament"], Order(new SearchRanking(blend: true, pinnedFirst: true, now), sameAge: true));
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
