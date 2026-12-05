using System.Globalization;

namespace BetterClipboard.Core.Search;

/// <summary>
/// The search box's FUZZ toggle (CLAUDE.md §2.78; issue #11): how well one text matches a search, from 1 (the text is the
/// search: every word found as typed, as a whole word, and nothing else) down to 0 (no match). Every word of the search must
/// be found, each at the best level it reaches; the text's quality is its weakest word's, less how far the text's length is
/// from the search's, and the panel lists the best matches first (<see cref="SearchRanking"/>).
/// </summary>
/// <remarks>
/// <para><b>Folding</b> (<see cref="FuzzyFold"/>): case, accents, look-alike punctuation and <c>\</c> vs <c>/</c> never
/// matter, on either side: "cafe" finds "Café", "dont" finds nothing new but "don't" finds "don’t", "c:/x" finds "C:\x".</para>
/// <para><b>The levels</b> of one word, best first (a word takes the first level it reaches):</para>
/// <list type="number">
/// <item><b>As typed</b> (folded): a substring. <see cref="WholeWordQuality"/> when it stands alone (the classic "W" rule's
/// edges), <see cref="WordStartQuality"/> when it starts a word or a camel hump, <see cref="InsideQuality"/> anywhere else.</item>
/// <item><b>Close spellings</b>, each starting where a word or a camel hump starts, with the same first letter:
/// <list type="bullet">
/// <item>the same letters with the separators between words ignored on either side ("foobar" ↔ "foo_bar", "foo-bar",
/// "foo bar"): <see cref="JoinedQuality"/>;</item>
/// <item>typos, counted as Damerau's optimal string alignment (a swap of two neighbors is one): one from
/// <see cref="OneTypoLength"/> letters, two from <see cref="TwoTyposLength"/> ("colour" ↔ "color", "centre" ↔ "center",
/// "organise" ↔ "organize"): <see cref="OneTypoQuality"/>, <see cref="TwoTyposQuality"/>;</item>
/// <item>an abbreviation by camel humps, each letter starting a hump or continuing the one before, within one run of text
/// without spaces ("gubi" ↔ "GetUserById", "get_user_by_id"; never across words of a sentence): <see cref="HumpsQuality"/>;</item>
/// <item>the letters in order, close together and within one run of text without spaces ("clpbrd" ↔ "clipboard"):
/// <see cref="InOrderQuality"/>.</item>
/// </list></item>
/// <item><b>Sounds alike</b>: the word's English Metaphone key (<see cref="Metaphone"/>) equals a whole word's ("smyth" ↔
/// "Smith", "kathryn" ↔ "Catherine"): <see cref="SoundsAlikeQuality"/>. Only for words of <see cref="MinSoundLength"/>
/// letters or more whose key has <see cref="MinSoundKeyLength"/> sounds or more: a shorter key would match half a text.</item>
/// </list>
/// <para>
/// <b>Closer in length is closer to exact</b> (the owner's request of 2026-12-05: "FUZZ is supposed to also match closer
/// by length so that we evaluate strings closer by length to matching exactly match better"; asked, they chose "the word and
/// the card"). Two lengths are compared, each as the shorter over the longer (<see cref="Closeness"/>, 1 when equal):
/// </para>
/// <list type="bullet">
/// <item><b>The word.</b> The search word's length against the text it matched, widened to the whole word or words it lies
/// in (by the whole-word rule's word characters, <see cref="IsEdgeWordChar"/>): "test" in "tests" is 4 of 5, in "testament" 4
/// of 9, in "contest" 4 of 7. A whole word is exactly as long, so a whole word never loses anything. A level's quality
/// drops by up to <see cref="WordLengthRoom"/> × (1 − closeness) (<see cref="WordQuality"/>), and each word takes the
/// occurrence and the level whose quality is then best.</item>
/// <item><b>The text.</b> The whole search's length (its folded words and the single spaces between them) against the text's
/// (folded, without white space at either end): the card "test" is exactly the search, "test suite" 4 of 10, a long prompt
/// nearly nothing. The weakest word's quality drops by up to <see cref="TextLengthRoom"/> × (1 − closeness)
/// (<see cref="TextQuality"/>).</item>
/// </list>
/// <para>
/// Both rooms together keep every level above its part's floor (<see cref="SearchRanking.AsTypedFloor"/>,
/// <see cref="SearchRanking.CloseFloor"/>), the search's own matches above every wrong-layout alternate's, and alternates above
/// sounds alike: length reorders matches within a part, never across. For "test", best first: the card "test" (1), "test
/// suite", "tests", a long text with the word "test", "testing", "testament", "contest", a long text with only "testament".
/// </para>
/// <para>
/// <b>Wrong keyboard layout.</b> The caller may pass the search as it reads typed through the PC's other keyboard layouts
/// ("akuo" on an English layout is "שלום" on the Hebrew one). Each such alternate is matched as typed and by close spellings
/// (not by sound), and its quality is moved under every level above: <see cref="AlternateBase"/> plus
/// <see cref="AlternateSpan"/> × its own. The search as typed always ranks first when it matches too.
/// </para>
/// <para>
/// <b>Whole word</b> ("W"): every level's match must start and end at a word's edge, by the classic rule's edges (VS Code's:
/// see <see cref="Storage.SearchMatcher.IsWholeWord"/>, with <c>_</c> a word character).
/// </para>
/// <para>
/// <b>Cost.</b> A text is folded once per call; as-typed matching is one vectorized substring search per word; the close
/// spellings only run from word and hump starts that begin with the word's first letter, after a test of the text's letters
/// (<see cref="FuzzyText.Mask"/>) ruled out what cannot match; the sounds compare whole words only, with a key built letter by
/// letter that stops at the first difference.
/// </para>
/// <para>Immutable and thread-safe: one instance may serve concurrent queries.</para>
/// </remarks>
internal sealed class FuzzyMatcher
{
    /// <summary>An as-typed match that stands alone as a whole word.</summary>
    public const double WholeWordQuality = 1.0;

