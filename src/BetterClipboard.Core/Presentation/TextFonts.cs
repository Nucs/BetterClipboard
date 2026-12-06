namespace BetterClipboard.Core.Presentation;

/// <summary>
/// A place copied text is drawn in, which Settings › Panel › Text font › <i>Font per place</i> can give a font of its own
/// (CLAUDE.md §2.79). In the order Settings lists them.
/// </summary>
/// <remarks>
/// Stored by name (<see cref="TextFonts.PlaceName"/>) and read leniently (<see cref="TextFonts.TryParsePlace"/>), never as a
/// number: a name a later version adds is dropped by an older one, which a number could silently turn into another place.
/// </remarks>
public enum TextFontPlace
{
    /// <summary>The text on the panel's cards (and a color card's code).</summary>
    Cards = 0,

    /// <summary>The text viewer's Formatted view: a document's own text (paragraphs, headings, lists and quotes).</summary>
    Formatted = 1,

    /// <summary>
    /// Code in the text viewer's Formatted view: a document's code blocks, inline code and tables, and code drawn in its
    /// colors or re-indented (a JSON or XML text formatted).
    /// </summary>
    Code = 2,

    /// <summary>The text viewer's As copied view, all of it.</summary>
    AsCopied = 3,

    /// <summary>The hover peek of a long text, all of it.</summary>
    Peek = 4,

    /// <summary>The editor of a card (Edit, F2).</summary>
    Editor = 5,
}

/// <summary>
/// The fonts copied text is drawn in (CLAUDE.md §2.79): one font for every place by default (Settings › Panel ›
/// <i>Text font</i>), and a font of its own for any place the user picks one for (<i>Font per place</i>). Pure: which fonts
/// Windows has is the caller's predicate.
/// </summary>
/// <remarks>
/// <para>
/// <b>The owner's request</b> (2026-12-05): "i want font pickable in settings. have our original font and current font
/// (which is default) proposed at the top of the fonts dropdown and then the fonts are the ones in the operation system",
/// and, choosing "All copied text": "also allow picking per place while default is one for all". The original font is
/// <see cref="Original"/> (Segoe UI: the cards and the Formatted view until 2026-11-16, CLAUDE.md §2.50); the current one is
/// the default code font (<see cref="DefaultFamily"/>).
/// </para>
/// <para>
/// <b>How a place finds its font</b> (<see cref="Resolve"/>): its own font when one is picked and can be drawn, else the
/// text font when one is picked and can be drawn, else the default. A font that cannot be drawn (uninstalled since it was
/// picked, a hand-edited name, or installed after the app started: WinUI reads Windows' fonts once per process) is kept in
/// the settings, so it applies again once it is installed, or the app restarted.
/// </para>
/// </remarks>
public static class TextFonts
{
    /// <summary>
    /// The original font, proposed second at the top of the list: what the cards and the Formatted view drew text in until
    /// 2026-11-16 (the interface font).
    /// </summary>
    public const string Original = "Segoe UI";

    /// <summary>
    /// The default font where Windows has it: Windows 11 ships it, and Windows Terminal (1.18 and later) shares its own copy
    /// with every app through its package's shared fonts, so DirectWrite lists it also where Windows' font folder lacks the
    /// file (Tiny11, measured 2026-12-05).
    /// </summary>
    public const string PreferredDefault = "Cascadia Mono";

    /// <summary>The default font where Windows has no <see cref="PreferredDefault"/> (Windows 10).</summary>
    public const string FallbackDefault = "Consolas";

    /// <summary>
    /// The longest name kept, in UTF-16 units: font family names are short (GDI's limit is 31), and a hand-edited file must
    /// not carry a novel into every place a name is shown.
    /// </summary>
    public const int MaxNameLength = 100;

    /// <summary>Every place, in the order Settings lists them.</summary>
    public static IReadOnlyList<TextFontPlace> Places { get; } = Enum.GetValues<TextFontPlace>();

    /// <summary>The default font on this PC: <see cref="PreferredDefault"/> where it can be drawn, else <see cref="FallbackDefault"/>.</summary>
    /// <param name="canDraw">
    /// Whether a font family by that name can be drawn (must not throw): Windows has it, and the app asks too that it had it
    /// when the process started (CLAUDE.md §2.79).
    /// </param>
    /// <returns>The family name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="canDraw"/> is <see langword="null"/>.</exception>
    public static string DefaultFamily(Func<string, bool> canDraw)
    {
        ArgumentNullException.ThrowIfNull(canDraw);
        return canDraw(PreferredDefault) ? PreferredDefault : FallbackDefault;
    }

