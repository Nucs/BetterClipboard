using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace BetterClipboard.Core.Localization;

/// <summary>
/// One interface language shipped inside <c>BetterClipboard.Core.dll</c>: its own name, its English name, its flag and
/// its catalog of UI strings — everything the first-start language picker, Settings › Language and the lookups need,
/// read once from the embedded <c>Localization/{tag}.json</c> and <c>Localization/Flags/{flag}.svg</c>.
/// </summary>
/// <remarks>
/// <para>
/// A language is data, not code: adding one means adding its catalog (and its flag when no shipped language uses that
/// flag yet) to <c>src/BetterClipboard.Core/Localization</c>. <see cref="UiText.Languages"/> finds it, the picker and
/// Settings list it once enough of it is translated (<see cref="UiText.Languages"/>), and <c>LocalizationTests</c> check
/// its structure and report what it still lacks. Nothing is read from disk at run time, so a
/// release is one build for every language, and a copy can never miss a language file.
/// </para>
/// <para>Instances are immutable and shared by every thread.</para>
/// </remarks>
public sealed class UiLanguage
{
    /// <summary>The flag's SVG document, kept private so no caller can change what every other caller draws.</summary>
    private readonly byte[] flagSvg;

    /// <summary>
    /// Cached <see cref="Culture"/>. Computed on first use, not in the constructor: the class is built while
    /// <see cref="UiText"/> initializes, and most languages never format a date. Two threads racing here compute the
    /// same culture, so the race is harmless and the instance stays effectively immutable.
    /// </summary>
    private CultureInfo? culture;

    /// <summary>Cached <see cref="WindowsLanguageNames"/>, computed on first use like <see cref="culture"/>.</summary>
    private IReadOnlyList<string>? windowsLanguageNames;

    /// <summary>
    /// Creates a language from its parsed catalog; only <see cref="UiText"/> does, from the embedded resources.
    /// </summary>
    /// <param name="tag">The catalog's file name without <c>.json</c>.</param>
    /// <param name="name">The language's name in itself.</param>
    /// <param name="englishName">The language's name in English.</param>
    /// <param name="flag">The flag's two-letter code (the SVG's file name).</param>
    /// <param name="flagSvg">The flag's SVG document; owned by the new instance from now on.</param>
    /// <param name="alsoFor">Extra Windows display-language names that pick this catalog by their exact name.</param>
    /// <param name="plurals">The language's CLDR plural rules, from the header's <c>"plurals"</c>.</param>
    /// <param name="strings">
    /// The UI strings by key, right-to-left ones already embedded (<see cref="IsRightToLeft"/>); owned by the new instance
    /// from now on.
    /// </param>
    /// <param name="rightToLeft">Whether the header says <c>"direction": "rtl"</c>.</param>
    internal UiLanguage(
        string tag,
        string name,
        string englishName,
        string flag,
        byte[] flagSvg,
        IReadOnlyList<string> alsoFor,
        PluralRules plurals,
        IReadOnlyDictionary<string, string> strings,
        bool rightToLeft)
    {
        Tag = tag;
        Name = name;
        EnglishName = englishName;
        Flag = flag;
        this.flagSvg = flagSvg;
        AlsoFor = alsoFor;
        Plurals = plurals;
        Strings = strings;
        IsRightToLeft = rightToLeft;
    }

    /// <summary>
    /// The catalog's tag: its file name without <c>.json</c> (<c>en</c>, <c>zh-Hans</c>). An explicit choice stores it in
    /// <c>AppSettings.InterfaceLanguage</c>, and what is worded in one language whatever the interface's is (a language's own
    /// name, the picker's heading) hands it to XAML's <c>Language</c>, so Chinese characters get the right font; a window as
    /// a whole names <see cref="TextLanguage"/> instead. Never translated, never shown.
    /// </summary>
    public string Tag { get; }

    /// <summary>
    /// The language's name in itself (<c>简体中文</c>, <c>English</c>). The picker shows it first, so people find their
    /// language without reading English.
    /// </summary>
    public string Name { get; }

    /// <summary>The language's name in English (<c>Chinese (Simplified)</c>), shown next to its own name.</summary>
    public string EnglishName { get; }

