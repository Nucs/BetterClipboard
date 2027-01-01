using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// What the mouse does right now, asked of Windows itself: for a drag that has left the panel's window, where no pointer
/// event reaches the panel any more (CLAUDE.md §2.94).
/// </summary>
/// <remarks>Any thread; every answer may be out of date a moment later. The pointer's place is <see cref="ScreenPointer.Cursor"/>'s.</remarks>
public static class MouseState
{
    /// <summary>
    /// Whether the button that clicks and drags is held: the left one, or the right one for a user who has swapped them.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> while it is down in any window. <see langword="false"/> also while another desktop has the
    /// input (a locked PC, a prompt for administrator rights): there the hand has let go as far as this process can tell.
    /// </returns>
    public static bool IsPrimaryButtonDown()
    {
        // Windows reports the buttons by their place on the mouse here, unlike in messages, where they are swapped already.
        int button = GetSystemMetrics(SM_SWAPBUTTON) == 0 ? VK_LBUTTON : VK_RBUTTON;
        return (GetAsyncKeyState(button) & 0x8000) != 0;
    }

    /// <summary>
    /// The time Windows gives the user for a double click, which those with a slow hand make longer in its settings: also the
    /// measure of how long a press may last that is still a click, however far the hand slips (<c>CardDrag.IsClick</c>).
    /// </summary>
    public static TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(GetDoubleClickTime());

    /// <summary>
    /// Whether a window answers, as one does that takes its messages: not one that is busy with a drop, or hangs. Holds the caller
    /// for up to 50 ms.
    /// </summary>
    /// <param name="window">The window; for 0, nothing there, there is nobody to wait for.</param>
    /// <returns><see langword="true"/> when it does, and for no window at all.</returns>
    public static bool Answers(nint window) => window == 0 || InputThreadWatch.Ping(window, TimeSpan.FromMilliseconds(50)) is not null;

    /// <summary>The top-level window at a place on the screen: where a drop made there goes.</summary>
    /// <param name="point">The place, in physical pixels.</param>
    /// <returns>
    /// The window (a dialog itself, not the window it belongs to), or 0 where there is none. The picture under the pointer
    /// lets clicks through and is never it.
    /// </returns>
    public static nint WindowAt(ScreenPoint point)
    {
        nint window = WindowFromPoint(new POINT { X = point.X, Y = point.Y });
        nint root = window == 0 ? 0 : GetAncestor(window, GA_ROOT);
        return root == 0 ? window : root;
    }
}