    /// <summary>An as-typed match at the start of a word or a camel hump.</summary>
    public const double WordStartQuality = 0.99;

    /// <summary>An as-typed match inside a word.</summary>
    public const double InsideQuality = 0.98;

    /// <summary>The same letters with the separators between words ignored ("foobar" ↔ "foo_bar").</summary>
    public const double JoinedQuality = 0.85;

    /// <summary>One typo (a wrong, missing, extra or swapped letter).</summary>
    public const double OneTypoQuality = 0.85;

    /// <summary>Two typos (words of <see cref="TwoTyposLength"/> letters or more).</summary>
    public const double TwoTyposQuality = 0.80;

    /// <summary>An abbreviation by camel humps ("gubi" ↔ "GetUserById").</summary>
    public const double HumpsQuality = 0.80;

    /// <summary>The letters in order, close together ("clpbrd" ↔ "clipboard").</summary>
    public const double InOrderQuality = 0.78;

    /// <summary>A whole word that sounds alike in English ("smyth" ↔ "Smith").</summary>
    public const double SoundsAlikeQuality = 0.50;

    /// <summary>The floor of a wrong-layout alternate's quality (see the class remarks).</summary>
    public const double AlternateBase = 0.40;

    /// <summary>The span of a wrong-layout alternate's quality above <see cref="AlternateBase"/>.</summary>
    public const double AlternateSpan = 0.20;

    /// <summary>
    /// The most a word's quality drops for the length of the word it matched (see the class remarks): a word matched inside
    /// a word ten times its length loses nearly all of it, one a letter longer a fifth or less.
    /// </summary>
    public const double WordLengthRoom = 0.04;

    /// <summary>
    /// The most a text's quality drops for its own length (see the class remarks): a long text loses nearly all of it, a
    /// card that is the search nothing. With <see cref="WordLengthRoom"/> it stays below the gap between the lowest level of a
    /// part and the part's floor (0.98 − 0.075 = 0.905 ≥ 0.9, 0.78 − 0.075 = 0.705 ≥ 0.7).
    /// </summary>
    public const double TextLengthRoom = 0.035;

    /// <summary>Letters a word needs before one typo is forgiven.</summary>
    public const int OneTypoLength = 5;

    /// <summary>Letters a word needs before two typos are forgiven.</summary>
    public const int TwoTyposLength = 8;

    /// <summary>Longer words are only matched as typed (the close spellings' work grows with the word).</summary>
    public const int MaxCloseWordLength = 64;

    /// <summary>Letters an abbreviation needs (two letters in order would match nearly anything).</summary>
    public const int MinAbbreviationLength = 3;

    /// <summary>Letters a word needs before it is matched by sound.</summary>
    public const int MinSoundLength = 4;

    /// <summary>Sounds a word's key needs before it is matched by sound.</summary>
    public const int MinSoundKeyLength = 3;

    /// <summary>Most alternates matched (the PC's layouts give one per pair of layouts at most).</summary>
    public const int MaxAlternates = 8;

    /// <summary>The longest run of separators a joined match skips between two letters ("foo - bar" has three).</summary>
    private const int MaxSeparatorRun = 3;

    /// <summary>
    /// Steps an abbreviation by humps may take from one start before it gives up: the search backtracks between continuing a
    /// hump and jumping to the next, which a pathological text could make explode.
    /// </summary>
    private const int HumpBudget = 512;

    /// <summary>The words of the search as typed.</summary>
    private readonly Word[] words;

    /// <summary>The search as read through the PC's other keyboard layouts, word by word.</summary>
    private readonly Word[][] alternates;

    /// <summary>Whether every match must stand as a whole word ("W").</summary>
    private readonly bool wholeWord;

    /// <summary>Creates a matcher; see <see cref="Create"/>.</summary>
    /// <param name="words">The search's words.</param>
    /// <param name="alternates">The alternates' words.</param>
    /// <param name="wholeWord">Whether matches must be whole words.</param>
    private FuzzyMatcher(Word[] words, Word[][] alternates, bool wholeWord)
    {
        this.words = words;
        this.alternates = alternates;
        this.wholeWord = wholeWord;
    }

    /// <summary>The search's words as they are matched (folded), for tests and the log's description.</summary>
    public IReadOnlyList<string> Words => [.. words.Select(w => w.Text)];

