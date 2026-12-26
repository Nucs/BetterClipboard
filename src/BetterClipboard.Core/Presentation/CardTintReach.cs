namespace BetterClipboard.Core.Presentation;

/// <summary>
/// How far the tint of a selected card (CLAUDE.md §2.94) reaches past the card's own content on every side, so that it covers the card
/// as WinUI draws it and nothing beside it. In device-independent pixels.
/// </summary>
/// <remarks>
/// <para>
/// The tint lies in the card's panel (<c>CardPanel</c> in the app), and the card is larger than that: WinUI's row fills itself up to
/// <see cref="RowSide"/> and <see cref="RowEnd"/> from its own edge, and the panel stands further in, by the row's padding and border.
/// From the one to the other it is <see cref="Usual"/>, as long as such a length is a whole number of pixels.
/// </para>
/// <para>
/// <b>At 125, 150, 175 or 225 % no fixed number fits,</b> for WinUI puts each of the two on whole pixels by itself: the tint ended a line of
/// pixels before its card, or behind it (measured in the QA of 2026-12-26). Nor does a sum of the row's size and its margins, which
/// has its own rounding. So it is read off the two where they stand (<see cref="Of"/>).
/// </para>
/// </remarks>
/// <param name="Left">Past the panel's left edge.</param>
/// <param name="Top">Past its upper edge.</param>
/// <param name="Right">Past its right edge.</param>
/// <param name="Bottom">Past its lower edge.</param>
public readonly record struct CardTintReach(double Left, double Top, double Right, double Bottom)
{
    /// <summary>
    /// How far from its row's left and right edge a card begins and ends: WinUI's row does not fill the rest of itself. What stands
    /// beside a card, or is as large as it, goes by this and <see cref="RowEnd"/>, not by the row's size.
    /// </summary>
    public const double RowSide = 4;

    /// <summary>The same above and below the card.</summary>
    public const double RowEnd = 2;

    /// <summary>
    /// How many pixels the roundings of the two may add up to. What is off by more is no rounding: the row has changed its card and is not
    /// laid out yet, and the tint would lie across the list for a moment.
    /// </summary>
    private const double MostRounding = 2.5;

    /// <summary>
    /// The reach where nothing has to be rounded: the row's padding and border less what WinUI leaves unfilled
    /// (<c>CardSelectionSourceTests</c> does the sum with the row's style).
    /// </summary>
    public static CardTintReach Usual { get; } = new(9, 9, 9, 9);

    /// <summary>The reach for a card that has been laid out.</summary>
    /// <param name="fill">The card: what WinUI has filled of the row.</param>
    /// <param name="panel">The panel with the card's content, in the same coordinates.</param>
    /// <param name="scale">How many pixels a device-independent pixel has: 1.25 at 125 %.</param>
    /// <returns>
    /// The reach, a whole number of pixels on every side; <see cref="Usual"/> for two that do not belong together, and for a scaling that is
    /// none.
    /// </returns>
    public static CardTintReach Of(
        (double X, double Y, double Width, double Height) fill, (double X, double Y, double Width, double Height) panel, double scale)
    {
        // Written so that a scaling that is no number ends here too.
        if (!(scale > 0))
        {
            return Usual;
        }

        double left = OnPixel(panel.X - fill.X), top = OnPixel(panel.Y - fill.Y);
        double right = OnPixel(fill.X + fill.Width - panel.X - panel.Width), bottom = OnPixel(fill.Y + fill.Height - panel.Y - panel.Height);
        return IsRounding(left) && IsRounding(top) && IsRounding(right) && IsRounding(bottom) ? new CardTintReach(left, top, right, bottom) : Usual;

        // Whole already but for the last digits of WinUI's floats: without them the same reach comes out every time, and nothing is laid out
        // again for it.
        double OnPixel(double length) => Math.Round(length * scale) / scale;

        bool IsRounding(double side) => Math.Abs(side - Usual.Left) * scale <= MostRounding;
    }
}