    /// <summary>
    /// The flag drawn next to the names: the lowercase ISO 3166-1 code of a country whose flag stands for the language
    /// (<c>us</c>, <c>cn</c>), which is also the SVG's file name. A flag is a hint for the eye only; the names say which
    /// language it is, and screen readers read the names.
    /// </summary>
    public string Flag { get; }

    /// <summary>
    /// The flag's SVG document (UTF-8), for an image source. Read-only: it is the same buffer for every caller.
    /// </summary>
    public ReadOnlyMemory<byte> FlagSvg => flagSvg;

    /// <summary>
    /// Windows display-language names that pick this catalog when Windows uses exactly that name although the tag is
    /// not one of its parent cultures (<c>zh</c> for <c>zh-Hans</c>). Matched only by the exact name, never through a
    /// parent: <c>zh-TW</c>'s parents end in <c>zh</c>, and Traditional Chinese must not turn into Simplified.
    /// </summary>
    public IReadOnlyList<string> AlsoFor { get; }

    /// <summary>
    /// The language's CLDR plural rules (the header's <c>"plurals"</c>): which form of a plural string a count takes, and
    /// so which forms (<c>#one</c>, <c>#few</c>, …) a complete catalog gives every plural string
    /// (<see cref="PluralRules.Categories"/>).
    /// </summary>
    public PluralRules Plurals { get; }

    /// <summary>
    /// Whether the language is written right to left (the header's <c>"direction": "rtl"</c>; Hebrew). The windows keep
    /// their left-to-right layout in every language (the owner's choice, 2026-11-09), so the text carries its direction
    /// instead: each translation that holds right-to-left text is embedded in a right-to-left run (U+202B … U+202C) when
    /// the catalog loads, and lines the code joins from several pieces are embedded as a whole
    /// (<see cref="UiText.JoinLine(string, IEnumerable{string})"/>).
    /// </summary>
    /// <remarks>
    /// Why: a left-to-right paragraph lays its runs out from the left. A Hebrew sentence with an English name in the
    /// middle ("… ב-Claude Code …") would show its Hebrew stretches in the wrong order around the name, a sentence that
    /// starts with a number ("5 פריטים") would read "items 5", and the final period would land at the sentence's start.
    /// Inside the embedding the sentence is ordered right to left as a whole and stays aligned left with everything else.
    /// Footgun: code that inspects a translation's first or last character sees the embedding's marks
    /// (<c>UpdateText.AsSentence</c> skips them).
    /// </remarks>
    public bool IsRightToLeft { get; }

    /// <summary>
    /// The .NET culture of the tag (<c>zh-Hans</c>, <c>en</c>): its day and month names and time patterns are the
    /// language's own, so dates in the panel read "周三 14:02" in Chinese even on an English Windows
    /// (<see cref="UiText.DateCulture(CultureInfo)"/>). The invariant culture when this .NET has no culture of that name (never for
    /// the shipped tags; a guard for a catalog added under an unusual name).
    /// </summary>
    public CultureInfo Culture => culture ??= ResolveCulture(Tag);

    /// <summary>
    /// The names Windows' resource loader is given for this language, most specific first (<c>zh-CN</c>, then
    /// <c>zh-Hans</c>): WinUI ships the text of its own controls (a text box's Cut, Copy and Paste) in folders named by
    /// region (<c>zh-CN\Microsoft.ui.xaml.dll.mui</c>), and a bare script tag finds none of them.
    /// </summary>
    /// <remarks>
    /// The specific name comes from .NET's own mapping (<see cref="CultureInfo.CreateSpecificCulture"/>), so a new catalog
    /// needs no list of its own here. Empty when .NET knows no culture of that name.
    /// </remarks>
    public IReadOnlyList<string> WindowsLanguageNames => windowsLanguageNames ??= ResolveWindowsLanguageNames(Tag);

