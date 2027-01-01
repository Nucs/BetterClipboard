using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>What a card has to show right now, before the user's choice of places is applied (<see cref="CardLayout.For"/>).</summary>
/// <param name="Kind">The entry's kind: it decides which content the card can show.</param>
/// <param name="HasDraft">Whether an edit of the card was left unsaved.</param>
/// <param name="HasGroups">Whether the card is in a group whose icon is known.</param>
/// <param name="IsPinned">Whether the card is pinned.</param>
/// <param name="IsCutOff">Whether the card shows less than its whole text: only then does it have a dotted line and an eye.</param>
public readonly record struct CardFacts(ClipKind Kind, bool HasDraft, bool HasGroups, bool IsPinned, bool IsCutOff);

/// <summary>Which of a card's lines hold words, as the layout needs to know them (<see cref="Of"/>).</summary>
/// <param name="Above">Words from the left of the line above the content.</param>
/// <param name="AboveEdge">Words at that line's right edge.</param>
/// <param name="TitleAbove">A title on a line of its own under it.</param>
/// <param name="TitleBelow">A title on a line of its own right under the content.</param>
/// <param name="Below">Words from the left of the line below the content.</param>
/// <param name="BelowEdge">Words at that line's right edge.</param>
public readonly record struct LineFacts(bool Above, bool AboveEdge, bool TitleAbove, bool TitleBelow, bool Below, bool BelowEdge)
{
    /// <summary>Whether the line above the content holds any words.</summary>
    public bool HasAbove => Above || AboveEdge;

    /// <summary>Whether the line below the content holds any words.</summary>
    public bool HasBelow => Below || BelowEdge;

    /// <summary>The facts of composed lines.</summary>
    /// <param name="lines">The lines (<see cref="CardCaption.Compose(CardTitle?, IReadOnlyList{CaptionPiece}, CardArrangement, bool)"/>).</param>
    /// <returns>Which of them hold words.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lines"/> is <see langword="null"/>.</exception>
    public static LineFacts Of(CardLines lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return new(
            lines.Above.HasLeft, lines.Above.Edge.Length > 0, lines.Above.SecondLine.Length > 0,
            lines.Below.SecondLine.Length > 0, lines.Below.HasLeft, lines.Below.Edge.Length > 0);
    }
}

/// <summary>Where one of a card's icons stands: the type icon, the unsaved-edit mark, the group icons, the pin.</summary>
public enum CardSpot
{
    /// <summary>Not on the card: hidden, or nothing to show (a card that is not pinned). The default.</summary>
    None,

    /// <summary>On the line above the content: the type icon at its start, the marks at its end.</summary>
    AboveLine,

    /// <summary>On the line below the content.</summary>
    BelowLine,

    /// <summary>To the left of the content, at its first line (the type icon only).</summary>
    LeftOfContent,

    /// <summary>To the right of the content, at its first line.</summary>
    RightOfContent,
}

/// <summary>One of a card's icons: where it stands, and whether it is there yet.</summary>
/// <param name="Spot">Where it stands; <see cref="CardSpot.None"/> takes no room.</param>
/// <param name="Waits">
/// Whether it waits for the user to come to the card (<see cref="CardPlace.OnHover"/>): invisible, but its room is kept, so that
/// no text wraps anew and no icon beside it moves when it comes.
/// </param>
public readonly record struct CardIcon(CardSpot Spot, bool Waits)
{
    /// <summary>Whether it is drawn.</summary>
    public bool Shows => Spot != CardSpot.None && !Waits;
}

