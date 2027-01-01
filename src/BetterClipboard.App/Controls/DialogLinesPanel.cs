using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The lines of a dialog that has a long list among them (CLAUDE.md §2.97): one below the other, and the list gets the height the
/// others leave, so that what stands under it is always seen.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it exists.</b> WinUI's dialog gives its content a finite height and cuts off what needs more (the scroller in its template
/// never scrolls), and a fixed height for the list fits one language and one window. Here the others are measured first; the rule is
/// <see cref="DialogListRoom"/>'s.
/// </para>
/// <para>
/// <b>Inside a scroller.</b> In a window too low for the others and a few lines of the list, the lines are taller than
/// <see cref="Room"/>: put the panel into a <see cref="ScrollViewer"/>, which then scrolls all of them. A scroller offers its content
/// no height to go by, so whoever holds it says how much there is (<see cref="Room"/>).
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class DialogLinesPanel : Panel
{
    /// <summary>The height there is for all lines; without a limit until the owner says how much.</summary>
    private double room = double.PositiveInfinity;

    /// <summary>The gap between two lines, in DIPs. Set once, in XAML: a change alone does not lay the panel out again.</summary>
    public double Spacing { get; set; }

    /// <summary>Which child is the list, counted from 0. Set once, in XAML; a number no child has leaves every line its own height.</summary>
    public int ListAt { get; set; } = -1;

    /// <summary>
    /// What the list may take in any case, in DIPs: enough to read a few of its lines while it scrolls. A shorter list keeps its own
    /// height. Set once, in XAML.
    /// </summary>
    public double LeastListHeight { get; set; }

    /// <summary>
    /// The most height the list takes where there is room for more, in DIPs; <see cref="DialogListRoom.Slack"/> more when it is whole
    /// then. Set once, in XAML.
    /// </summary>
    public double MostListHeight { get; set; } = double.PositiveInfinity;

    /// <summary>
    /// Says where the list may end while it scrolls, in DIPs from its top, each in the middle of a line's words: cut between two lines it
    /// would look whole (<see cref="DialogListRoom.Height"/>). Asked while the panel is measured, right after the list was measured with
    /// all its lines, so their heights are known; it must change nothing. <see langword="null"/> when any place will do.
    /// </summary>
    public Func<IReadOnlyList<double>>? ListEnds { get; set; }

    /// <summary>
    /// The height there is for all lines, in DIPs. Set it from the measure of the element that holds the panel's scroller, before its
    /// base measures: a new value measures the panel again.
    /// </summary>
    public double Room
    {
        get => room;
        set
        {
            if (value != room)
            {
                room = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>Measures the other lines first, each as tall as it wants to be, then the list with what they leave.</summary>
    /// <param name="availableSize">The room the parent offers; only its width counts (<see cref="Room"/>).</param>
    /// <returns>
    /// All of the width, so that the dialog keeps its width when the words of a line change; and the height of all lines, which is more
    /// than <see cref="Room"/> in a very low window.
    /// </returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        for (int i = 0; i < Children.Count; i++)
        {
            if (i != ListAt)
            {
                Children[i].Measure(new Size(availableSize.Width, double.PositiveInfinity));
            }
        }

        if (ListAt >= 0 && ListAt < Children.Count)
        {
            var list = Children[ListAt];
            list.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            double whole = list.DesiredSize.Height;

            // The gap is the list's own.
            double height = DialogListRoom.Height(whole, Room - HeightOf(i => i != ListAt) - Spacing, LeastListHeight, MostListHeight, ListEnds?.Invoke() ?? []);
            if (height < whole)
            {
                list.Measure(new Size(availableSize.Width, height));
            }
        }

        double widest = Children.Select(child => child.DesiredSize.Width).DefaultIfEmpty(0).Max();
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : widest, HeightOf(_ => true));
    }

    /// <summary>Puts the lines one below the other, each over the whole width.</summary>
    /// <param name="finalSize">The size the parent gives.</param>
    /// <returns><paramref name="finalSize"/>.</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        foreach (var child in Children)
        {
            double height = child.DesiredSize.Height;
            child.Arrange(new Rect(0, top, finalSize.Width, height));
            top += child.Visibility == Visibility.Collapsed ? 0 : height + Spacing;
        }

        return finalSize;
    }

    /// <summary>The height some of the lines take with the gaps between them, as measured last. A collapsed line takes none, nor a gap.</summary>
    /// <param name="counts">Whether the line with this number counts.</param>
    /// <returns>The height in DIPs.</returns>
    private double HeightOf(Func<int, bool> counts)
    {
        double height = 0;
        int shown = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            if (counts(i) && Children[i].Visibility == Visibility.Visible)
            {
                height += Children[i].DesiredSize.Height;
                shown++;
            }
        }

        return height + (Math.Max(0, shown - 1) * Spacing);
    }
}
