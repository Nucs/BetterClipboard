using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One of a card's lines of words, split around its title so the title can be drawn bold (runs of one text block in the app),
/// the title of the line beside it (CLAUDE.md §2.73), and the words at the line's right edge (§2.87).
/// </summary>
/// <param name="Before">The row's text before the title (all of it for a card without a title in the row).</param>
/// <param name="Title">The title, isolated with U+2068 … U+2069 so its own direction stays inside it; empty when the row has none.</param>
/// <param name="After">The row's text after the title.</param>
/// <param name="SecondLine">
/// The title shown on a line of its own between this row and the content (under the row above the content, over the row below
/// it), or empty.
/// </param>
/// <param name="Edge">The words at the card's right edge (<see cref="LineSide.Split"/>: the time and the edit's), or empty.</param>
public sealed record CaptionLine(string Before, string Title, string After, string SecondLine, string Edge = "")
{
    /// <summary>A row with no text at all.</summary>
    public static CaptionLine Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>Whether the row shows anything: a card whose row is empty needs no line for it (<see cref="CardLayout"/>).</summary>
    public bool HasWords => HasLeft || Edge.Length > 0;

    /// <summary>Whether anything stands before the words at the right edge.</summary>
    public bool HasLeft => Before.Length > 0 || Title.Length > 0 || After.Length > 0;

    /// <summary>The whole row as one text (its title included, isolate marks and all): what a text-only view shows.</summary>
    public string Text => Edge.Length == 0 ? Before + Title + After : HasLeft ? Before + Title + After + CardCaption.Separator + Edge : Edge;

    /// <summary>A row of plain text: no title anywhere.</summary>
    /// <param name="text">The row's text.</param>
    /// <returns>The row.</returns>
    public static CaptionLine Plain(string text) => new(text ?? string.Empty, string.Empty, string.Empty, string.Empty);
}

/// <summary>A card's words: the line above its content and the line below it, either of them possibly empty (CLAUDE.md §2.87).</summary>
/// <param name="Above">The line above the content.</param>
/// <param name="Below">The line below the content.</param>
public sealed record CardLines(CaptionLine Above, CaptionLine Below)
{
    /// <summary>A card without any words.</summary>
    public static CardLines None { get; } = new(CaptionLine.Empty, CaptionLine.Empty);

    /// <summary>Whether the card has any words: the ones about the copy, or the user's title.</summary>
    public bool HasWords => Above.HasWords || Below.HasWords;
}

/// <summary>
/// One piece of a card's lines, with the part of a card it is, so Settings › Panel › What cards show can place it or leave it
/// out (CLAUDE.md §2.87).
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

    /// <summary>Whether the piece is a time: a split line puts it at the card's right edge (<see cref="LineSide.Split"/>).</summary>
    public bool IsTime => Part is CardPart.Time or CardPart.Edited;
}