    /// <summary>How many wrong-layout alternates are matched.</summary>
    public int AlternateCount => alternates.Length;

    /// <summary>
    /// Compiles a search.
    /// </summary>
    /// <param name="search">The search text; split at white space, each word folded, repeats dropped, at most <see cref="Storage.SearchQueryBuilder.MaxTerms"/> words.</param>
    /// <param name="wholeWord">Whether every match must stand as a whole word ("W").</param>
    /// <param name="alternates">
    /// The search as read through the PC's other keyboard layouts (see the class remarks), or <see langword="null"/>. Ones
    /// that fold to the search itself are dropped, and at most <see cref="MaxAlternates"/> are kept.
    /// </param>
    /// <returns>The matcher, or <see langword="null"/> when the search holds no word (blank, or only invisible characters).</returns>
    public static FuzzyMatcher? Create(string? search, bool wholeWord, IReadOnlyList<string>? alternates)
    {
        var main = Compile(search, sounds: true);
        if (main.Length == 0)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { Signature(main) };
        var compiled = new List<Word[]>();
        foreach (var alternate in alternates ?? [])
        {
            var words = Compile(alternate, sounds: false);
            if (words.Length > 0 && seen.Add(Signature(words)))
            {
                compiled.Add(words);
                if (compiled.Count == MaxAlternates)
                {
                    break;
                }
            }
        }

        return new FuzzyMatcher(main, [.. compiled], wholeWord);
    }

    /// <summary>
    /// How well a text matches (see the class remarks).
    /// </summary>
    /// <param name="text">The text (an entry's indexed text, a title, a prompt, a command); <see langword="null"/> or empty never matches.</param>
    /// <returns>
    /// 0 when some word is not found at any level; otherwise the weakest word's quality less the text's length term (see the
    /// class remarks), in (0, 1].
    /// </returns>
    public double Quality(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        using var folded = FuzzyText.Fold(text);
        if (folded.Length == 0)
        {
            return 0;
        }

        // The text's length for the length term, once for the search and every alternate: white space at either end is no
        // part of what a card shows.
        int textLength = TrimmedLength(folded);
        double best = QueryQuality(words, folded, textLength, sounds: true);

        // An alternate can never reach what the search as typed found, unless the search found nothing better than an
        // alternate's best: only then are they worth a look.
        if (best >= AlternateBase + AlternateSpan)
        {
            return best;
        }

        foreach (var alternate in alternates)
        {
            double quality = QueryQuality(alternate, folded, textLength, sounds: false);
            if (quality > 0)
            {
                best = Math.Max(best, AlternateBase + (AlternateSpan * quality));
            }
        }

        return best;
    }

    /// <summary>
    /// Whether every word of the search is found in a text as typed (folded), at the start of a word or of a camel hump: the
    /// as-typed levels down to <see cref="WordStartQuality"/>, whatever the lengths. The group icon picker asks it (CLAUDE.md
    /// §2.81): its short searches count only such matches, and a name that starts with the search ranks there as a whole
    /// word. A quality alone no longer tells: since the length terms (see the class remarks) a word's start in a long word
    /// scores below a match inside a short one.
    /// </summary>
    /// <param name="text">The text; <see langword="null"/> or empty never matches.</param>
    /// <returns>
    /// <see langword="true"/> when every word of the search starts a word or a camel hump of the text (with "W", only a whole
    /// word counts); the wrong-layout alternates are not asked.
    /// </returns>
    internal bool StartsWords(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        using var folded = FuzzyText.Fold(text);
        foreach (var word in words)
        {
            if (!StartsAWord(word, folded))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How close two lengths are (see the class remarks): the shorter over the longer, 1 when they are equal, near 0 when one
    /// is many times the other.
    /// </summary>
    /// <param name="search">The search's length (a word's, or the whole search's).</param>
    /// <param name="found">The length it is compared with (the text a word matched, widened to its words; or the text's).</param>
    /// <returns>The closeness, in (0, 1]; 0 when either length is not positive.</returns>
    internal static double Closeness(int search, int found) =>
        search <= 0 || found <= 0 ? 0 : (double)Math.Min(search, found) / Math.Max(search, found);

    /// <summary>
    /// A word's quality at a level for the length of the word it matched (see the class remarks).
    /// </summary>
    /// <param name="level">The level's quality (<see cref="WholeWordQuality"/>, …, <see cref="SoundsAlikeQuality"/>).</param>
    /// <param name="closeness">How close the matched word's length is to the search word's (<see cref="Closeness"/>).</param>
    /// <returns>The level less up to <see cref="WordLengthRoom"/>.</returns>
    internal static double WordQuality(double level, double closeness) => level - (WordLengthRoom * (1 - closeness));

    /// <summary>
    /// A text's quality from its weakest word's, for the text's length (see the class remarks).
    /// </summary>
    /// <param name="weakest">The weakest word's quality (<see cref="WordQuality"/>).</param>
    /// <param name="closeness">How close the text's length is to the whole search's (<see cref="Closeness"/>).</param>
    /// <returns>The weakest word's quality less up to <see cref="TextLengthRoom"/>.</returns>
    internal static double TextQuality(double weakest, double closeness) => weakest - (TextLengthRoom * (1 - closeness));

    /// <summary>
    /// Whether a folded character counts as a word character at a whole word's edges: a letter, a digit, a mark or connector
    /// punctuation (<c>_</c>) — the classic "W" rule's set, so "log" is no whole word in "my_log" with either search.
    /// </summary>
    /// <param name="c">A folded character.</param>
    /// <returns><see langword="true"/> for a word character.</returns>
    internal static bool IsEdgeWordChar(char c)
    {
        if (c < 0x80)
        {
            return c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_';
        }

        return char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is UnicodeCategory.ConnectorPunctuation
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>Splits and folds a search into its words.</summary>
    /// <param name="search">The search text.</param>
    /// <param name="sounds">Whether the words get their sound keys (the search as typed; not an alternate).</param>
    /// <returns>The words, in order, without repeats.</returns>
    private static Word[] Compile(string? search, bool sounds)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return [];
        }

        var result = new List<Word>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var folded = FuzzyFold.Fold(raw);

            // Folding may leave white space behind (a line separator inside a word folds to a space): split once more.
            foreach (var part in folded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (seen.Add(part))
                {
                    result.Add(new Word(part, sounds));
                    if (result.Count == Storage.SearchQueryBuilder.MaxTerms)
                    {
                        return [.. result];
                    }
                }
            }
        }

        return [.. result];
    }

