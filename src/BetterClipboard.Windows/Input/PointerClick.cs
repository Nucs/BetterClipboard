using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The click that puts the caret where cards were let go, before they are pasted there (CLAUDE.md §2.95): what the user would do by hand, and
/// the one way that every kind of field understands.
/// </summary>
public static class PointerClick
{
    /// <summary>What makes an event of the mouse carry a place on the screens with it.</summary>
    private const uint ToPlace = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;

    /// <summary>
    /// How long a click waits for the user to let go of the mouse: they may have pressed it again right after the drop. A click made under
    /// a press would be none, and end what the user is doing.
    /// </summary>
    private static readonly TimeSpan ButtonPatience = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Clicks a place with the button that clicks, and leaves the pointer where the user has it. Blocks while the user holds a button, and
    /// until the program has taken the click when the pointer has to go back.
    /// </summary>
    /// <remarks>
    /// Only what lies there by <see cref="DropPlaceFinder.IsAt"/> is clicked: a notification or a dialog that came up over it since would get the
    /// click otherwise, and the paste would go into the unknown.
    /// </remarks>
    /// <param name="place">The place.</param>
    /// <param name="at">Where in it, in pixels of the screen.</param>
    /// <returns>
    /// <see langword="false"/> when nothing was clicked: something else lies there by now, the user holds a button, or Windows let no click through
    /// (all logged). Then nothing may be pasted either.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="place"/> is <see langword="null"/>.</exception>
    public static bool At(DropPlace place, ScreenPoint at)
    {
        ArgumentNullException.ThrowIfNull(place);
        long waiting = Stopwatch.GetTimestamp();
        while (UserActivity.AnyButtonHeld())
        {
            if (Stopwatch.GetElapsedTime(waiting) > ButtonPatience)
            {
                AppLog.Info("Not pasted where the cards were let go: a mouse button was down again.");
                return false;
            }

            PreciseDelay.Wait(InputThreadWatch.PingInterval);
        }

        if (!DropPlaceFinder.IsAt(place, at))
        {
            AppLog.Info("Not pasted where the cards were let go: another window lies there by now.");
            return false;
        }

        // With Shift the click would select up to there, with Ctrl a word in some programs.
        KeyboardInput.ReleaseModifiers();
        var before = ScreenPointer.Cursor() ?? at;
        bool swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;

        // The place is part of the press, and of the release. As an event of its own before them, in the same call, it was worth nothing while the hand went
        // on: its next move came in between, and 150 of 150 presses went to where the hand was by then, one of them onto a dialog's Cancel button. This way
        // none did (tools/probes/drop_paste_lab, "hand clicks", 2026-12-26).
        var spot = Whole(at);
        INPUT[] click =
        [
            Event(ToPlace | (swapped ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN), spot),
            Event(ToPlace | (swapped ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP), spot),
        ];
        uint sent = SendInput((uint)click.Length, click, Marshal.SizeOf<INPUT>());
        if (sent != click.Length)
        {
            AppLog.Warn($"The click before a paste was blocked ({sent} of {click.Length} events).");
            if (sent == 1)
            {
                // A button left down would drag whatever the user touches next.
                _ = SendInput(1, [click[1]], Marshal.SizeOf<INPUT>());
            }

            return false;
        }

        if (before != at)
        {
            // Not before the program has the click: some look for the pointer themselves instead of reading where the click was.
            _ = InputThreadWatch.WaitUntilTaken(place.Control);
            if (WayBack(before, at, ScreenPointer.Cursor() ?? at) is { } back)
            {
                _ = SendInput(1, [Event(ToPlace, Whole(back))], Marshal.SizeOf<INPUT>());
            }
        }

        return true;
    }

    /// <summary>
    /// Moves the pointer by one pixel and back, which nobody sees and every program under it hears of: the shape it shows afterwards is the one that belongs to the
    /// place (<see cref="DropPlaceFinder.ByPointerShape"/>).
    /// </summary>
    internal static void Nudge()
    {
        if (ScreenPointer.Cursor() is { } at)
        {
            // Towards the middle of the desktop: beyond its edge there is no pixel to go to, and no move would be told of.
            int middle = GetSystemMetrics(SM_XVIRTUALSCREEN) + (GetSystemMetrics(SM_CXVIRTUALSCREEN) / 2);
            var beside = new ScreenPoint(at.X + (at.X < middle ? 1 : -1), at.Y);
            _ = SendInput(2, [Event(ToPlace, Whole(beside)), Event(ToPlace, Whole(at))], Marshal.SizeOf<INPUT>());
        }
    }

    /// <summary>
    /// A place as <c>SendInput</c> takes it: in 65,536ths of all screens together, so that Windows comes out at exactly that pixel.
    /// </summary>
    /// <param name="at">The pixel.</param>
    /// <param name="origin">The top left corner of all screens together.</param>
    /// <param name="width">Their width.</param>
    /// <param name="height">Their height.</param>
    /// <returns>The place.</returns>
    internal static (int X, int Y) Share(ScreenPoint at, ScreenPoint origin, int width, int height)
    {
        // Windows multiplies by the size again and cuts off the rest: rounded up, that is the same pixel; rounded down, often the one before.
        return (Of(at.X - origin.X, width), Of(at.Y - origin.Y, height));

        static int Of(int pixel, int size) => size <= 0 ? 0 : (int)((((long)pixel * 65536) + size - 1) / size);
    }

    /// <summary>A place on the screens as they are now, for <c>SendInput</c>.</summary>
    /// <param name="at">The pixel.</param>
    /// <returns>The place (<see cref="Share"/>).</returns>
    private static (int X, int Y) Whole(ScreenPoint at)
    {
        var origin = new ScreenPoint(GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN));
        return Share(at, origin, GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
    }

    /// <summary>Where the pointer goes after the click: to where the user had it, and as much further as their hand has gone meanwhile.</summary>
    /// <param name="before">Where it was before the click.</param>
    /// <param name="at">Where the click was made.</param>
    /// <param name="now">Where it is now.</param>
    /// <returns>
    /// The place; <see langword="null"/> to leave it alone. A mouse tells how far the hand went, from the click's place on; a tablet, a virtual machine and
    /// Remote Desktop tell where it is, and have put the pointer right themselves: it is nearer to where it was than to the click then.
    /// </returns>
    internal static ScreenPoint? WayBack(ScreenPoint before, ScreenPoint at, ScreenPoint now)
    {
        return Way(now, before) < Way(now, at) ? null : new ScreenPoint(before.X + now.X - at.X, before.Y + now.Y - at.Y);

        static long Way(ScreenPoint from, ScreenPoint to) => ((long)(from.X - to.X) * (from.X - to.X)) + ((long)(from.Y - to.Y) * (from.Y - to.Y));
    }

    /// <summary>One event of the mouse, marked as BetterClipboard's own, so that its own hooks do not take it for the user's.</summary>
    /// <param name="flags">What it does (<c>MOUSEEVENTF_*</c>), with <see cref="ToPlace"/>.</param>
    /// <param name="to">Where, as <see cref="Share"/> tells it.</param>
    /// <returns>The event.</returns>
    private static INPUT Event(uint flags, (int X, int Y) to) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dx = to.X, dy = to.Y, dwFlags = flags, dwExtraInfo = KeyboardInput.OwnInjectionMarker } },
    };
}