/// <summary>
/// Composes a card's lines of words with the title the user gave it (CLAUDE.md §2.73, §2.87): the pieces on the line their part
/// stands on, in the user's order, with the title at the start of a line, at its end, or on a line of its own, and with the app
/// the content came from or instead of it.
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
/// <para>
/// <b>What waits for the mouse</b> (<see cref="CardPlace.OnHover"/>) shows inside the card, as the owner asked, on the card the
/// user is on: it joins the line below the content when the card has one, else the line above, else it makes a line below. A
/// card then only ever grows at its end, and every line it shows at rest stays where it is, under a mouse that has just come to
/// read it. That is why a waiting title whose place is above the content joins a line instead of opening one there, and why a
/// title that had taken an empty row for itself keeps it when words join.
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
    /// Composes a card's lines from typed pieces as Settings arranges them (CLAUDE.md §2.87), in the interface language
    /// (<see cref="UiText.Current"/>).
    /// </summary>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="pieces">The pieces, in the order they ship in (<see cref="CaptionPieces"/>).</param>
    /// <param name="arrangement">Where parts stand; <see cref="CardArrangement.AsShipped"/> for the whole first line.</param>
    /// <param name="held">Whether the user is on the card (the mouse, or the arrow keys): what waits for that shows too.</param>
    /// <returns>The lines, each split around its title; empty ones when nothing shows there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pieces"/> or <paramref name="arrangement"/> is <see langword="null"/>.</exception>
    public static CardLines Compose(CardTitle? title, IReadOnlyList<CaptionPiece> pieces, CardArrangement arrangement, bool held = false) =>
        Compose(title, pieces, arrangement, held, UiText.Current);

    /// <summary>
    /// Composes a card's lines from typed pieces as Settings arranges them, in a given language (the tests' route).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A hidden title counts as none, so one that shows instead of the app lets the app back in: hiding titles must never cost
    /// a card the words it would have without one. A title that waits for the mouse never takes the app away either: the word
    /// would vanish from under it.
    /// </para>
    /// <para>
    /// A title meant for a line of its own takes the row itself when nothing else is left there: it would otherwise stand beside
    /// an empty line that holds only icons.
    /// </para>
    /// </remarks>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="pieces">The pieces, in the order they ship in (<see cref="CaptionPieces"/>).</param>
    /// <param name="arrangement">Where parts stand.</param>
    /// <param name="held">Whether the user is on the card.</param>
    /// <param name="language">The language whose direction the rows take.</param>
    /// <returns>The lines, each split around its title; empty ones when nothing shows there.</returns>
    /// <exception cref="ArgumentNullException">An argument but <paramref name="title"/> is <see langword="null"/>.</exception>
    public static CardLines Compose(CardTitle? title, IReadOnlyList<CaptionPiece> pieces, CardArrangement arrangement, bool held, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(arrangement);
        ArgumentNullException.ThrowIfNull(language);

        // A title that normalizes to nothing (never stored, but a caller may pass one) is no title.
        var places = arrangement.Places;
        var text = title is null ? null : CardTitles.Normalize(title.Text);
        var spot = title?.Place ?? arrangement.TitlePlace;
        bool shows = text is not null && places.ShowsAtRest(CardPart.Title);
        bool withoutSource = shows && title!.HidesSource;
        var ordered = ReferenceEquals(arrangement.Order, CardWordOrder.AsShipped) ? pieces : pieces.OrderBy(piece => arrangement.Order.RankOf(piece.Part)).ToArray();

        var rest = Lines(shows ? text : null, spot, joins: null);
        if (!held || !places.AnyOnHover)
        {
            return rest;
        }

        bool comes = text is not null && places.Of(CardPart.Title) == CardPlace.OnHover;
        if (comes)
        {
            spot = SpotOfWaitingTitle(spot, rest);
        }
        else if (spot == TitlePlace.SecondLine && rest.Above.SecondLine.Length == 0)
        {
            spot = TitlePlace.Start; // it has the row to itself at rest, and keeps it: the words join it there
        }
        else if (spot == TitlePlace.BelowOwnLine && rest.Below.SecondLine.Length == 0)
        {
            spot = TitlePlace.BelowStart;
        }

        return Lines(shows || comes ? text : null, spot, JoinedLine(rest));

        // Both lines: the pieces where their part stands, those that wait for the mouse on the line they join (none at rest).
        CardLines Lines(string? shownTitle, TitlePlace at, CardPlace? joins)
        {
            // Hidden, or waiting on a card at rest, no time shows anywhere on the card: an edit's own goes too.
            bool times = places.Of(CardPart.Time) switch { CardPlace.Hidden => false, CardPlace.OnHover => joins is not null, _ => true };
            var above = new List<CaptionPiece>(ordered.Count);
            var below = new List<CaptionPiece>(ordered.Count);
            foreach (var piece in ordered)
            {
                CardPlace? place = places.Of(piece.Part) is var stands && stands == CardPlace.OnHover ? joins : stands;
                if (place is not (CardPlace.Above or CardPlace.Below) || (withoutSource && piece.IsSource))
                {
                    continue;
                }

                var said = times ? piece.Text : piece.TextWithoutTime ?? piece.Text;
                if (!string.IsNullOrEmpty(said))
                {
                    (place == CardPlace.Below ? below : above).Add(piece with { Text = said });
                }
            }

            bool titleBelow = CardTitles.IsBelow(at);
            return new CardLines(
                Row(above, titleBelow ? null : shownTitle, at, arrangement.AboveSide, language),
                Row(below, titleBelow ? shownTitle : null, CardTitles.OnSide(at, below: false), arrangement.BelowSide, language));
        }
    }

    /// <summary>
    /// The line that what waits for the mouse joins: the one below the content when the card has one, else the one above, else a
    /// new one below (<see cref="CardCaption"/>'s remarks).
    /// </summary>
    /// <param name="rest">The card's lines at rest.</param>
    /// <returns><see cref="CardPlace.Below"/> or <see cref="CardPlace.Above"/>.</returns>
    internal static CardPlace JoinedLine(CardLines rest) => rest.Below.HasWords || !rest.Above.HasWords ? CardPlace.Below : CardPlace.Above;

    /// <summary>
    /// The whole first line as one text, whatever the panel's choices are: what the text viewer's header says of a card.
    /// </summary>
    /// <remarks>
    /// The header is one line, so a title counts by its place on a line, not by its side: one at the start of the line below the
    /// content opens it like one above. A title with a line of its own is not in it, as it never was.
    /// </remarks>
    /// <param name="title">The card's title, or <see langword="null"/>.</param>
    /// <param name="pieces">The pieces, in the order they ship in.</param>
    /// <returns>The line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pieces"/> is <see langword="null"/>.</exception>
    public static string WholeLine(CardTitle? title, IReadOnlyList<CaptionPiece> pieces) =>
        Compose(title is { Place: { } place } ? title with { Place = CardTitles.OnSide(place, below: false) } : title, pieces, CardArrangement.AsShipped).Above.Text;

    /// <summary>
    /// Composes a card's first row in a given language (the tests' route): see the class remarks.
    /// </summary>
    /// <param name="title">The card's title, or <see langword="null"/>. A place below the content counts as its twin above: this is one row.</param>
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
        return Join(parts, text, CardTitles.OnSide(title?.Place ?? CardTitles.DefaultPlace, below: false), string.Empty, language);
    }

    /// <summary>
    /// Where a title that waits for the mouse shows once it comes: at its own place, but never where it would push down a line
    /// the card shows at rest.
    /// </summary>
    /// <param name="spot">The title's place.</param>
    /// <param name="rest">The card's lines at rest.</param>
    /// <returns>
    /// Above the content only on a line that is there; without one, on the line the card gets below. A line of its own below the
    /// content only while there is none it would push down.
    /// </returns>
    private static TitlePlace SpotOfWaitingTitle(TitlePlace spot, CardLines rest)
    {
        if (!CardTitles.IsBelow(spot))
        {
            var onLine = spot == TitlePlace.End ? TitlePlace.End : TitlePlace.Start;
            return rest.Above.HasWords ? onLine : CardTitles.OnSide(onLine, below: true);
        }

        return spot == TitlePlace.BelowOwnLine && rest.Below.HasWords ? TitlePlace.BelowStart : spot;
    }

    /// <summary>One of the two lines from the pieces that stand on it.</summary>
    /// <param name="words">The pieces, in order, their texts as they are shown.</param>
    /// <param name="title">The title, normalized, when it is on this side of the content; else <see langword="null"/>.</param>
    /// <param name="at">Where on this side, as a place above the content.</param>
    /// <param name="side">The line's side: a split one gives its times to the right edge.</param>
    /// <param name="language">The language whose direction the row takes.</param>
    /// <returns>The line; <see cref="CaptionLine.Empty"/> without words and without a title.</returns>
    private static CaptionLine Row(List<CaptionPiece> words, string? title, TitlePlace at, LineSide side, UiLanguage language)
    {
        if (words.Count == 0 && title is null)
        {
            return CaptionLine.Empty;
        }

        bool split = side == LineSide.Split;
        var edge = split ? UiText.JoinLine(Separator, words.Where(word => word.IsTime).Select(word => word.Text), language) : string.Empty;
        return Join(
            words.Where(word => !split || !word.IsTime).Select(word => word.Text).ToList(),
            title,
            at == TitlePlace.SecondLine && words.Count == 0 ? TitlePlace.Start : at,
            edge,
            language);
    }

    /// <summary>Joins a row's texts and puts the title among them, or beside them on a line of its own.</summary>
    /// <param name="parts">The texts, in order, none of them empty; the title is added to them.</param>
    /// <param name="title">The title, normalized, or <see langword="null"/>.</param>
    /// <param name="at">Where the title goes: the start, the end, or a line of its own.</param>
    /// <param name="edge">What stands at the right edge, joined already.</param>
    /// <param name="language">The language whose direction the row takes.</param>
    /// <returns>The row.</returns>
    private static CaptionLine Join(List<string> parts, string? title, TitlePlace at, string edge, UiLanguage language)
    {
        if (title is null)
        {
            return CaptionLine.Plain(UiText.JoinLine(Separator, parts, language)) with { Edge = edge };
        }

        if (at == TitlePlace.SecondLine)
        {
            // Its own text block reads the title's direction from its first letter (TextReadingOrder), so it needs no isolate.
            return new CaptionLine(UiText.JoinLine(Separator, parts, language), string.Empty, string.Empty, title, edge);
        }

        bool atStart = at != TitlePlace.End;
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
        int where = atStart ? line.IndexOf(Slot, StringComparison.Ordinal) : line.LastIndexOf(Slot, StringComparison.Ordinal);
        return new CaptionLine(line[..where], FirstStrongIsolate + title + PopDirectionalIsolate, line[(where + Slot.Length)..], string.Empty, edge);
    }
}
