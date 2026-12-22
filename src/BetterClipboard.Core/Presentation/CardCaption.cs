using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// A card's first row, split around its title so the title can be drawn bold (runs of one text block in the app), and the
/// title of its second line (CLAUDE.md §2.73).
/// </summary>
/// <param name="Before">The row's text before the title (all of it for a card without a title in the row).</param>
/// <param name="Title">The title, isolated with U+2068 … U+2069 so its own direction stays inside it; empty when the row has none.</param>
/// <param name="After">The row's text after the title.</param>
/// <param name="SecondLine">The title shown on a line of its own under the row, or empty.</param>
public sealed record CaptionLine(string Before, string Title, string After, string SecondLine)
{
    /// <summary>A row with no text at all.</summary>
    public static CaptionLine Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>Whether the row shows anything: a card whose row is empty needs no line for it (<see cref="CardLayout"/>).</summary>
    public bool HasWords => Before.Length > 0 || Title.Length > 0 || After.Length > 0;

    /// <summary>The whole row as one text (its title included, isolate marks and all): what a text-only view shows.</summary>
    public string Text => Before + Title + After;

    /// <summary>A row of plain text: no title anywhere.</summary>
    /// <param name="text">The row's text.</param>
    /// <returns>The row.</returns>
    public static CaptionLine Plain(string text) => new(text ?? string.Empty, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// One piece of a card's first line, with the part of a card it is, so Settings › Panel › What cards show can leave it out
/// (CLAUDE.md §2.87).
/// </summary>
/// <param name="Part">
/// The part: <see cref="CardPart.App"/> and <see cref="CardPart.Document"/> say where the copy came from, which a title may show
/// instead of; <see cref="CardPart.Time"/>, <see cref="CardPart.Edited"/> and <see cref="CardPart.Details"/> are the rest.
/// </param>
/// <param name="Text">The piece's words, in the interface language; a blank one is skipped.</param>
/// <param name="TextWithoutTime">
/// What the piece says while the card shows no times, for a piece that carries a time of its own ("edited 5 min ago" becomes
/// "edited"); <see langword="null"/> when its words hold none.
/// </param>
public readonly record struct CaptionPiece(CardPart Part, string Text, string? TextWithoutTime = null)
{
    /// <summary>Whether the piece says where the copy came from: a title that shows instead of the app leaves it out.</summary>
    public bool IsSource => Part is CardPart.App or CardPart.Document;
}

/// <summary>
/// Composes a card's first row with the title the user gave it (CLAUDE.md §2.73): at its start, at its end, or on a line of
/// its own, and with the app the content came from or instead of it.
/// </summary>
/// <remarks>
/// <para>
/// <b>One line, one direction.</b> The pieces are joined the way every caption is (<see cref="UiText.JoinLine(string,
/// IEnumerable{string}, UiLanguage)"/>), with the title as one of them, so in a right-to-left language the whole row —
/// title included — reads from the right, and the title's "start" is the reader's start. A slot character stands in for the
/// title while the row is joined, and the row is cut there; the title itself goes in isolated (U+2068 … U+2069), so a
/// title in another direction than the row (a Hebrew title in an English panel) reads in its own and pushes nothing else
/// around. The parts are drawn as runs of one text block, which lays the bidirectional text out as a whole.
/// </para>
/// <para>
/// <b>"End follows the caption"</b> (the owner's choice, 2026-11-27): the title comes right after the last piece, in the same
/// line of text, and a long row is cut with … at its end like any caption.
/// </para>
/// </remarks>
public static class CardCaption
{
    /// <summary>What goes between the pieces of a card's first row.</summary>
    public const string Separator = " · ";

    /// <summary>First strong isolate: opens the title's isolate.</summary>
    private const char FirstStrongIsolate = '\u2068';

    /// <summary>Pop directional isolate: closes it.</summary>
    private const char PopDirectionalIsolate = '\u2069';

    /// <summary>
    /// Stands in for the title while the row is joined. A private-use character: no piece BetterClipboard words has one, and
    /// the title's own text is not in the row yet when it is looked for.
    /// </summary>
    private const string Slot = "\uE000";

    /// <summary>
    /// Composes a card's first row in the interface language (<see cref="UiText.Current"/>).
    /// </summary>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="sourceParts">The pieces that say where the content came from: the app, the document inside it.</param>
    /// <param name="otherParts">The rest, in order: the time, the edit, the kind's details.</param>
    /// <returns>The row, split around its title, and the second line's title.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sourceParts"/> or <paramref name="otherParts"/> is <see langword="null"/>.</exception>
    public static CaptionLine Compose(CardTitle? title, IReadOnlyList<string> sourceParts, IReadOnlyList<string> otherParts) =>
        Compose(title, sourceParts, otherParts, UiText.Current);

    /// <summary>
    /// Composes a card's first row from typed pieces, without the parts the user hides (CLAUDE.md §2.87), in the interface
    /// language (<see cref="UiText.Current"/>).
    /// </summary>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="pieces">The row's pieces in order (<see cref="CaptionPieces"/>).</param>
    /// <param name="parts">The parts cards show; <see cref="CardPartSet.Everything"/> for the whole row.</param>
    /// <returns>The row, split around its title, and the second line's title; empty when nothing of it shows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pieces"/> is <see langword="null"/>.</exception>
    public static CaptionLine Compose(CardTitle? title, IReadOnlyList<CaptionPiece> pieces, CardPartSet parts) =>
        Compose(title, pieces, parts, UiText.Current);

    /// <summary>
    /// Composes a card's first row from typed pieces, without the parts the user hides, in a given language (the tests' route).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A hidden title counts as none, so one that shows instead of the app lets the app back in: hiding titles must never cost
    /// a card the words it would have without one.
    /// </para>
    /// <para>
    /// A title meant for a line of its own under the first row takes the row itself when nothing else is left there: it would
    /// otherwise stand under an empty line that holds only icons.
    /// </para>
    /// </remarks>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="pieces">The row's pieces in order (<see cref="CaptionPieces"/>).</param>
    /// <param name="parts">The parts cards show; <see cref="CardPartSet.Everything"/> for the whole row.</param>
    /// <param name="language">The language whose direction the row takes.</param>
    /// <returns>The row, split around its title, and the second line's title; empty when nothing of it shows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pieces"/> or <paramref name="language"/> is <see langword="null"/>.</exception>
    public static CaptionLine Compose(CardTitle? title, IReadOnlyList<CaptionPiece> pieces, CardPartSet parts, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        bool times = parts.Shows(CardPart.Time);
        var source = new List<string>(2);
        var others = new List<string>(4);
        foreach (var piece in pieces)
        {
            if (parts.Shows(piece.Part))
            {
                string text = times ? piece.Text : piece.TextWithoutTime ?? piece.Text;
                if (!string.IsNullOrEmpty(text))
                {
                    (piece.IsSource ? source : others).Add(text);
                }
            }
        }

        var shown = parts.Shows(CardPart.Title) ? title : null;
        if (shown is { Place: TitlePlace.SecondLine } && others.Count == 0 && (shown.HidesSource || source.Count == 0))
        {
            shown = shown with { Place = TitlePlace.Start };
        }

        return Compose(shown, source, others, language);
    }

    /// <summary>
    /// Composes a card's first row in a given language (the tests' route): see the class remarks.
    /// </summary>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="sourceParts">The pieces that say where the content came from: the app, the document inside it. Left out when the title shows instead of them.</param>
    /// <param name="otherParts">The rest, in order: the time, the edit, the kind's details.</param>
    /// <param name="language">The language whose direction the row takes.</param>
    /// <returns>The row, split around its title, and the second line's title.</returns>
    /// <exception cref="ArgumentNullException">An argument but <paramref name="title"/> is <see langword="null"/>.</exception>
    public static CaptionLine Compose(CardTitle? title, IReadOnlyList<string> sourceParts, IReadOnlyList<string> otherParts, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(sourceParts);
        ArgumentNullException.ThrowIfNull(otherParts);
        ArgumentNullException.ThrowIfNull(language);

        // A title that normalizes to nothing (never stored, but a caller may pass one) is no title.
        var text = title is null ? null : CardTitles.Normalize(title.Text);
        var parts = new List<string>(sourceParts.Count + otherParts.Count + 1);
        if (text is null || !title!.HidesSource)
        {
            parts.AddRange(sourceParts.Where(p => !string.IsNullOrEmpty(p)));
        }

        parts.AddRange(otherParts.Where(p => !string.IsNullOrEmpty(p)));
        if (text is null)
        {
            return CaptionLine.Plain(UiText.JoinLine(Separator, parts, language));
        }

        if (title!.Place == TitlePlace.SecondLine)
        {
            // Its own text block reads the title's direction from its first letter (TextReadingOrder), so it needs no isolate.
            return new CaptionLine(UiText.JoinLine(Separator, parts, language), string.Empty, string.Empty, text);
        }

        bool atStart = title.Place != TitlePlace.End;
        if (atStart)
        {
            parts.Insert(0, Slot);
        }
        else
        {
            parts.Add(Slot);
        }

        var line = UiText.JoinLine(Separator, parts, language);

        // The slot is the first piece or the last one: only a right-to-left embedding's opening mark comes before it, or its
        // closing mark (and a sign's direction mark) after it, so the first or the last slot character is the title's.
        int at = atStart ? line.IndexOf(Slot, StringComparison.Ordinal) : line.LastIndexOf(Slot, StringComparison.Ordinal);
        return new CaptionLine(line[..at], FirstStrongIsolate + text + PopDirectionalIsolate, line[(at + Slot.Length)..], string.Empty);
    }
}
