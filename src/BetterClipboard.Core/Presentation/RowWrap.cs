namespace BetterClipboard.Core.Presentation;

/// <summary>Where one item of a wrapping row goes, in DIPs from the layout's top-left corner.</summary>
/// <param name="Left">The item's left edge.</param>
/// <param name="Top">The top of the item's row.</param>
/// <param name="RowHeight">The height of the item's row: its tallest item's. The item is placed at that height.</param>
public readonly record struct RowWrapSlot(double Left, double Top, double RowHeight);

/// <summary>A laid-out wrapping row: where each item goes and the size of the whole.</summary>
/// <param name="Slots">One slot per item, in the items' order.</param>
/// <param name="Width">The width of the widest row.</param>
/// <param name="Height">The rows' total height, from the first row's top to the last row's bottom; 0 without items.</param>
public sealed record RowWrapLayout(IReadOnlyList<RowWrapSlot> Slots, double Width, double Height);

/// <summary>
/// Lays items out left to right and starts a new row when the next item would end past the width: the rule of the panel's
/// wrapping button row (<c>WrapRowPanel</c>), kept here so the update tip's height estimate
/// (<c>UpdateTipView.FoldedHeightDip</c>) breaks rows exactly where the panel does.
/// </summary>
/// <remarks>
/// <para>
/// <b>The rule.</b> An item starts a new row when its row already holds an item and the item would end past
/// <c>width</c> (the spacing before it included) by more than rounding explains. An item wider than the width gets a row of
/// its own and keeps its width. A row is as tall as its tallest item; rows are <c>rowSpacing</c> apart, with no gap after the
/// last one. A width that is not a finite number of at least 0 (an unconstrained measure) keeps every item on one row.
/// </para>
/// <para>
/// <b>Values</b> that are negative or not finite (a size, a spacing) count as 0, so a layout never has a negative extent
/// or a NaN that would poison a whole layout pass.
/// </para>
/// <para>Pure arithmetic; thread-safe. Unit-tested in <c>UpdateTipTests.cs</c>.</para>
/// </remarks>
public static class RowWrap
{
    /// <summary>
    /// How far past the width an item may end and still stay on its row, in DIPs: more than the rounding of a layout pass, which
    /// hands sizes over as 32-bit numbers, and less than anyone can see. A row given exactly the width it asked for would
    /// otherwise break anew at some screen scales, over whatever stands below it.
    /// </summary>
    private const double Tolerance = 0.01;

    /// <summary>Lays the items out in rows.</summary>
    /// <param name="items">Each item's width and height, in DIPs, in the order they are placed.</param>
    /// <param name="width">The width the rows break at (see the class remarks for what an unusable width means).</param>
    /// <param name="spacing">The gap between two items of a row.</param>
    /// <param name="rowSpacing">The gap between two rows.</param>
    /// <returns>Every item's slot, and the size of the whole.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public static RowWrapLayout Lay(IReadOnlyList<(double Width, double Height)> items, double width, double spacing, double rowSpacing)
    {
        ArgumentNullException.ThrowIfNull(items);
        spacing = Clean(spacing);
        rowSpacing = Clean(rowSpacing);
        bool limited = double.IsFinite(width) && width >= 0;

        var lefts = new double[items.Count];
        var tops = new double[items.Count];
        var rows = new int[items.Count];
        var rowHeights = new List<double>();
        double top = 0;
        double rowWidth = 0;
        double rowHeight = 0;
        double widest = 0;
        bool rowHasItem = false;

        for (int i = 0; i < items.Count; i++)
        {
            double itemWidth = Clean(items[i].Width);
            double itemHeight = Clean(items[i].Height);

            // The row closes when this item would end past the width: the next row starts under it.
            if (rowHasItem && limited && rowWidth + spacing + itemWidth > width + Tolerance)
            {
                rowHeights.Add(rowHeight);
                widest = Math.Max(widest, rowWidth);
                top += rowHeight + rowSpacing;
                rowWidth = 0;
                rowHeight = 0;
                rowHasItem = false;
            }

            if (rowHasItem)
            {
                lefts[i] = rowWidth + spacing;
                rowWidth += spacing + itemWidth;
            }
            else
            {
                lefts[i] = 0;
                rowWidth = itemWidth;
                rowHasItem = true;
            }

            tops[i] = top;
            rows[i] = rowHeights.Count;
            rowHeight = Math.Max(rowHeight, itemHeight);
        }

        double height = 0;
        if (rowHasItem)
        {
            // The last row is still open: closed here, without a gap after it.
            rowHeights.Add(rowHeight);
            widest = Math.Max(widest, rowWidth);
            height = top + rowHeight;
        }

        var slots = new RowWrapSlot[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            slots[i] = new RowWrapSlot(lefts[i], tops[i], rowHeights[rows[i]]);
        }

        return new RowWrapLayout(slots, widest, height);
    }

    /// <summary>A size or gap as the layout can use it: negative and non-finite values become 0.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or 0.</returns>
    private static double Clean(double value) => double.IsFinite(value) && value > 0 ? value : 0;
}
