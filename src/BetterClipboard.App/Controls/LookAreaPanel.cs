using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BetterClipboard.App.Controls;

/// <summary>
/// One area of Settings › Panel's looks (CLAUDE.md §2.87): its choices on the left and its examples right beside them, so that a
/// click and what it does are seen together (the owner's "Beside each area", 2026-12-24); one below the other in a window too
/// narrow for both.
/// </summary>
/// <remarks>
/// Takes two children, the choices first. A panel of its own rather than a grid with a window's trigger: what counts is the room
/// on the card, which the window's width says only for one design of the page. UI thread only.
/// </remarks>
public sealed partial class LookAreaPanel : Panel
{
    /// <summary>The gap between the choices and the examples beside them, in DIPs.</summary>
    private const double Gap = 20;

    /// <summary>The gap between them one below the other, in DIPs.</summary>
    private const double StackedGap = 12;

    /// <summary>
    /// The share of the width the choices get, and the most of it in DIPs: the examples need the more of it, or the end of a
    /// line of words is cut, and a circle would change something nobody sees. Less, and the longest label breaks inside a word
    /// ("Несохранённые изменения" under four circles).
    /// </summary>
    private const double ChoicesShare = 0.475, MaxChoicesWidth = 344;

    /// <summary>The least width for both beside each other, in DIPs: a table's labels and an example's line still read whole.</summary>
    private const double BesideFrom = 600;

    /// <summary>Measures the two children in the widths the room gives them.</summary>
    /// <param name="availableSize">The room the parent offers.</param>
    /// <returns>All of its width, and the height of the taller child, or of both below each other.</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : BesideFrom;
        var (choices, examples, beside) = Widths(width);
        for (int i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(i == 0 ? choices : examples, double.PositiveInfinity));
        }

        var heights = Children.Select(child => child.DesiredSize.Height).ToArray();
        return new Size(width, beside ? heights.DefaultIfEmpty(0).Max() : heights.Sum() + (heights.Length > 1 ? StackedGap : 0));
    }

    /// <summary>Puts the choices at the left or on top, and the examples beside or below them, each as tall as it wants to be.</summary>
    /// <param name="finalSize">The size the parent gives.</param>
    /// <returns><paramref name="finalSize"/>.</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (choices, examples, beside) = Widths(finalSize.Width);
        double top = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            double height = Children[i].DesiredSize.Height;
            Children[i].Arrange(new Rect(beside && i > 0 ? choices + Gap : 0, top, i == 0 ? choices : examples, height));
            top += beside ? 0 : height + StackedGap;
        }

        return finalSize;
    }

    /// <summary>Shares a width out.</summary>
    /// <param name="width">The width.</param>
    /// <returns>The choices' width, the examples', and whether they stand beside each other.</returns>
    private static (double Choices, double Examples, bool Beside) Widths(double width)
    {
        if (width < BesideFrom)
        {
            return (width, width, false);
        }

        double choices = Math.Floor(Math.Min(MaxChoicesWidth, (width - Gap) * ChoicesShare));
        return (choices, width - Gap - choices, true);
    }
}
