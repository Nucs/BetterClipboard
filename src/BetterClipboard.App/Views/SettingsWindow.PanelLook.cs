using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings › Panel's looks (CLAUDE.md §2.87, §2.92): the control the user changes one with stays where it is on screen.
/// </summary>
/// <remarks>
/// Every choice redraws the examples of all areas, and a card without its text is a line lower: <i>Text: Hidden</i> took 120 DIPs
/// from the areas above it, and the circle just clicked went away from under the mouse, once out of the window (found in the
/// live check, 2026-12-24). A second click there would have hit another setting.
/// </remarks>
public sealed partial class SettingsWindow
{
    /// <summary>
    /// Makes a change that may give the examples other heights, and scrolls the page by as much as it moved the control with the
    /// keyboard, which is the one the change was made with: it stays where it is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Laid out and scrolled before this returns, so before the next frame is drawn: nothing on screen jumps there and back. At the
    /// very top or end of the page there may be no room left to scroll, and the control moves after all.
    /// </para>
    /// <para>
    /// The scroll is the user's to the side menu (<see cref="menuMoves"/>): it comes from their click, and what is in view
    /// after it is what they look at.
    /// </para>
    /// </remarks>
    /// <param name="change">The change.</param>
    private void KeepInPlace(Action change)
    {
        // Nobody uses a control on the page while a screen reader sends its own command, say: then there is none to hold.
        var used = Content?.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is UIElement element && IsOnPage(element) ? element : null;
        KeepInPlace(change, used);
    }

    /// <summary>
    /// The same for a given element: where the change comes from a dialog, which has the keyboard then
    /// (<c>SettingsWindow.Reset.cs</c>).
    /// </summary>
    /// <param name="change">The change.</param>
    /// <param name="used">What stays where it is on screen, an element on the page; <see langword="null"/> for nothing.</param>
    private void KeepInPlace(Action change, UIElement? used)
    {
        double before = used is null ? 0 : TopInScroller(used);
        change();
        Scroller.UpdateLayout();

        // The change may have taken the control away (a button that has nothing more to do hands the keyboard on, but stays).
        double moved = used is not null && IsOnPage(used) ? TopInScroller(used) - before : 0;
        double offset = Scroller.VerticalOffset;
        if (Math.Abs(moved) >= 0.5)
        {
            offset = Math.Clamp(offset + moved, 0, Scroller.ScrollableHeight);
            Scroller.ChangeView(null, offset, null, disableAnimation: true);
        }

        // By the height of the setting in view the page finds its place again at another width of the window, and the examples just
        // gave it another one. Where nothing had to scroll, no report of the scroller would say so.
        RememberSpot(PageStops(), offset);
    }

    /// <summary>Where an element on the page is in the scroller's window now.</summary>
    /// <param name="element">The element, on the page and laid out.</param>
    /// <returns>The distance of its top edge from the scroller's, in DIPs; negative above it.</returns>
    private double TopInScroller(UIElement element) => element.TransformToVisual(Scroller).TransformPoint(default).Y;

    /// <summary>Whether an element is on the page the scroller scrolls.</summary>
    /// <param name="element">The element.</param>
    /// <returns><see langword="true"/> for a control of a setting; not for the window's search box, a popup, or an element that was taken away.</returns>
    private bool IsOnPage(DependencyObject element)
    {
        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, SettingsPage))
            {
                return true;
            }
        }

        return false;
    }
}
