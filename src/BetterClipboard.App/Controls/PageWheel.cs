using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Controls;

/// <summary>
/// Keeps the mouse wheel for the page over a <see cref="NumberBox"/> whose number deletes something (CLAUDE.md §2.60):
/// <c>controls:PageWheel.ScrollsPage="True"</c>.
/// </summary>
/// <remarks>
/// WinUI's box steps its value with every notch of the wheel while it has the keyboard, and takes the notch away from the page.
/// Whoever clicked into <em>Maximum items</em> to look at it and then scrolled on changed the limit without a glance at it, a
/// hundred items per notch. The box still takes the arrow keys, its buttons and typing. Without the keyboard the box leaves
/// the wheel to the page by itself.
/// </remarks>
public static class PageWheel
{
    /// <summary>
    /// How far one notch scrolls, as a share of the page's visible height: WinUI's own distance beside the box, so that the
    /// page does not jerk when the pointer passes over the box. Measured on a test desktop at three window heights (115, 88
    /// and 67 pixels); Windows' own "lines to scroll" does not change it.
    /// </summary>
    private const double ShareOfPagePerNotch = 0.15;

    /// <summary>The wheel's units of one notch (<c>WHEEL_DELTA</c>); a touchpad sends fractions of it.</summary>
    private const double UnitsPerNotch = 120;

    /// <summary>Identifies the attached property <c>ScrollsPage</c>.</summary>
    public static DependencyProperty ScrollsPageProperty { get; } = DependencyProperty.RegisterAttached(
        "ScrollsPage", typeof(bool), typeof(PageWheel), new PropertyMetadata(false, OnScrollsPageChanged));

    /// <summary>Whether the wheel over a box always scrolls the page.</summary>
    /// <param name="box">The box.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="box"/> is <see langword="null"/>.</exception>
    public static bool GetScrollsPage(NumberBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return (bool)box.GetValue(ScrollsPageProperty);
    }

    /// <summary>Sets whether the wheel over a box always scrolls the page. For the markup; takes effect when the box is loaded.</summary>
    /// <param name="box">The box.</param>
    /// <param name="value"><see langword="true"/> to keep the wheel from changing the number.</param>
    /// <exception cref="ArgumentNullException"><paramref name="box"/> is <see langword="null"/>.</exception>
    public static void SetScrollsPage(NumberBox box, bool value)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.SetValue(ScrollsPageProperty, value);
    }

    /// <summary>Follows the property: the box's parts exist only once it is loaded, so the wheel is taken over then.</summary>
    /// <param name="target">The box.</param>
    /// <param name="args">The change.</param>
    private static void OnScrollsPageChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not NumberBox box)
        {
            return;
        }

        // Static handlers only: nothing here keeps a closed Settings window alive (CLAUDE.md, the timers of a closed window).
        box.Loaded -= Box_Loaded;
        if ((bool)args.NewValue)
        {
            box.Loaded += Box_Loaded;
        }
    }

    /// <summary>
    /// Listens on the box's outermost part. The wheel's event rises from the part under the pointer through this one to the box,
    /// whose own handler would step the value: here it is taken before it gets there.
    /// </summary>
    /// <param name="sender">The box.</param>
    /// <param name="e">Nothing.</param>
    private static void Box_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is NumberBox box && VisualTreeHelper.GetChildrenCount(box) > 0 && VisualTreeHelper.GetChild(box, 0) is UIElement root)
        {
            // Loaded comes again when the box returns to the tree (Settings' search hides cards): one handler is enough.
            root.PointerWheelChanged -= Root_PointerWheelChanged;
            root.PointerWheelChanged += Root_PointerWheelChanged;
        }
    }

    /// <summary>Scrolls the page around the box instead of changing the number.</summary>
    /// <param name="sender">The box's outermost part.</param>
    /// <param name="e">The wheel's event.</param>
    private static void Root_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        PointerPointProperties wheel = e.GetCurrentPoint(null).Properties;
        if (wheel.IsHorizontalMouseWheel || FindPage(sender as DependencyObject) is not { } page)
        {
            return;
        }

        page.ChangeView(null, page.VerticalOffset - (wheel.MouseWheelDelta / UnitsPerNotch * ShareOfPagePerNotch * page.ViewportHeight), null);
        e.Handled = true;
    }

    /// <summary>The scrolling page around an element.</summary>
    /// <param name="element">Where to start.</param>
    /// <returns>The nearest scroll viewer that can scroll up and down, or <see langword="null"/>.</returns>
    private static ScrollViewer? FindPage(DependencyObject? element)
    {
        while (element is not null)
        {
            // The box's text part has a scroll viewer of its own, which has nothing to scroll.
            if (element is ScrollViewer { ScrollableHeight: > 0 } page)
            {
                return page;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }
}
