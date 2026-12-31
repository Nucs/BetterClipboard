namespace BetterClipboard.Core.Presentation;

/// <summary>
/// How tall the long list in a dialog may be, so that everything that stands under it is seen as well: the rule of the app's
/// <c>DialogLinesPanel</c> (CLAUDE.md §2.97).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a rule.</b> WinUI's dialog cuts off what does not fit it. With a fixed height for the list, the last line of the dialog
/// that resets the settings, the one that says what is deleted, was cut in half in one language and gone in another (seen on the
/// test desktop, 2026-12-31).
/// </para>
/// <para>Pure arithmetic in DIPs; thread-safe.</para>
/// </remarks>
public static class DialogListRoom
{
    /// <summary>
    /// How much taller than its most the list may get to be seen whole: two lines. WinUI shows a scroll bar only under the mouse, so a
    /// list that hides one line reads as one that ends there, and nobody misses it. Where there is room, what scrolls hides more.
    /// </summary>
    public const double Slack = 64;

    /// <summary>
    /// What the list leaves free of the room. Heights are rounded up to whole pixels, and a hair too much would give the scroller
    /// around all lines something to scroll.
    /// </summary>
    public const double Rounding = 1;

    /// <summary>The height the list gets.</summary>
    /// <param name="whole">Its height with all its lines.</param>
    /// <param name="room">What the other lines and the gaps leave of the dialog's height; infinite when nothing limits it, negative when they take more than all.</param>
    /// <param name="least">The least height it is squeezed to: enough to read a few of its lines while it scrolls.</param>
    /// <param name="most">The most it takes where there is room for more, except for <see cref="Slack"/>.</param>
    /// <returns>
    /// <paramref name="whole"/> where that fits; else what fits, never under <paramref name="least"/>: then everything together is taller
    /// than the dialog, and has to scroll.
    /// </returns>
    public static double Height(double whole, double room, double least, double most)
    {
        double free = room - Rounding;
        return whole <= Math.Min(most + Slack, free) ? whole : Math.Min(whole, Math.Max(least, Math.Min(most, free)));
    }
}