    /// <summary>The words of a compiled search as one string, to tell an alternate that equals the search.</summary>
    /// <param name="words">The words.</param>
    /// <returns>The words joined by spaces.</returns>
    private static string Signature(Word[] words) => string.Join(' ', words.Select(w => w.Text));

    /// <summary>
    /// A search's quality in a text: its weakest word's, less the text's length term (see the class remarks), or 0 when a
    /// word is not found.
    /// </summary>
    /// <param name="query">The search's words.</param>
    /// <param name="text">The folded text.</param>
    /// <param name="textLength">The folded text's length without white space at either end (<see cref="TrimmedLength"/>).</param>
    /// <param name="sounds">Whether words may match by sound (the search as typed).</param>
    /// <returns>The quality, or 0.</returns>
    private double QueryQuality(Word[] query, FuzzyText text, int textLength, bool sounds)
    {
        // A word that cannot reach any level in this text (its letters are missing and it has no sound to fall back on)
        // rules the text out before any scan: the usual answer for most entries of a large history.
        foreach (var word in query)
        {
            if ((word.Mask & text.Mask) != word.Mask && !CouldBeClose(word, text) && !(sounds && word.Sound is not null))
            {
                return 0;
            }
        }

        Span<double> found = stackalloc double[query.Length];
        for (int i = 0; i < query.Length; i++)
        {
            found[i] = AsTyped(query[i], text);
        }

        double weakest = 1;
        for (int i = 0; i < query.Length; i++)
        {
            double quality = found[i];
            if (quality == 0)
            {
                quality = Close(query[i], text);
                if (quality == 0 && sounds)
                {
                    quality = SoundsAlike(query[i], text);
                }

                if (quality == 0)
                {
                    return 0;
                }
            }

            weakest = Math.Min(weakest, quality);
        }

        return TextQuality(weakest, Closeness(QueryLength(query), textLength));
    }

    /// <summary>The whole search's length: its folded words and one space between each two (see the class remarks).</summary>
    /// <param name="query">The search's words.</param>
    /// <returns>The length.</returns>
    private static int QueryLength(Word[] query)
    {
        int length = query.Length - 1;
        foreach (var word in query)
        {
            length += word.Text.Length;
        }

        return length;
    }

