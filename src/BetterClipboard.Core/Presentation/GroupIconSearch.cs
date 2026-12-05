using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Search;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The group icon picker's search box (CLAUDE.md §2.81): which icons match what the user typed, best first. An icon is found
/// by its name and by its search words (<see cref="GroupIcon.Keywords"/>), in the interface language and in English, with
/// FUZZ's matching (<see cref="FuzzyMatcher"/>, CLAUDE.md §2.78): case and accents never matter, typos are forgiven, an
/// abbreviation or the letters in order find a word, and the search as typed in the PC's other keyboard layouts counts too.
/// </summary>
/// <remarks>
/// <para><b>Ranking</b> (<see cref="Find"/>):</para>
/// <list type="bullet">
/// <item>A match in the name beats a match in the search words: the words' quality is weighed by
/// <see cref="KeywordWeight"/>, so "mug" finds Coffee below anything named "mug" and above anything that only sounds like
/// it.</item>
/// <item>A name that has a word starting with the search ranks as high as a name that holds it as a whole word, and among
/// names that rank alike the shorter comes first: "book" lists Books before Address book, "video" Video before Video calls.
/// The matcher is asked whether the search starts a word (<c>FuzzyMatcher.StartsWords</c>): FUZZ's length terms (CLAUDE.md
/// §2.78) put a word's start in a long word below a whole word in a long name, which would list Address book first. Every
/// other match keeps FUZZ's quality, closer lengths ranking higher. Ties of search-word matches keep the picker's order.</item>
/// <item>Every word of the search must be found (in the name or the search words), each at the best level it reaches. The
/// search words are matched phrase by phrase, and as one text for a search whose words come from different phrases: a search
/// that is a whole phrase ties with every icon that has it ("money": Payments, Bank, Vault), and FUZZ's closeness counts the
/// phrase's length, not the length of the whole list.</item>
/// </list>
/// <para>
/// <b>Short searches</b> (fewer than <see cref="ShortSearchLength"/> letters or digits) match only at the start of a word:
/// one letter inside a word would match nearly every icon. Chinese, Japanese and Korean are exempt, whose words are not
/// separated by spaces: "车" (car) must find 汽车 and 火车.
/// </para>
/// <para>
/// <b>Cost:</b> one matcher per search, then up to three folded comparisons per icon (the shown name, the English name and one
/// text of everything; a short search also asks whether it starts a word of each); only for an icon that matches, its search
/// phrases one by one and whether the search starts a word of its name. Measured over the whole catalog: a median of 0.1 to 0.5 ms in English and 0.4 to 0.9 ms in Russian, where every
/// icon is matched in both languages (CLAUDE.md §5), so the picker filters at every key without waiting.
/// </para>
/// <para>Pure and thread-safe; the interface language comes from the caller's <c>translate</c>.</para>
/// </remarks>
public static class GroupIconSearch
{
    /// <summary>
    /// The weight of a match found only in the search words: it ranks below a name match of the same quality, and a whole
    /// word among them (0.9 at most, at least 0.8685 with FUZZ's length terms) still ranks above a name that holds the search
    /// with one typo (0.85 at most).
    /// </summary>
    public const double KeywordWeight = 0.9;

    /// <summary>
    /// A search of fewer letters and digits than this matches only at the start of a word (see the class remarks), unless it
    /// holds a Chinese, Japanese or Korean character.
    /// </summary>
    public const int ShortSearchLength = 3;

