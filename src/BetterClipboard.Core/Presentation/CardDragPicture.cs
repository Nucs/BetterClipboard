namespace BetterClipboard.Core.Presentation;

/// <summary>
/// How the picture that follows the pointer while cards are dragged is laid out (CLAUDE.md §2.94): the card the drag began on,
/// smaller and cut to a handy size, and the edges of the others behind it. All lengths are device-independent pixels.
/// </summary>
/// <param name="Scale">How much smaller the card is drawn; 1 for a card that fits as it is.</param>
/// <param name="Width">The width of the picture of the card; what does not fit is cut off at its right.</param>
/// <param name="Height">Its height; what does not fit is cut off at its end.</param>
/// <param name="Sheets">How many cards are seen, the front one included: 1 to <see cref="MostSheets"/>. The number beside them tells the rest.</param>
/// <remarks>
/// <b>It hangs below the pointer</b> (<see cref="Below"/>, <see cref="Beside"/>), wherever the card was taken: cards are let go between two words
/// more often than anywhere else, and a card held under the pointer lies over the very line, and over the caret with which the program shows where they
/// will go (CLAUDE.md §2.95).
/// </remarks>
public readonly record struct CardDragPicture(double Scale, double Width, double Height, int Sheets)
{
    /// <summary>
    /// How far the card hangs below the pointer's tip: the line the user aims at stays in sight above it, and the caret in it, also with the tip at the line's upper edge.
    /// </summary>
    public const double Below = 26;

    /// <summary>How far to the right of the pointer's tip it begins: under the arrow, so that the hand still holds it.</summary>
    public const double Beside = 8;

    /// <summary>The widest a card is drawn: about the panel's own width, which is less than most places a card is dropped on.</summary>
    public const double WidestCard = 300;

    /// <summary>The highest a card is drawn: a few lines, enough to tell the card, and the place below it stays in sight.</summary>
    public const double HighestCard = 110;

    /// <summary>The most cards seen, one behind the other: more edges are no longer told apart.</summary>
    public const int MostSheets = 3;

    /// <summary>The smallest a card is drawn: below it its words cannot be read, so a wider card is cut off instead.</summary>
    public const double SmallestScale = 0.75;

    /// <summary>Lays the picture out.</summary>
    /// <param name="cardWidth">The card's width in the list.</param>
    /// <param name="cardHeight">The card's height in the list.</param>
    /// <param name="cards">How many cards are dragged; fewer than one count as one.</param>
    /// <returns>
    /// The layout; everything 0 but the scale for a card without a size (its row left the list): there is nothing to draw then.
    /// </returns>
    public static CardDragPicture Of(double cardWidth, double cardHeight, int cards)
    {
        // Written so that a size that is no number (never laid out) ends here too.
        if (!(cardWidth > 0) || !(cardHeight > 0))
        {
            return new CardDragPicture(1, 0, 0, 0);
        }

        double scale = Math.Clamp(WidestCard / cardWidth, SmallestScale, 1);
        double width = Math.Min(cardWidth * scale, WidestCard);
        double height = Math.Min(cardHeight * scale, HighestCard);
        return new CardDragPicture(scale, width, height, Math.Clamp(cards, 1, MostSheets));
    }
}
