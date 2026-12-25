namespace BetterClipboard.Core.Presentation;

/// <summary>
/// How the picture that follows the pointer while cards are dragged is laid out (CLAUDE.md §2.94): the card the drag began on,
/// smaller and cut to a handy size, and the edges of the others behind it. All lengths are device-independent pixels.
/// </summary>
/// <param name="Scale">How much smaller the card is drawn; 1 for a card that fits as it is.</param>
/// <param name="Width">The width of the picture of the card; what does not fit is cut off at its right.</param>
/// <param name="Height">Its height; what does not fit is cut off at its end.</param>
/// <param name="Sheets">How many cards are seen, the front one included: 1 to <see cref="MostSheets"/>. The number beside them tells the rest.</param>
/// <param name="PointerX">Where the pointer holds the picture of the card, from its left.</param>
/// <param name="PointerY">Where the pointer holds the picture of the card, from its top.</param>
public readonly record struct CardDragPicture(double Scale, double Width, double Height, int Sheets, double PointerX, double PointerY)
{
    /// <summary>The widest a card is drawn: about the panel's own width, which is less than most places a card is dropped on.</summary>
    public const double WidestCard = 300;

    /// <summary>The highest a card is drawn: a few lines, enough to tell the card, and the place below it stays in sight.</summary>
    public const double HighestCard = 110;

    /// <summary>The most cards seen, one behind the other: more edges are no longer told apart.</summary>
    public const int MostSheets = 3;

    /// <summary>The smallest a card is drawn: below it its words cannot be read, so a wider card is cut off instead.</summary>
    public const double SmallestScale = 0.75;

    /// <summary>How far inside the picture the pointer stays, so that it always holds it by something.</summary>
    public const double Rim = 10;

    /// <summary>Lays the picture out.</summary>
    /// <param name="cardWidth">The card's width in the list.</param>
    /// <param name="cardHeight">The card's height in the list.</param>
    /// <param name="x">Where the user took the card, from its left.</param>
    /// <param name="y">Where the user took the card, from its top.</param>
    /// <param name="cards">How many cards are dragged; fewer than one count as one.</param>
    /// <returns>
    /// The layout; everything 0 but the scale for a card without a size (its row left the list): there is nothing to draw then.
    /// </returns>
    public static CardDragPicture Of(double cardWidth, double cardHeight, double x, double y, int cards)
    {
        // Written so that a size that is no number (never laid out) ends here too.
        if (!(cardWidth > 0) || !(cardHeight > 0))
        {
            return new CardDragPicture(1, 0, 0, 0, 0, 0);
        }

        double scale = Math.Clamp(WidestCard / cardWidth, SmallestScale, 1);
        double width = Math.Min(cardWidth * scale, WidestCard);
        double height = Math.Min(cardHeight * scale, HighestCard);
        return new CardDragPicture(scale, width, height, Math.Clamp(cards, 1, MostSheets), Hold(x * scale, width), Hold(y * scale, height));
    }

    /// <summary>Keeps the pointer on the picture: where it took the card, but never on a part that is cut off or at the very edge.</summary>
    /// <param name="at">Where it took the card.</param>
    /// <param name="length">The picture's length in that direction.</param>
    /// <returns>A place inside the picture; its middle when it is smaller than two rims.</returns>
    private static double Hold(double at, double length) => length <= 2 * Rim || double.IsNaN(at) ? length / 2 : Math.Clamp(at, Rim, length - Rim);
}