    /// <summary>
    /// The icons that match a search, best first (see the class remarks).
    /// </summary>
    /// <param name="search">What the user typed; <see langword="null"/>, blank or only invisible characters list every icon.</param>
    /// <param name="translate">
    /// Turns a catalog text (an icon's English name or search words) into the interface language; <see langword="null"/>
    /// uses the app's (<see cref="UiText.Translate(string)"/>). Tests pass another language's.
    /// </param>
    /// <param name="alternates">
    /// The search as typed in the PC's other keyboard layouts (FUZZ's wrong-layout level, <c>KeyboardLayouts.SearchAlternates</c>),
    /// or <see langword="null"/> for none. Such matches rank below every other kind.
    /// </param>
    /// <returns>
    /// The matching icons, best first; every icon in picker order (<see cref="GroupIconCatalog.All"/>) for an empty search,
    /// and an empty list when nothing matches.
    /// </returns>
    public static IReadOnlyList<GroupIcon> Find(string? search, Func<string, string>? translate = null, IReadOnlyList<string>? alternates = null)
    {
        var matcher = FuzzyMatcher.Create(search, wholeWord: false, alternates);
        if (matcher is null)
        {
            return GroupIconCatalog.All;
        }

        translate ??= UiText.Translate;
        bool onlyStarts = IsShort(matcher.Words);
        var icons = GroupIconCatalog.All;
        var found = new List<Rated>();
        for (int i = 0; i < icons.Count; i++)
        {
            var rated = Rate(matcher, icons[i], translate, onlyStarts, i);
            if (rated.Score > 0)
            {
                found.Add(rated);
            }
        }

        found.Sort(Compare);
        return [.. found.Select(rated => rated.Icon)];
    }

    /// <summary>
    /// Whether a search is short (see the class remarks): fewer than <see cref="ShortSearchLength"/> characters in all its
    /// words, and none of them Chinese, Japanese or Korean.
    /// </summary>
    /// <param name="words">The search's words as the matcher folded them.</param>
    /// <returns><see langword="true"/> when only matches at a word's start count.</returns>
    internal static bool IsShort(IReadOnlyList<string> words) =>
        words.Sum(word => word.Length) < ShortSearchLength && !words.Any(word => word.Any(IsCjk));

    /// <summary>
    /// Whether a character belongs to a script whose words are not separated by spaces (Chinese, Japanese, Korean), where
    /// a word's start says nothing: CJK radicals to the unified ideographs (with kana and Bopomofo between), Hangul
    /// syllables, compatibility ideographs and half-width kana; a surrogate counts too (the ideographs beyond the BMP).
    /// </summary>
    /// <param name="c">A folded character of the search.</param>
    /// <returns><see langword="true"/> for such a character.</returns>
    internal static bool IsCjk(char c) =>
        c is >= '\u2E80' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF66' and <= '\uFF9F'
        || char.IsSurrogate(c);

    /// <summary>
    /// How well one icon matches (see the class remarks).
    /// </summary>
    /// <param name="matcher">The compiled search.</param>
    /// <param name="icon">The icon.</param>
    /// <param name="translate">Turns a catalog text into the interface language.</param>
    /// <param name="onlyStarts">Whether only matches at a word's start count (a short search, see the class remarks).</param>
    /// <param name="index">The icon's place in the picker, the last tie-breaker.</param>
    /// <returns>The icon's rating; a score of 0 means no match.</returns>
    private static Rated Rate(FuzzyMatcher matcher, GroupIcon icon, Func<string, string> translate, bool onlyStarts, int index)
    {
        string name = translate(icon.Name);
        string keywords = translate(icon.Keywords);
        bool sameName = string.Equals(name, icon.Name, StringComparison.Ordinal);
        bool sameKeywords = string.Equals(keywords, icon.Keywords, StringComparison.Ordinal);

        double byName = Counted(matcher, name, onlyStarts);
        if (!sameName)
        {
            byName = Math.Max(byName, Counted(matcher, icon.Name, onlyStarts));
        }

        // A word of the name that starts with the search is as good a name match as a whole word: the shorter name then wins
        // the tie ("book": Books, then Address book). Asked of the matcher, not read from the quality: FUZZ's length terms put
        // the start of "Books" (0.975) under the whole word in the longer "Address book" (0.977), CLAUDE.md §2.78.
        if (byName > 0 && (matcher.StartsWords(name) || (!sameName && matcher.StartsWords(icon.Name))))
        {
            byName = FuzzyMatcher.WholeWordQuality;
        }

        // One text of everything, so the words of a search may come from different parts ("gold star": two search words of
        // Favorites; "cafe" with the English name in another language). Line breaks keep the parts' words apart.
        string all = $"{name}\n{keywords}";
        if (!sameName)
        {
            all += $"\n{icon.Name}";
        }

        if (!sameKeywords)
        {
            all += $"\n{icon.Keywords}";
        }

        double byWords = Counted(matcher, all, onlyStarts);

        // Then each search phrase on its own, when the text of everything matched at all (a phrase is part of it, so nothing
        // is lost by asking it first): a search that is a whole phrase ties with every icon that has it ("money": Payments,
        // Bank, Vault, in picker order), and FUZZ's closeness (CLAUDE.md §2.78) counts the phrase's length, never the length
        // of the whole list, which says nothing about the icon.
        if (byWords > 0)
        {
            byWords = Math.Max(byWords, BestPhrase(matcher, keywords, onlyStarts));
            if (!sameKeywords)
            {
                byWords = Math.Max(byWords, BestPhrase(matcher, icon.Keywords, onlyStarts));
            }
        }

        byWords *= KeywordWeight;
        return byName > 0 && byName >= byWords
            ? new Rated(icon, byName, ByName: true, name.Length, index)
            : new Rated(icon, byWords, ByName: false, name.Length, index);
    }