/// <summary>
/// What a card draws and where (CLAUDE.md §2.87): each element of the card template shown or not, and where the icons stand.
/// Worked out from the card's facts and the user's places (<see cref="For"/>); <see cref="CardGeometry"/> turns it into
/// rectangles, and the app only draws those.
/// </summary>
/// <remarks>
/// <para>
/// <b>A card is never blank.</b> Any combination of parts can be hidden, but a card with no words at rest and no content would be
/// an empty box nobody could choose from: such a card shows its content after all. The type icon and the marks do not count as
/// something to know a card by, so a pinned card is never just a pin; nor do words that wait for the mouse.
/// </para>
/// <para>
/// <b>No line for icons alone</b> (the owner's choice of 2026-12-22, "Beside the content", from the panel drawn both ways): an
/// icon whose line has no words stands beside the content, the type icon on its left and the marks on its right, so one-line
/// cards stay one line high. A card without content has words on one of its lines, and the icons go there.
/// </para>
/// <para>
/// <b>Under the mouse nothing that shows at rest moves.</b> What waits for the mouse (<see cref="CardPlace.OnHover"/>) joins the
/// line <see cref="CardCaption"/> gives its words; an icon that finds no words there comes up at the right of the content, the
/// type icon too, since to the left it would push the text aside. The room of a mark that will come is kept
/// (<see cref="CardIcon.Waits"/>), so the marks beside it do not move either. All others stay exactly where they stand, even
/// when the mouse brings words to a line that had none. Only the words of a line that others join make room for them, and for a
/// type icon that starts it.
/// </para>
/// <para>
/// <b>As shipped nothing moved:</b> with every part above and shown, each element stands where the template put it before parts
/// could be hidden or placed.
/// </para>
/// </remarks>
public readonly record struct CardLayout
{
    /// <summary>The type icon.</summary>
    public CardIcon TypeIcon { get; private init; }

    /// <summary>The unsaved-edit mark.</summary>
    public CardIcon UnsavedEdit { get; private init; }

    /// <summary>The group icons.</summary>
    public CardIcon Groups { get; private init; }

    /// <summary>The pin.</summary>
    public CardIcon Pin { get; private init; }

    /// <summary>Which lines of words show.</summary>
    public LineFacts Lines { get; private init; }

    /// <summary>The side of the line above the content; <see cref="LineSide.Left"/> while the card has none.</summary>
    public LineSide AboveSide { get; private init; }

    /// <summary>The side of the line below the content; <see cref="LineSide.Left"/> while the card has none.</summary>
    public LineSide BelowSide { get; private init; }

    /// <summary>The text shows.</summary>
    public bool Text { get; private init; }

    /// <summary>The "⋯" line under the text shows.</summary>
    public bool MoreLine { get; private init; }

    /// <summary>The eye on the text shows.</summary>
    public bool TextEye { get; private init; }

    /// <summary>The picture shows.</summary>
    public bool Picture { get; private init; }

    /// <summary>The eye on the picture shows.</summary>
    public bool PictureEye { get; private init; }

    /// <summary>The color's round sample shows.</summary>
    public bool Color { get; private init; }

    /// <summary>The color's code shows.</summary>
    public bool ColorCode { get; private init; }

    /// <summary>Whether the card shows any of what was copied.</summary>
    public bool HasContent => Text || Picture || Color || ColorCode;

    /// <summary>Whether the card shows a color: its icons then stand in the middle of the content, whose sample is twice a line high.</summary>
    public bool HasColor => Color || ColorCode;

    /// <summary>
    /// Works out what a card draws (see the type's remarks).
    /// </summary>
    /// <param name="facts">What the card has to show.</param>
    /// <param name="arrangement">The user's places.</param>
    /// <param name="rest">The lines the card shows at rest.</param>
    /// <param name="held">The lines it shows while the user is on it; the same when nothing waits for that.</param>
    /// <param name="isHeld">Whether the user is on it now.</param>
    /// <returns>The layout: at rest always with words or content.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arrangement"/> is <see langword="null"/>.</exception>
    public static CardLayout For(CardFacts facts, CardArrangement arrangement, LineFacts rest, LineFacts held, bool isHeld)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var places = arrangement.Places;
        bool isPicture = facts.Kind == ClipKind.Image;
        bool isColor = facts.Kind == ClipKind.Color;
        bool isText = !isPicture && !isColor;

        bool text = isText && places.ShowsAtRest(CardPart.Text);
        bool picture = isPicture && places.ShowsAtRest(CardPart.Picture);
        bool color = isColor && places.ShowsAtRest(CardPart.Color);
        bool code = isColor && places.ShowsAtRest(CardPart.ColorCode);
        if (!text && !picture && !color && !code && !rest.HasAbove && !rest.HasBelow)
        {
            // Nothing left to know the card by at rest: its content shows, whole (a color with its code), whatever is hidden.
            (text, picture, color, code) = (isText, isPicture, isColor, isColor);
        }

        bool content = text || picture || color || code;
        var lines = isHeld ? held : rest;
        return new CardLayout
        {
            TypeIcon = Icon(CardPart.TypeIcon, there: true),
            UnsavedEdit = Icon(CardPart.UnsavedEdit, facts.HasDraft),
            Groups = Icon(CardPart.Groups, facts.HasGroups),
            Pin = Icon(CardPart.Pin, facts.IsPinned),
            Lines = lines,

            // Only for a line that is there: two cards that look alike are one layout, whatever their other line would do.
            AboveSide = lines.HasAbove ? arrangement.AboveSide : LineSide.Left,
            BelowSide = lines.HasBelow ? arrangement.BelowSide : LineSide.Left,
            Text = text,

            // Both belong to a text on the card: with the text hidden there is nothing they would continue.
            MoreLine = text && facts.IsCutOff && places.ShowsAtRest(CardPart.MoreLine),
            TextEye = text && facts.IsCutOff && ShowsNow(CardPart.TextEye),
            Picture = picture,
            PictureEye = picture && ShowsNow(CardPart.PictureEye),
            Color = color,
            ColorCode = code,
        };

        // An eye lies over the content, so one that waits for the mouse needs no room.
        bool ShowsNow(CardPart part) => places.ShowsAtRest(part) || (isHeld && places.Of(part) == CardPlace.OnHover);

        CardIcon Icon(CardPart part, bool there) => (there ? places.Of(part) : CardPlace.Hidden) switch
        {
            CardPlace.Hidden => default,
            CardPlace.OnHover => Waiting(part),
            var place => new CardIcon(AtRest(part, place), Waits: false),
        };

        // By the lines at rest, also under the mouse: what shows stays where it is when the mouse brings words to a line.
        CardSpot AtRest(CardPart part, CardPlace place) => (place == CardPlace.Below ? rest.HasBelow : rest.HasAbove, content) switch
        {
            (true, _) => place == CardPlace.Below ? CardSpot.BelowLine : CardSpot.AboveLine,
            (false, true) => part == CardPart.TypeIcon ? CardSpot.LeftOfContent : CardSpot.RightOfContent,
            _ => place == CardPlace.Below ? CardSpot.AboveLine : CardSpot.BelowLine, // no content: the other line has the words
        };

        // On the line the waiting words join, when words are there; else beside the content. Until the user comes its room is kept,
        // but for a line that comes with it, and for the type icon at the start of a line, whose words would stand indented for
        // no visible reason: they make room when it comes, as they do for a word.
        CardIcon Waiting(CardPart part)
        {
            bool below = rest.HasBelow || !rest.HasAbove;
            if (!(below ? held.HasBelow : held.HasAbove))
            {
                return new CardIcon(CardSpot.RightOfContent, Waits: !isHeld);
            }

            bool hasRoom = (below ? rest.HasBelow : rest.HasAbove) && part != CardPart.TypeIcon;
            return isHeld || hasRoom ? new CardIcon(below ? CardSpot.BelowLine : CardSpot.AboveLine, Waits: !isHeld) : default;
        }
    }
}
