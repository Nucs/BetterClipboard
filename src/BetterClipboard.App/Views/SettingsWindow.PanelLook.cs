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
    /// Laid out and scrolled before this returns, so before the next frame is drawn: nothing on screen jumps there and back. At the
    /// very top or end of the page there may be no room left to scroll, and the control moves after all.
    /// </remarks>
    /// <param name="change">The change.</param>
    private void KeepInPlace(Action change)
    {
        var used = Content?.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is UIElement element && IsOnPage(element) ? element : null;
        double before = used is null ? 0 : TopInScroller(used);
        change();
        if (used is null)
        {
            return; // nobody used a control on the page: a screen reader's own command, say
        }

        Scroller.UpdateLayout();

        // The change may have taken the control away (a button that has nothing more to do hands the keyboard on, but stays).
        double moved = IsOnPage(used) ? TopInScroller(used) - before : 0;
        if (Math.Abs(moved) >= 0.5)
        {
            Scroller.ChangeView(null, Scroller.VerticalOffset + moved, null, disableAnimation: true);
        }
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