    /// <summary>
    /// The best quality of one search phrase of a list (<see cref="GroupIcon.Keywords"/>, comma-separated in every language).
    /// </summary>
    /// <param name="matcher">The compiled search.</param>
    /// <param name="keywords">The list.</param>
    /// <param name="onlyStarts">Whether only matches at a word's start count (a short search).</param>
    /// <returns>The best phrase's quality, or 0 when no single phrase holds every word of the search.</returns>
    private static double BestPhrase(FuzzyMatcher matcher, string keywords, bool onlyStarts)
    {
        double best = 0;
        foreach (string phrase in keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            best = Math.Max(best, Counted(matcher, phrase, onlyStarts));
        }

        return best;
    }

    /// <summary>
    /// How well a text matches, or 0 when a short search does not start a word of it (see the class remarks).
    /// </summary>
    /// <param name="matcher">The compiled search.</param>
    /// <param name="text">A name, or the text of everything an icon is found by.</param>
    /// <param name="onlyStarts">Whether only matches at a word's start count (a short search).</param>
    /// <returns>The matcher's quality, or 0.</returns>
    private static double Counted(FuzzyMatcher matcher, string text, bool onlyStarts) =>
        onlyStarts && !matcher.StartsWords(text) ? 0 : matcher.Quality(text);

    /// <summary>
    /// The result order: the higher score first; among name matches of one score the shorter name; then the picker's order.
    /// </summary>
    /// <param name="a">One rating.</param>
    /// <param name="b">The other.</param>
    /// <returns>Negative when <paramref name="a"/> comes first.</returns>
    private static int Compare(Rated a, Rated b)
    {
        int byScore = b.Score.CompareTo(a.Score);
        if (byScore != 0)
        {
            return byScore;
        }

        if (a.ByName && b.ByName && a.NameLength != b.NameLength)
        {
            return a.NameLength.CompareTo(b.NameLength);
        }

        return a.Index.CompareTo(b.Index);
    }

    /// <summary>One icon's rating for a search.</summary>
    /// <param name="Icon">The icon.</param>
    /// <param name="Score">Its quality, 0 to 1 (0: no match).</param>
    /// <param name="ByName">Whether the score came from the name rather than the search words.</param>
    /// <param name="NameLength">The shown name's length, the tie-breaker among name matches.</param>
    /// <param name="Index">Its place in the picker, the last tie-breaker.</param>
    private readonly record struct Rated(GroupIcon Icon, double Score, bool ByName, int NameLength, int Index);
}
