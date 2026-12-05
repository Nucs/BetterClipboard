using System.Globalization;
using System.Text;

namespace BetterClipboard.Core.Model;

/// <summary>
/// Where a card's title shows in the panel (CLAUDE.md §2.73): in the card's first row, before or after the app it came from
/// and the time, or on a line of its own between that row and the copied text.
/// </summary>
/// <remarks>
/// Stored as its number in <c>clips.title_place</c> and by name in the settings (<see cref="CardTitles.PlaceName"/>); a
/// number or name a later version may add reads as <see cref="Start"/> (<see cref="CardTitles.PlaceOf"/>,
/// <see cref="CardTitles.ParsePlace"/>), never as an error.
/// </remarks>
public enum TitlePlace
{
    /// <summary>At the start of the card's first row, before the app it came from (the owner's default).</summary>
    Start = 0,

    /// <summary>At the end of the card's first row, right after the time and the kind's details, in the same line of text.</summary>
    End = 1,

    /// <summary>On a line of its own under the card's first row, above the copied text.</summary>
    SecondLine = 2,
}

/// <summary>
/// A title the user gave a card (the card menu's <i>Title…</i>, or Ctrl+T; CLAUDE.md §2.73): its text, where it shows, and
/// whether it shows instead of the app the content came from.
/// </summary>
/// <param name="Text">The title, already normalized (<see cref="CardTitles.Normalize"/>): one line, never blank.</param>
/// <param name="Place">Where it shows in the card.</param>
/// <param name="HidesSource">
/// Whether it shows <i>instead of</i> the app the content came from and the document inside it (a Notepad++ tab's name): the
/// owner's "in exclusion to"; <see langword="false"/> shows both ("in addition to").
/// </param>
public sealed record CardTitle(string Text, TitlePlace Place, bool HidesSource);

/// <summary>The rules every card title follows, wherever it comes from (the title dialog, the store, a hand-edited value).</summary>
public static class CardTitles
{
    /// <summary>
    /// The most text elements (what a reader counts as characters: an emoji with its modifiers is one) a title keeps. A title
    /// names a card in one row of a panel some 400 DIPs wide; longer text belongs in the card's text, which Edit changes.
    /// </summary>
    public const int MaxLength = 100;

    /// <summary>Where a title goes until the user picks otherwise (Settings › Panel › Card titles): the start of the row, the owner's default.</summary>
    public const TitlePlace DefaultPlace = TitlePlace.Start;

    /// <summary>
    /// Makes a title out of what the user typed: one line (line breaks and tabs become spaces, runs of white space one space),
    /// trimmed, without control characters or explicit direction controls, at most <see cref="MaxLength"/> text elements.
    /// </summary>
    /// <remarks>
    /// The direction controls (U+202A–U+202E, U+2066–U+2069) go because the panel isolates a title itself when it draws it in
    /// the card's row (<see cref="Presentation.CardCaption"/>); one typed or pasted into the title could otherwise reach past
    /// it and turn the rest of the row around. The marks U+200E and U+200F stay: they are letters' direction hints, contained
    /// by that isolate. A cut never splits a text element (a surrogate pair, a letter with its accents, a joined emoji).
    /// </remarks>
    /// <param name="text">What was typed or stored; may be <see langword="null"/>.</param>
    /// <returns>The title, or <see langword="null"/> when nothing is left (a blank title is no title).</returns>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var line = new StringBuilder(Math.Min(text.Length, MaxLength * 4));
        bool pendingSpace = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                // A control character is never kept; one between words (a pasted "a\u0007b") must not glue them together.
                pendingSpace = line.Length > 0;
                continue;
            }

            if (IsDirectionControl(rune.Value))
            {
                continue;
            }

            if (pendingSpace)
            {
                line.Append(' ');
                pendingSpace = false;
            }

            line.Append(rune.ToString());
        }

        if (line.Length == 0)
        {
            return null;
        }

        var normalized = line.ToString();
        var elements = new StringInfo(normalized);
        return elements.LengthInTextElements > MaxLength ? elements.SubstringByTextElements(0, MaxLength).TrimEnd() : normalized;
    }

    /// <summary>The place's name as the settings file stores it (<see cref="Settings.AppSettings.CardTitlePlace"/>).</summary>
    /// <param name="place">The place.</param>
    /// <returns>"Start", "End" or "SecondLine".</returns>
    public static string PlaceName(TitlePlace place) => (Enum.IsDefined(place) ? place : DefaultPlace).ToString();

    /// <summary>
    /// Reads a place's name from the settings file: a <see cref="TitlePlace"/> member's name, ignoring case and surrounding
    /// spaces. Names only, compared one by one: <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> would also take
    /// numbers and comma-separated lists, which this app never writes.
    /// </summary>
    /// <param name="name">The stored name; may be <see langword="null"/> or anything a hand-edited file holds.</param>
    /// <returns>The place, or <see cref="DefaultPlace"/> for a blank or unknown name (never an exception).</returns>
    public static TitlePlace ParsePlace(string? name)
    {
        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            foreach (var place in Enum.GetValues<TitlePlace>())
            {
                if (string.Equals(place.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return place;
                }
            }
        }

        return DefaultPlace;
    }

    /// <summary>Reads a place from its number in the store (<c>clips.title_place</c>).</summary>
    /// <param name="stored">The stored number; <see langword="null"/> or a number this version does not know reads as <see cref="DefaultPlace"/>.</param>
    /// <returns>The place.</returns>
    public static TitlePlace PlaceOf(long? stored) => stored switch
    {
        (long)TitlePlace.End => TitlePlace.End,
        (long)TitlePlace.SecondLine => TitlePlace.SecondLine,
        _ => DefaultPlace,
    };

    /// <summary>
    /// A title from the store's columns, or <see langword="null"/> when the card has none: a text that is not a title any more
    /// (a hand-edited database) is normalized as if typed, and one that is blank after that is no title.
    /// </summary>
    /// <param name="text">The stored text (<c>clips.title</c>).</param>
    /// <param name="place">The stored place (<c>clips.title_place</c>).</param>
    /// <param name="hidesSource">The stored flag (<c>clips.title_hides_source</c>); <see langword="null"/> is <see langword="false"/>.</param>
    /// <returns>The title, or <see langword="null"/>.</returns>
    public static CardTitle? FromStore(string? text, long? place, long? hidesSource) =>
        Normalize(text) is { } title ? new CardTitle(title, PlaceOf(place), hidesSource is { } flag && flag != 0) : null;

    /// <summary>Whether a code point is an explicit direction control: an embedding, override, isolate, or their ends.</summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns><see langword="true"/> for U+202A–U+202E and U+2066–U+2069.</returns>
    private static bool IsDirectionControl(int codePoint) => codePoint is >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069;
}
