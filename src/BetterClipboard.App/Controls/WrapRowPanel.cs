using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BetterClipboard.App.Controls;

/// <summary>
/// Lays its children out left to right and starts a new row when the next child would not fit the width it has: a row of
/// buttons that wraps instead of cutting off its last button.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it exists.</b> The panel's update tip holds three buttons — <i>Update and restart</i>, <i>What is new</i> and
/// <i>Skip this version</i> — in a content area 374 DIPs wide (CLAUDE.md §2.30). In English they need about 406 DIPs with
/// their gaps, and longer in Russian or Spanish; a horizontal <see cref="StackPanel"/> would clip the last one, and WinUI has
/// no wrapping panel of its own (the toolkit's <c>WrapPanel</c> is a package the app does not ship). Here the third button
/// moves to a second row, whole.
/// </para>
/// <para>
/// <b>The rule.</b> A child starts a new row when its row already holds a child and the child would end past the width
/// the panel is given (<see cref="Spacing"/> before it included). A child wider than the panel gets a row of its own and
/// keeps its width. A row is as tall as its tallest child; rows are <see cref="RowSpacing"/> apart. Collapsed children
/// take no room. With an unlimited width (a measure that does not constrain it) everything stays on one row. The rule
/// itself is <see cref="RowWrap"/>'s, shared with the update tip's height estimate.
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class WrapRowPanel : Panel
{
    /// <summary>Identifies <see cref="Spacing"/>.</summary>
    public static readonly DependencyProperty SpacingProperty =
        DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(WrapRowPanel), new PropertyMetadata(0.0, OnLayoutPropertyChanged));

    /// <summary>Identifies <see cref="RowSpacing"/>.</summary>
    public static readonly DependencyProperty RowSpacingProperty =
        DependencyProperty.Register(nameof(RowSpacing), typeof(double), typeof(WrapRowPanel), new PropertyMetadata(0.0, OnLayoutPropertyChanged));

    /// <summary>
    /// The gap between two children of a row, in DIPs; a negative or non-finite value counts as 0. A change lays the panel
    /// out again.
    /// </summary>
    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>
    /// The gap between two rows, in DIPs; a negative or non-finite value counts as 0. A change lays the panel out again.
    /// </summary>
    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>
    /// Measures every child at the panel's width (each child may be as wide as the whole panel, never wider) and an
    /// unlimited height, then answers the size of the rows they make.
    /// </summary>
    /// <param name="availableSize">The room the parent offers; its width decides where rows break.</param>
    /// <returns>The width of the widest row (never more than the room given, unless one child alone is wider) and the rows' total height.</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        var childRoom = new Size(availableSize.Width, double.PositiveInfinity);
        foreach (var child in Children)
        {
            child.Measure(childRoom);
        }

        return Lay(availableSize.Width, arrange: false);
    }

    /// <summary>Places every child in its row, at its measured width and its row's height.</summary>
    /// <param name="finalSize">The size the parent gives; its width decides where rows break, as in the measure.</param>
    /// <returns><paramref name="finalSize"/>: the panel takes what it was given.</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        Lay(finalSize.Width, arrange: true);
        return finalSize;
    }

    /// <summary>
    /// Lays the visible children out in rows by the shared rule (<see cref="RowWrap.Lay"/>); with <paramref name="arrange"/>
    /// it also places them. One walk for both passes, so the arrangement breaks rows exactly where the measure did.
    /// </summary>
    /// <param name="width">The width the rows break at; not a number, infinite or negative means one row.</param>
    /// <param name="arrange"><see langword="true"/> to place the children (the arrange pass), <see langword="false"/> to only measure.</param>
    /// <returns>The width of the widest row and the rows' total height.</returns>
    private Size Lay(double width, bool arrange)
    {
        // Collapsed children take no room: only the others are laid out, in their order.
        var shown = new List<UIElement>(Children.Count);
        var sizes = new List<(double Width, double Height)>(Children.Count);
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            shown.Add(child);
            sizes.Add((child.DesiredSize.Width, child.DesiredSize.Height));
        }

        var layout = RowWrap.Lay(sizes, width, Spacing, RowSpacing);
        if (arrange)
        {
            for (int i = 0; i < shown.Count; i++)
            {
                var slot = layout.Slots[i];
                shown[i].Arrange(new Rect(slot.Left, slot.Top, sizes[i].Width, slot.RowHeight));
            }
        }

        return new Size(layout.Width, layout.Height);
    }

    /// <summary>A gap changed: the panel measures and arranges again.</summary>
    /// <param name="d">The panel.</param>
    /// <param name="e">The change.</param>
    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((WrapRowPanel)d).InvalidateMeasure();
}