    /// <summary>
    /// The language a window names for all its text (XAML's <c>Language</c>) while this is the interface language. A window
    /// that names none gets Windows' first language, which draws a Chinese interface on an English Windows in a Japanese font,
    /// with a Traditional Chinese one for the characters that font lacks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two things read the name. WinUI picks the font of Chinese characters by it and by nothing else (its own copy of
    /// DirectWrite looks at the first language alone, where Windows' goes on to the user's other languages), and screen
    /// readers pick the voice that reads the words.
    /// </para>
    /// <para>
    /// The name holds for every text in the window, the copied ones too, and that is where it could do harm: "en" on a Chinese
    /// Windows would take the proper font away from every Chinese copy. So Windows' own language stays in two cases. It is
    /// the interface's own language: its name also says the region, whose fonts and voice are the user's
    /// (<c>zh-TW</c>, <c>es-MX</c>). Or it is written with Chinese characters and this one is not: only Windows' name says
    /// then which font they get.
    /// </para>
    /// </remarks>
    /// <param name="windowsLanguage">
    /// Windows' first preferred language (<c>en-US</c>, <c>zh-Hans-CN</c>), the one WinUI falls back to; null or blank when it
    /// is not known.
    /// </param>
    /// <returns>A BCP-47 name, never empty: <paramref name="windowsLanguage"/> as it was given, or this language's own.</returns>
    public string TextLanguage(string? windowsLanguage)
    {
        // With its region ("zh-CN", not "zh-Hans"): voices are found by it. The tag itself for a language .NET has no culture of.
        string own = WindowsLanguageNames.Count > 0 ? WindowsLanguageNames[0] : Tag;
        if (string.IsNullOrWhiteSpace(windowsLanguage))
        {
            return own;
        }

        string windows = PrimaryLanguage(windowsLanguage);
        string mine = PrimaryLanguage(Tag);
        bool windowsKnowsBetter = windows == mine || (UsesChineseCharacters(windows) && !UsesChineseCharacters(mine));
        return windowsKnowsBetter ? windowsLanguage : own;
    }

    /// <summary>How many entries the catalog holds (its UI strings plus one per plural form).</summary>
    public int Count => Strings.Count;

    /// <summary>
    /// The catalog's UI strings by key: mostly the English text itself, a <c>T</c> + 12-hex-digit hash key where the
    /// English is kept out of the code, and <c>{english}#{category}</c> for each form of a plural string.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Strings { get; }

    /// <summary>Looks up one UI string of this catalog, without falling back to English.</summary>
    /// <param name="key">The string's key.</param>
    /// <param name="text">The catalog's text for it, when it has one.</param>
    /// <returns>Whether this catalog has the key.</returns>
    public bool TryGet(string key, [NotNullWhen(true)] out string? text) => Strings.TryGetValue(key, out text);

    /// <summary>The tag, for logs and debugging.</summary>
    /// <returns>The tag.</returns>
    public override string ToString() => Tag;

    /// <summary>The language of a BCP-47 name without its script and region, in lowercase (<c>zh</c> of <c>zh-Hans-CN</c>).</summary>
    /// <param name="name">The name; not blank.</param>
    /// <returns>Its first part, whole: <c>est</c> (Estonian) is not taken for <c>es</c>.</returns>
    private static string PrimaryLanguage(string name) => name.Trim().Split('-', 2)[0].ToLowerInvariant();

    /// <summary>
    /// Whether a language is one of those whose name picks the font of Chinese characters: each of them draws many of the same
    /// characters in its own shapes, with fonts of its own.
    /// </summary>
    /// <param name="language">The language without script and region (<see cref="PrimaryLanguage"/>).</param>
    /// <returns><see langword="true"/> for Chinese, Japanese and Korean.</returns>
    private static bool UsesChineseCharacters(string language) => language is "zh" or "ja" or "ko";

    /// <summary>The culture of a tag, or the invariant culture when .NET has none of that name.</summary>
    /// <param name="tag">A catalog tag.</param>
    /// <returns>The culture (shared, read-only).</returns>
    private static CultureInfo ResolveCulture(string tag)
    {
        try
        {
            return CultureInfo.GetCultureInfo(tag);
        }
        catch (CultureNotFoundException)
        {
            // Only reachable for a catalog named after no culture .NET knows; its words still show, its dates use the
            // invariant names.
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>The specific culture's name, then the tag itself, without repeats.</summary>
    /// <param name="tag">A catalog tag.</param>
    /// <returns>The names; empty when .NET knows no culture of that name.</returns>
    private static IReadOnlyList<string> ResolveWindowsLanguageNames(string tag)
    {
        try
        {
            var specific = CultureInfo.CreateSpecificCulture(tag).Name;
            return string.Equals(specific, tag, StringComparison.OrdinalIgnoreCase) || specific.Length == 0 ? [tag] : [specific, tag];
        }
        catch (CultureNotFoundException)
        {
            return [];
        }
    }
}
