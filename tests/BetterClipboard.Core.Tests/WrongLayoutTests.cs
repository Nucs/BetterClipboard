using BetterClipboard.Core.Search;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for FUZZ's "wrong keyboard layout" level (<see cref="WrongLayout"/>, CLAUDE.md §2.78) over made-up layouts with
/// the real key positions of US English, Hebrew (SI-1452) and Russian (ЙЦУКЕН): a search typed in one reads as the others
/// read the same keys, both ways, and the matcher ranks such a match below every other level.
/// </summary>
public sealed class WrongLayoutTests
{
    /// <summary>The letters of US English's three rows, left to right (the key positions the other layouts are given on).</summary>
    private const string EnglishKeys = "qwertyuiop[]asdfghjkl;'zxcvbnm,./";

    /// <summary>What Hebrew types on those keys.</summary>
    private const string HebrewKeys = "/'קראטוןםפ][שדגכעיחלךף,זסבהנמצתץ.";

    /// <summary>What Russian types on those keys.</summary>
    private const string RussianKeys = "йцукенгшщзхъфывапролджэячсмитьбю.";

    private static readonly FakeLayout English = new(EnglishKeys);
    private static readonly FakeLayout Hebrew = new(HebrewKeys);
    private static readonly FakeLayout Russian = new(RussianKeys);

    /// <summary>The owner's examples, both ways: "akuo" is "שלום", "ghbdtn" is "привет".</summary>
    [Fact]
    public void Alternates_BothWays()
    {
        Assert.Equal(["שלום"], WrongLayout.Alternates("akuo", [English, Hebrew]));
        Assert.Equal(["akuo"], WrongLayout.Alternates("שלום", [English, Hebrew]));
        Assert.Equal(["привет"], WrongLayout.Alternates("ghbdtn", [English, Russian]));
        Assert.Equal(["ghbdtn"], WrongLayout.Alternates("привет", [English, Russian]));
    }

    /// <summary>With three layouts, every layout that can type the search is a source, each other one a reading.</summary>
    [Fact]
    public void Alternates_EveryOtherLayout()
    {
        Assert.Equal(["עינגאמ", "привет"], WrongLayout.Alternates("ghbdtn", [English, Hebrew, Russian]));

        // Spaces and digits are typed with the same keys everywhere: the words around them still change.
        Assert.Equal(["שלום 2"], WrongLayout.Alternates("akuo 2", [English, Hebrew]));
    }

    /// <summary>Nothing to read: one layout, a blank search, a very long one, or a text no layout types.</summary>
    [Fact]
    public void Alternates_NothingToRead()
    {
        Assert.Empty(WrongLayout.Alternates("akuo", [English]));
        Assert.Empty(WrongLayout.Alternates("  ", [English, Hebrew]));
        Assert.Empty(WrongLayout.Alternates(null, [English, Hebrew]));
        Assert.Empty(WrongLayout.Alternates(new string('a', WrongLayout.MaxLength + 1), [English, Hebrew]));
        Assert.Empty(WrongLayout.Alternates("日本", [English, Hebrew]));
        Assert.Throws<ArgumentNullException>(() => WrongLayout.Alternates("a", null!));
    }

    /// <summary>A key the other layout types nothing with keeps its character; readings equal to the search are dropped.</summary>
    [Fact]
    public void Alternates_KeepsUntypedKeys_DropsTheSearch()
    {
        var sparse = new FakeLayout("qw"); // types only two keys: every other key types nothing
        Assert.Equal(["wq-x"], WrongLayout.Alternates("qw-x", [English, new FakeLayout("wq")]));
        Assert.Empty(WrongLayout.Alternates("ab", [English, sparse])); // nothing typed differs: the reading is the search
    }

    /// <summary>At most <see cref="WrongLayout.MaxAlternates"/> readings, without repeats.</summary>
    [Fact]
    public void Alternates_CappedWithoutRepeats()
    {
        var layouts = new List<WrongLayout.IKeyboardLayout> { English };
        for (int i = 0; i < 12; i++)
        {
            // Each layout types the first key (US English's q) as another letter; two of them alike (a repeat).
            layouts.Add(new FakeLayout(((char)('b' + (i % 11))).ToString()));
        }

        var readings = WrongLayout.Alternates("q", layouts);
        Assert.Equal(WrongLayout.MaxAlternates, readings.Count);
        Assert.Equal(readings.Count, readings.Distinct().Count());
    }

    /// <summary>
    /// Through the matcher: a reading's match ranks below every other level (here a whole word: 0.40 + 0.20 × its own quality,
    /// which loses only the text's length term), and the search as typed wins when it matches too.
    /// </summary>
    [Fact]
    public void Matcher_RanksAReadingLast()
    {
        var matcher = FuzzyMatcher.Create("akuo", wholeWord: false, WrongLayout.Alternates("akuo", [English, Hebrew]))!;
        Assert.Equal(
            FuzzyExpect.Alternate(FuzzyExpect.Text("שלום", "BC-TEST שלום עולם", FuzzyMatcher.WholeWordQuality)),
            matcher.Quality("BC-TEST שלום עולם"));
        Assert.Equal(FuzzyExpect.Text("akuo", "BC-TEST akuo שלום", FuzzyMatcher.WholeWordQuality), matcher.Quality("BC-TEST akuo שלום"));
        Assert.Equal(0, matcher.Quality("BC-TEST nothing"));
    }

    /// <summary>
    /// A made-up layout: the keys of <see cref="EnglishKeys"/> type the characters given, in the same order; a key past the
    /// end types nothing. Shift types upper case where the character has one.
    /// </summary>
    /// <param name="typed">What each key types, in <see cref="EnglishKeys"/>' order.</param>
    private sealed class FakeLayout(string typed) : WrongLayout.IKeyboardLayout
    {
        /// <inheritdoc/>
        public LayoutKey? KeyOf(char c)
        {
            if (c is ' ' or (>= '0' and <= '9') or '-')
            {
                return new LayoutKey(c, 0);
            }

            int lower = typed.IndexOf(char.ToLowerInvariant(c));
            return lower < 0 ? null : new LayoutKey(EnglishKeys[lower], char.IsUpper(c) ? 1 : 0);
        }

        /// <inheritdoc/>
        public string? TextOf(LayoutKey key)
        {
            if (key.VirtualKey is ' ' or (>= '0' and <= '9') or '-')
            {
                return ((char)key.VirtualKey).ToString();
            }

            int index = EnglishKeys.IndexOf((char)key.VirtualKey);
            if (index < 0 || index >= typed.Length)
            {
                return null;
            }

            char c = typed[index];
            return (key.Shift & 1) != 0 ? char.ToUpperInvariant(c).ToString() : c.ToString();
        }
    }
}