    /// <summary>
    /// A font name as the settings keep it: trimmed, or <see langword="null"/> for a blank name, one longer than
    /// <see cref="MaxNameLength"/>, or one no font can have.
    /// </summary>
    /// <remarks>
    /// Refused: control characters, and the comma and the hash sign. XAML reads a comma as a list of fallback fonts and a
    /// hash as a font file's address ("file#family"), so a name holding either could never be drawn as itself; DirectWrite
    /// lists none such.
    /// </remarks>
    /// <param name="name">The name, from the settings file or the list.</param>
    /// <returns>The name to keep, or <see langword="null"/>.</returns>
    public static string? NormalizeName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return null;
        }

        foreach (char c in trimmed)
        {
            if (char.IsControl(c) || c is ',' or '#')
            {
                return null;
            }
        }

        return trimmed;
    }

    /// <summary>A place's name as the settings file keeps it.</summary>
    /// <param name="place">The place.</param>
    /// <returns>Its name ("Cards", "AsCopied", …).</returns>
    public static string PlaceName(TextFontPlace place) => place.ToString();

    /// <summary>Reads a place's name leniently: names only, in any letter case; never a number.</summary>
    /// <param name="name">The name, from the settings file.</param>
    /// <param name="place">The place, when the name is one.</param>
    /// <returns>Whether the name is a place's.</returns>
    public static bool TryParsePlace(string? name, out TextFontPlace place)
    {
        foreach (var candidate in Places)
        {
            if (string.Equals(PlaceName(candidate), name?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                place = candidate;
                return true;
            }
        }

        place = default;
        return false;
    }

    /// <summary>
    /// The places' own fonts as the settings keep them: canonical place names in Settings' order, each once, with names
    /// kept by <see cref="NormalizeName"/>; unknown places and unusable names dropped.
    /// </summary>
    /// <param name="stored">The places' fonts from the file (may be <see langword="null"/> or hold anything).</param>
    /// <returns>A new map (empty when no place has a font of its own).</returns>
    public static IReadOnlyDictionary<string, string> NormalizePlaces(IReadOnlyDictionary<string, string>? stored)
    {
        var picked = new Dictionary<TextFontPlace, string>();
        foreach (var (key, value) in stored ?? new Dictionary<string, string>())
        {
            // A place written twice in another letter case keeps the first one read.
            if (TryParsePlace(key, out var place) && NormalizeName(value) is { } family)
            {
                picked.TryAdd(place, family);
            }
        }

        var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var place in Places)
        {
            if (picked.TryGetValue(place, out var family))
            {
                normalized[PlaceName(place)] = family;
            }
        }

        return normalized;
    }

    /// <summary>The font a place was given of its own, or <see langword="null"/> when it follows the text font.</summary>
    /// <param name="byPlace">The places' fonts (<see cref="Settings.AppSettings.TextFontsByPlace"/>; may be <see langword="null"/>).</param>
    /// <param name="place">The place.</param>
    /// <returns>The name kept for it, or <see langword="null"/>.</returns>
    public static string? FontFor(IReadOnlyDictionary<string, string>? byPlace, TextFontPlace place)
    {
        foreach (var (key, value) in byPlace ?? new Dictionary<string, string>())
        {
            if (TryParsePlace(key, out var candidate) && candidate == place && NormalizeName(value) is { } family)
            {
                return family;
            }
        }

        return null;
    }

    /// <summary>The places' fonts with one place's changed: given a font of its own, or (<see langword="null"/>) following the text font again.</summary>
    /// <param name="byPlace">The places' fonts now (may be <see langword="null"/>).</param>
    /// <param name="place">The place to change.</param>
    /// <param name="family">Its font, or <see langword="null"/> to follow the text font.</param>
    /// <returns>A new, normalized map.</returns>
    public static IReadOnlyDictionary<string, string> WithPlaceFont(IReadOnlyDictionary<string, string>? byPlace, TextFontPlace place, string? family)
    {
        var changed = new Dictionary<string, string>(NormalizePlaces(byPlace), StringComparer.Ordinal);
        changed.Remove(PlaceName(place));
        if (NormalizeName(family) is { } kept)
        {
            changed[PlaceName(place)] = kept;
        }

        return NormalizePlaces(changed);
    }

    /// <summary>
    /// The font every place draws copied text in: its own when picked and it can be drawn, else the text font when picked
    /// and it can be drawn, else the default (<see cref="DefaultFamily"/>).
    /// </summary>
    /// <param name="textFont">The text font (<see cref="Settings.AppSettings.TextFont"/>; <see langword="null"/> for the default).</param>
    /// <param name="byPlace">The places' own fonts (<see cref="Settings.AppSettings.TextFontsByPlace"/>; may be <see langword="null"/>).</param>
    /// <param name="canDraw">
    /// Whether a font family by that name can be drawn (must not throw; asked a handful of times): Windows has it, and the app
    /// asks too that it had it when the process started (CLAUDE.md §2.79).
    /// </param>
    /// <returns>The resolved fonts.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="canDraw"/> is <see langword="null"/>.</exception>
    public static TextFontSet Resolve(string? textFont, IReadOnlyDictionary<string, string>? byPlace, Func<string, bool> canDraw)
    {
        string fallback = DefaultFamily(canDraw);
        string main = NormalizeName(textFont) is { } chosen && canDraw(chosen) ? chosen : fallback;
        string For(TextFontPlace place) => FontFor(byPlace, place) is { } own && canDraw(own) ? own : main;
        return new TextFontSet(
            fallback,
            For(TextFontPlace.Cards),
            For(TextFontPlace.Formatted),
            For(TextFontPlace.Code),
            For(TextFontPlace.AsCopied),
            For(TextFontPlace.Peek),
            For(TextFontPlace.Editor));
    }

    /// <summary>
    /// The two fonts a view of the text viewer or the hover peek is drawn with: a document's own text (the RTF's prose font)
    /// and its code (the code font, which a code document and a plain-text load use for all of it).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The places as Settings names them, by what the view shows:
    /// </para>
    /// <list type="bullet">
    /// <item>the hover peek: all of it in <see cref="TextFontSet.Peek"/>;</item>
    /// <item>a drawn Markdown document: its text in <see cref="TextFontSet.Formatted"/>, its code blocks, inline code and tables in <see cref="TextFontSet.Code"/>;</item>
    /// <item>code in the Formatted view, colored or re-indented (C#, JSON formatted): <see cref="TextFontSet.Code"/>;</item>
    /// <item>
    /// everything else, the As copied view and a text nothing formats (plain text, a log, a Markdown text too long to draw):
    /// <see cref="TextFontSet.AsCopied"/>. Such a text has no Formatted view to switch to, and is shown as it was copied.
    /// </item>
    /// </list>
    /// </remarks>
    /// <param name="fonts">The fonts in use.</param>
    /// <param name="view">The view about to be drawn.</param>
    /// <param name="peek">Whether it is drawn in the hover peek rather than the text viewer.</param>
    /// <returns>The prose font and the code font.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fonts"/> or <paramref name="view"/> is <see langword="null"/>.</exception>
    public static (string Prose, string Code) ForView(TextFontSet fonts, TextView.TextViewRendering view, bool peek)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentNullException.ThrowIfNull(view);
        if (peek)
        {
            return (fonts.Peek, fonts.Peek);
        }

        if (view.IsDocument)
        {
            return (fonts.Formatted, fonts.Code);
        }

        // Formatted code: colors from its language, or its lines re-indented. A code document without either shows the text
        // exactly as copied, whatever the switch says (it is not offered then).
        return view.Formatted && (view.IsReindented || view.Tokens.Count > 0)
            ? (fonts.Code, fonts.Code)
            : (fonts.AsCopied, fonts.AsCopied);
    }
}