    /// <summary>A folded text's length without the white space at either end.</summary>
    /// <param name="text">The folded text.</param>
    /// <returns>The length; 0 for a text of white space alone.</returns>
    private static int TrimmedLength(FuzzyText text)
    {
        var chars = text.Chars;
        int start = 0;
        int end = chars.Length;
        while (start < end && char.IsWhiteSpace(chars[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(chars[end - 1]))
        {
            end--;
        }

        return end - start;
    }

    /// <summary>
    /// The length of a match widened to the whole word or words it lies in (see the class remarks): a side that ends in a
    /// word character grows over the word characters beyond it, by the whole-word rule's set (<see cref="IsEdgeWordChar"/>),
    /// so a whole word keeps its own length and "test" in "testament" counts as the nine letters it lies in.
    /// </summary>
    /// <param name="text">The folded text.</param>
    /// <param name="start">The match's first character.</param>
    /// <param name="end">One past the match's last character (more than <paramref name="start"/>).</param>
    /// <returns>The widened length.</returns>
    private static int WidenedLength(FuzzyText text, int start, int end)
    {
        // Mirrors IsEdgeStart and IsEdgeEnd: a match whose edge character is no word character already ends at an edge.
        if (start < text.Length && IsEdgeWordChar(text[start]))
        {
            while (start > 0 && IsEdgeWordChar(text[start - 1]))
            {
                start--;
            }
        }

        if (end > 0 && IsEdgeWordChar(text[end - 1]))
        {
            while (end < text.Length && IsEdgeWordChar(text[end]))
            {
                end++;
            }
        }

        return end - start;
    }

    /// <summary>A word's quality at a level for the match <c>[start, end)</c> (<see cref="WordQuality"/> of its widened length).</summary>
    /// <param name="level">The level's quality.</param>
    /// <param name="word">The search word.</param>
    /// <param name="text">The folded text.</param>
    /// <param name="start">The match's first character.</param>
    /// <param name="end">One past its last character.</param>
    /// <returns>The level less the word's length term.</returns>
    private static double MatchQuality(double level, Word word, FuzzyText text, int start, int end) =>
        WordQuality(level, Closeness(word.Text.Length, WidenedLength(text, start, end)));

    /// <summary>
    /// The best as-typed (folded) occurrence of a word (see the class remarks): the occurrence whose level, less the length
    /// of the word it lies in, is best.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <returns>
    /// <see cref="WholeWordQuality"/> for a whole word; <see cref="WordStartQuality"/> or <see cref="InsideQuality"/> less the
    /// word's length term (<see cref="WordQuality"/>); or 0.
    /// </returns>
    private double AsTyped(Word word, FuzzyText text)
    {
        if ((word.Mask & text.Mask) != word.Mask || word.Text.Length > text.Length)
        {
            return 0;
        }

        var chars = text.Chars;
        var needle = word.Text.AsSpan();
        double best = 0;

        // Every occurrence until one stands alone; each search resumes one character further, so overlaps count and the cost
        // stays about one pass over the text. A whole word is exactly as long as the word, so nothing beats it: the scan stops
        // there; any other occurrence may lie in a shorter word than the ones before it, so they are all weighed.
        for (int from = 0; from <= chars.Length - needle.Length;)
        {
            int at = chars[from..].IndexOf(needle);
            if (at < 0)
            {
                break;
            }

            at += from;
            bool start = IsEdgeStart(text, at);
            bool end = IsEdgeEnd(text, at + needle.Length);
            double level = start && end ? WholeWordQuality
                : wholeWord ? 0
                : start || text.IsHumpStart(at) ? WordStartQuality
                : InsideQuality;
            if (level > best)
            {
                best = Math.Max(best, MatchQuality(level, word, text, at, at + needle.Length));
                if (best >= WholeWordQuality)
                {
                    break;
                }
            }

            from = at + 1;
        }

        return best;
    }

    /// <summary>
    /// Whether one word occurs in a text as typed at a word's or a camel hump's start (<see cref="StartsWords"/>): the same
    /// occurrences and edges <see cref="AsTyped"/> weighs, without the lengths.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <returns><see langword="true"/> when an occurrence reaches <see cref="WordStartQuality"/> or better.</returns>
    private bool StartsAWord(Word word, FuzzyText text)
    {
        if ((word.Mask & text.Mask) != word.Mask || word.Text.Length > text.Length)
        {
            return false;
        }

        var chars = text.Chars;
        var needle = word.Text.AsSpan();

        // Every occurrence until one starts a word: each search resumes one character further, so overlaps count.
        for (int from = 0; from <= chars.Length - needle.Length;)
        {
            int at = chars[from..].IndexOf(needle);
            if (at < 0)
            {
                return false;
            }

            at += from;
            bool start = IsEdgeStart(text, at);

            // With "W" only a whole word counts, as in AsTyped; otherwise a word's or a hump's start is enough.
            if (wholeWord ? start && IsEdgeEnd(text, at + needle.Length) : start || text.IsHumpStart(at))
            {
                return true;
            }

            from = at + 1;
        }

        return false;
    }

    /// <summary>
    /// The best close spelling of a word (see the class remarks): of every shape at every anchor, the one whose level, less
    /// the length of the text it matched widened to its words, is best.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <returns>One of the close-spelling qualities less the word's length term (<see cref="WordQuality"/>), or 0.</returns>
    private double Close(Word word, FuzzyText text)
    {
        if (word.Letters.Length < 2 || word.Text.Length > MaxCloseWordLength)
        {
            return 0;
        }

        // Typos may replace letters the text lacks, one edit each; the shapes (joined, humps, in order) need every letter.
        bool shapes = (word.LettersMask & text.Mask) == word.LettersMask;
        bool typos = word.MaxTypos > 0 && FuzzyText.IsWordChar(word.Text[0]) && Absent(word, text) <= word.MaxTypos;
        if (!shapes && !typos)
        {
            return 0;
        }

        char firstLetter = word.Letters[0];
        char firstChar = word.Text[0];
        double best = 0;
        var anchors = text.Anchors;
        for (int k = 0; k < anchors.Count; k++)
        {
            int a = anchors[k];
            char c = text[a];
            if ((c != firstLetter && c != firstChar) || (wholeWord && !IsEdgeStart(text, a)))
            {
                continue;
            }

            // A shape is only tried while its level is above the best so far: the length term only ever lowers a level, so a
            // shape whose level is no better cannot win.
            if (shapes && c == firstLetter)
            {
                int end;
                if (best < JoinedQuality && (end = Joined(word, text, a)) > a)
                {
                    best = Math.Max(best, MatchQuality(JoinedQuality, word, text, a, end));
                }

                if (best < HumpsQuality && word.Letters.Length >= MinAbbreviationLength && (end = Humps(word.Letters, text, a)) > a)
                {
                    best = Math.Max(best, MatchQuality(HumpsQuality, word, text, a, end));
                }

                if (best < InOrderQuality && word.Letters.Length >= MinAbbreviationLength && (end = InOrder(word.Letters, text, a)) > a)
                {
                    best = Math.Max(best, MatchQuality(InOrderQuality, word, text, a, end));
                }
            }

            if (typos && best < OneTypoQuality && c == firstChar)
            {
                int distance = Typos(word.Text, word.MaxTypos, text, a, out int matched);
                if (distance >= 0)
                {
                    best = Math.Max(best, MatchQuality(distance <= 1 ? OneTypoQuality : TwoTyposQuality, word, text, a, a + matched));
                }
            }

            if (best >= OneTypoQuality)
            {
                break; // the best a close spelling can be: the top level, exactly as long as the word
            }
        }

        return best;
    }

    /// <summary>Whether a word may still reach a close spelling in a text, judged by its letters alone (see <see cref="Close"/>).</summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <returns><see langword="false"/> when no close spelling can match.</returns>
    private static bool CouldBeClose(Word word, FuzzyText text) =>
        word.Letters.Length >= 2 && word.Text.Length <= MaxCloseWordLength
        && ((word.LettersMask & text.Mask) == word.LettersMask || (word.MaxTypos > 0 && Absent(word, text) <= word.MaxTypos));

    /// <summary>How many characters of a word the text surely lacks (each needs an edit of its own).</summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <returns>The count of the word's characters whose bit the text's mask lacks.</returns>
    private static int Absent(Word word, FuzzyText text)
    {
        int absent = 0;
        foreach (char c in word.Text)
        {
            if ((FuzzyText.CharBit(c) & text.Mask) == 0)
            {
                absent++;
            }
        }

        return absent;
    }

    /// <summary>
    /// Whether the word's letters match from <paramref name="start"/> with the separators between words ignored on either
    /// side (at most <see cref="MaxSeparatorRun"/> in a row in the text), and some separator was in fact ignored (otherwise it
    /// is an as-typed match).
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="text">The folded text.</param>
    /// <param name="start">Where the first letter is.</param>
    /// <returns>One past the last letter matched, or -1 when there is no match.</returns>
    private int Joined(Word word, FuzzyText text, int start)
    {
        var letters = word.Letters;
        int j = start;
        bool skipped = false;
        for (int i = 0; i < letters.Length;)
        {
            if (j >= text.Length)
            {
                return -1;
            }

            char t = text[j];
            if (t == letters[i])
            {
                i++;
                j++;
                continue;
            }

            if (i > 0 && !FuzzyText.IsWordChar(t))
            {
                // A run of separators between two letters of the text: skipped, if short and followed by a letter.
                int run = 0;
                while (j < text.Length && !FuzzyText.IsWordChar(text[j]))
                {
                    if (++run > MaxSeparatorRun)
                    {
                        return -1;
                    }

                    j++;
                }

                skipped = true;
                continue;
            }

            return -1;
        }

        bool queryHadSeparators = letters.Length != word.Text.Length;
        return (skipped || queryHadSeparators) && (!wholeWord || IsEdgeEnd(text, j)) ? j : -1;
    }

    /// <summary>
    /// Whether the letters match as an abbreviation by camel humps from <paramref name="start"/>: each letter continues the
    /// hump of the one before, or starts a later hump; at least one hump is jumped to; everything lies within one run of text
    /// without white space (an identifier, a path, a snake_case or kebab-case name: "gubi" in "get_user_by_id", not across
    /// the words of a sentence, where a word's start and some later initials would turn up by chance) and within
    /// max(4 × letters, 24) characters.
    /// </summary>
    /// <param name="letters">The word's letters.</param>
    /// <param name="text">The folded text.</param>
    /// <param name="start">Where the first letter is (a hump start).</param>
    /// <returns>One past the last letter matched (by the first way found), or -1 when there is no match.</returns>
    private int Humps(string letters, FuzzyText text, int start)
    {
        var anchors = text.Anchors;

        // The run the letters must stay in: up to the first white space, and no further than the span's limit.
        int end = Math.Min(text.Length, start + Math.Max(4 * letters.Length, 24) + 1);
        for (int j = start; j < end; j++)
        {
            if (char.IsWhiteSpace(text[j]))
            {
                end = j;
                break;
            }
        }

        int budget = HumpBudget;
        int matchedEnd = -1;
        return Step(1, start, jumped: false) ? matchedEnd : -1;

        // Depth-first: continuing the hump first, then each later hump in order, within the step budget. Continuing into the
        // next character when that starts a hump of its own ("xml" + "P" in "XMLParser") counts as a jump. The first way
        // found ends the search, and its last letter is where the match ends.
        bool Step(int i, int previous, bool jumped)
        {
            if (i == letters.Length)
            {
                if (jumped && (!wholeWord || IsEdgeEnd(text, previous + 1)))
                {
                    matchedEnd = previous + 1;
                    return true;
                }

                return false;
            }

            if (--budget < 0)
            {
                return false;
            }

            char c = letters[i];
            int next = previous + 1;
            if (next < end && text[next] == c && Step(i + 1, next, jumped || text.IsHumpStart(next)))
            {
                return true;
            }

            // The first hump after the previous letter (anchors are sorted), then the rest, up to the run's end.
            int k = FirstAnchorAfter(anchors, previous);
            for (; k < anchors.Count && anchors[k] < end; k++)
            {
                int h = anchors[k];
                if (h != next && text[h] == c && Step(i + 1, h, jumped: true))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether the letters occur in order from <paramref name="start"/> within max(2 × letters, letters + 3) characters,
    /// never across white space (the leftmost choice for each letter gives the earliest end, so one greedy pass decides).
    /// </summary>
    /// <param name="letters">The word's letters.</param>
    /// <param name="text">The folded text.</param>
    /// <param name="start">Where the first letter is.</param>
    /// <returns>One past the last letter matched, or -1 when there is no match.</returns>
    private int InOrder(string letters, FuzzyText text, int start)
    {
        int window = Math.Max(2 * letters.Length, letters.Length + 3);
        int j = start + 1;
        for (int i = 1; i < letters.Length; i++)
        {
            while (true)
            {
                if (j >= text.Length || j - start >= window)
                {
                    return -1;
                }

                char t = text[j++];
                if (char.IsWhiteSpace(t))
                {
                    return -1;
                }

                if (t == letters[i])
                {
                    break;
                }
            }
        }

        return !wholeWord || IsEdgeEnd(text, j) ? j : -1;
    }

    /// <summary>
    /// The fewest typos (optimal string alignment: substitutions, insertions, deletions and swaps of two neighbors) between
    /// the word and some text that starts at <paramref name="start"/>, when at most <paramref name="maxTypos"/>.
    /// </summary>
    /// <remarks>
    /// A banded dynamic program over three rolling rows (the swap looks two rows back), at most (64 + 1) × (64 + 2 + 1) cells;
    /// it stops as soon as a whole row exceeds the budget. The text's side may end anywhere in the band, so a word with a typo
    /// also matches the start of a longer word ("colour" in "colorful").
    /// </remarks>
    /// <param name="word">The folded word.</param>
    /// <param name="maxTypos">The typos allowed (1 or 2).</param>
    /// <param name="text">The folded text.</param>
    /// <param name="start">Where the match starts.</param>
    /// <param name="matched">
    /// How many characters of the text the match takes: of the ends with the fewest typos, the one whose widened length
    /// (<see cref="WidenedLength"/>) is closest to the word's; 0 when there is no match.
    /// </param>
    /// <returns>The distance, or -1 when it exceeds <paramref name="maxTypos"/>.</returns>
    private int Typos(string word, int maxTypos, FuzzyText text, int start, out int matched)
    {
        const int Infinity = 1 << 20;
        matched = 0;
        int n = word.Length;
        int m = Math.Min(n + maxTypos, text.Length - start);
        if (m < n - maxTypos)
        {
            return -1;
        }

        Span<int> rows = stackalloc int[3 * (m + 1)];
        var older = rows[..(m + 1)];
        var previous = rows.Slice(m + 1, m + 1);
        var current = rows.Slice(2 * (m + 1), m + 1);
        for (int j = 0; j <= m; j++)
        {
            previous[j] = j <= maxTypos ? j : Infinity;
        }

        for (int i = 1; i <= n; i++)
        {
            current.Fill(Infinity);
            int low = Math.Max(1, i - maxTypos);
            int high = Math.Min(m, i + maxTypos);
            int rowMin = Infinity;
            if (i <= maxTypos)
            {
                current[0] = i;
                rowMin = i;
            }

            char w = word[i - 1];
            for (int j = low; j <= high; j++)
            {
                char t = text[start + j - 1];
                int value = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (w == t ? 0 : 1));
                if (i > 1 && j > 1 && w == text[start + j - 2] && word[i - 2] == t)
                {
                    value = Math.Min(value, older[j - 2] + 1);
                }

                current[j] = value;
                rowMin = Math.Min(rowMin, value);
            }

            if (rowMin > maxTypos)
            {
                return -1;
            }

            var spare = older;
            older = previous;
            previous = current;
            current = spare;
        }

        // The fewest typos decide (one typo always beats two, whatever the lengths: the length term is smaller than the gap
        // between their levels); among ends with as few, the one that leaves the matched word closest to the word's length.
        int best = Infinity;
        double bestCloseness = -1;
        for (int j = Math.Max(1, n - maxTypos); j <= Math.Min(m, n + maxTypos); j++)
        {
            int distance = previous[j];
            if (distance > maxTypos || distance > best || (wholeWord && !IsEdgeEnd(text, start + j)))
            {
                continue;
            }

            double closeness = Closeness(n, WidenedLength(text, start, start + j));
            if (distance < best || closeness > bestCloseness)
            {
                best = distance;
                bestCloseness = closeness;
                matched = j;
            }
        }

        return best <= maxTypos ? best : -1;
    }

    /// <summary>
    /// Whether some whole word of the text (a run of ASCII letters) sounds like the word (see the class remarks), and of
    /// those the one closest to the word's length.
    /// </summary>
    /// <param name="word">The word (with its <see cref="Word.Sound"/>).</param>
    /// <param name="text">The folded text.</param>
    /// <returns><see cref="SoundsAlikeQuality"/> less the word's length term (<see cref="WordQuality"/>), or 0.</returns>
    private static double SoundsAlike(Word word, FuzzyText text)
    {
        if (word.Sound is not { } sound)
        {
            return 0;
        }

        // Words much shorter or longer than the search's cannot share its sounds in practice; their keys are not built.
        int shortest = Math.Max(2, word.Letters.Length - 3);
        int longest = word.Letters.Length + 3;
        var chars = text.Chars;
        double best = 0;
        for (int i = 0; i < chars.Length;)
        {
            if (!IsAsciiLetter(chars[i]))
            {
                i++;
                continue;
            }

            int end = i + 1;
            while (end < chars.Length && IsAsciiLetter(chars[end]))
            {
                end++;
            }

            // A whole word: no letter or digit right before or after it ("smith2" is not a word "smith").
            bool whole = (i == 0 || !FuzzyText.IsWordChar(chars[i - 1])) && (end == chars.Length || !FuzzyText.IsWordChar(chars[end]));
            int length = end - i;
            if (whole && length >= shortest && length <= longest && Metaphone.Matches(chars[i..end], sound))
            {
                // A word that sounds alike and is as long as the search's is the best this level gives: the scan stops.
                best = Math.Max(best, MatchQuality(SoundsAlikeQuality, word, text, i, end));
                if (best >= SoundsAlikeQuality)
                {
                    break;
                }
            }

            i = end;
        }

        return best;
    }

    /// <summary>Whether a folded character is a lower-case ASCII letter.</summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> for <c>a</c>–<c>z</c>.</returns>
    private static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z';

    /// <summary>The index in <paramref name="anchors"/> of the first anchor after <paramref name="position"/>.</summary>
    /// <param name="anchors">The text's anchors, sorted.</param>
    /// <param name="position">A position in the text.</param>
    /// <returns>The index, or <c>anchors.Count</c> when none follows.</returns>
    private static int FirstAnchorAfter(IReadOnlyList<int> anchors, int position)
    {
        int low = 0, high = anchors.Count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (anchors[middle] <= position)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>Whether a match may start at <paramref name="index"/> by the whole-word rule (see <see cref="IsEdgeWordChar"/>).</summary>
    /// <param name="text">The folded text.</param>
    /// <param name="index">The match's start.</param>
    /// <returns><see langword="true"/> at the text's start, after a non-word character, or when the match starts with one.</returns>
    private static bool IsEdgeStart(FuzzyText text, int index) =>
        index == 0 || index >= text.Length || !IsEdgeWordChar(text[index - 1]) || !IsEdgeWordChar(text[index]);

    /// <summary>Whether a match may end right before <paramref name="end"/> by the whole-word rule.</summary>
    /// <param name="text">The folded text.</param>
    /// <param name="end">One past the match's last character.</param>
    /// <returns><see langword="true"/> at the text's end, before a non-word character, or when the match ends with one.</returns>
    private static bool IsEdgeEnd(FuzzyText text, int end) =>
        end >= text.Length || end == 0 || !IsEdgeWordChar(text[end]) || !IsEdgeWordChar(text[end - 1]);

    /// <summary>One folded word of a search, with what its matching needs precomputed.</summary>
    private sealed class Word
    {
        /// <summary>Precomputes a word.</summary>
        /// <param name="text">The folded word.</param>
        /// <param name="sounds">Whether it gets a sound key (the search as typed).</param>
        public Word(string text, bool sounds)
        {
            Text = text;
            Letters = new string(text.Where(FuzzyText.IsWordChar).ToArray());
            MaxTypos = Letters.Length >= TwoTyposLength ? 2 : Letters.Length >= OneTypoLength ? 1 : 0;
            foreach (char c in text)
            {
                Mask |= FuzzyText.CharBit(c);
            }

            foreach (char c in Letters)
            {
                LettersMask |= FuzzyText.CharBit(c);
            }

            if (sounds && Letters.Length >= MinSoundLength && Letters.All(IsAsciiLetter))
            {
                var key = Metaphone.Encode(Letters);
                Sound = key.Length >= MinSoundKeyLength ? key : null;
            }
        }

        /// <summary>The folded word, separators included.</summary>
        public string Text { get; }

        /// <summary>Its letters and digits alone (what joined matches and abbreviations compare).</summary>
        public string Letters { get; }

        /// <summary>The typos forgiven: 0, 1 or 2 by its letters' count.</summary>
        public int MaxTypos { get; }

        /// <summary>The bits (<see cref="FuzzyText.CharBit"/>) of every character of <see cref="Text"/>.</summary>
        public ulong Mask { get; }

        /// <summary>The bits of every character of <see cref="Letters"/>.</summary>
        public ulong LettersMask { get; }

        /// <summary>Its Metaphone key, or <see langword="null"/> when it is not matched by sound.</summary>
        public string? Sound { get; }
    }
}