/// <summary>
/// The font family every place draws copied text in (<see cref="TextFonts.Resolve"/>): a font the app can draw, never a
/// missing one or one installed after the app started. Compared by value, so a settings change that leaves every font as it was changes nothing on screen.
/// </summary>
/// <param name="DefaultFamily">The default font on this PC (<see cref="TextFonts.DefaultFamily"/>): a place drawn in it keeps the panel's fallback chain.</param>
/// <param name="Cards">The cards' font.</param>
/// <param name="Formatted">The Formatted view's font for a document's own text.</param>
/// <param name="Code">The Formatted view's font for code and tables.</param>
/// <param name="AsCopied">The As copied view's font.</param>
/// <param name="Peek">The hover peek's font.</param>
/// <param name="Editor">The editor's font.</param>
public sealed record TextFontSet(string DefaultFamily, string Cards, string Formatted, string Code, string AsCopied, string Peek, string Editor)
{
    /// <summary>Every place in the default font: what the panel draws before the settings were resolved.</summary>
    /// <param name="defaultFamily">The default font on this PC.</param>
    /// <returns>The set.</returns>
    public static TextFontSet AllDefault(string defaultFamily) =>
        new(defaultFamily, defaultFamily, defaultFamily, defaultFamily, defaultFamily, defaultFamily, defaultFamily);

    /// <summary>The font a place draws in.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The family name.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="place"/> is not one of <see cref="TextFontPlace"/>'s members.</exception>
    public string For(TextFontPlace place) => place switch
    {
        TextFontPlace.Cards => Cards,
        TextFontPlace.Formatted => Formatted,
        TextFontPlace.Code => Code,
        TextFontPlace.AsCopied => AsCopied,
        TextFontPlace.Peek => Peek,
        TextFontPlace.Editor => Editor,
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, "Not a place copied text is drawn in."),
    };

    /// <summary>
    /// The fonts for the log, in English whatever the interface language: "every place in Cascadia Mono", or each place with
    /// its font when they differ. Font names only, never anything copied.
    /// </summary>
    /// <returns>The text.</returns>
    public string Describe()
    {
        if (TextFonts.Places.All(place => string.Equals(For(place), Cards, StringComparison.OrdinalIgnoreCase)))
        {
            return $"every place in {Cards}";
        }

        return $"cards {Cards}, Formatted {Formatted}, code and tables {Code}, As copied {AsCopied}, hover peek {Peek}, editor {Editor}";
    }
}
