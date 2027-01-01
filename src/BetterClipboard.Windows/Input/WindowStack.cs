using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The windows that lie over one another at a place on the screen (CLAUDE.md §2.95): what Windows' own answer
/// (<c>WindowFromPoint</c>) cannot tell while a window of BetterClipboard's, the "Paste here" sign, lies on top of them.
/// </summary>
internal static unsafe class WindowStack
{
    /// <summary>All top-level windows on the screen at a place, the foremost first.</summary>
    /// <remarks>
    /// By their rectangles: a window with holes in it counts also where one can see, and click, through it. So a window that Windows'
    /// own answer passed over is told apart by comparing, never by this list alone (<see cref="Hides"/>).
    /// </remarks>
    /// <param name="at">The place, in pixels of the screen.</param>
    /// <returns>
    /// The windows. Without those that are hidden, or kept off the screen (another desktop, a sleeping app), and without those that let the
    /// mouse through as a whole, as Windows' picture of a drag does.
    /// </returns>
    public static IReadOnlyList<nint> At(ScreenPoint at)
    {
        var visit = new Visit(at);
        var handle = GCHandle.Alloc(visit);
        try
        {
            EnumWindows(&Next, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return visit.Found;
    }

    /// <summary>
    /// Whether anything lies over a window at a place, apart from windows known to let the mouse through there.
    /// </summary>
    /// <param name="stack">The windows there, the foremost first (<see cref="At"/>).</param>
    /// <param name="window">The window.</param>
    /// <param name="ignored">The windows that do not count: the sign itself, and those Windows' own answer has passed over.</param>
    /// <returns><see langword="true"/> also when the window is not there at all any more.</returns>
    public static bool Hides(IReadOnlyList<nint> stack, nint window, IReadOnlyCollection<nint> ignored)
    {
        foreach (nint next in stack)
        {
            if (next == window)
            {
                return false;
            }

            if (!ignored.Contains(next))
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>One window of the walk (<c>WNDENUMPROC</c>). Nothing may leave it: Windows calls it.</summary>
    /// <param name="window">The window.</param>
    /// <param name="state">The walk's <see cref="Visit"/>.</param>
    /// <returns>1 to go on, 0 when it failed.</returns>
    [UnmanagedCallersOnly]
    private static int Next(nint window, nint state)
    {
        try
        {
            var visit = (Visit)GCHandle.FromIntPtr(state).Target!;
            if (IsWindowVisible(window) && GetWindowRect(window, out var area)
                && new ScreenRect(area.Left, area.Top, area.Right, area.Bottom).Contains(visit.At)
                && !LetsThrough(GetWindowLong(window, GWL_EXSTYLE))
                && !(DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloaked, sizeof(int)) >= 0 && cloaked != 0))
            {
                visit.Found.Add(window);
            }

            return 1;
        }
        catch (Exception ex)
        {
            AppLog.Error("Looking through the windows at a place failed.", ex);
            return 0;
        }
    }

    /// <summary>Whether a window with these extended style bits lets the mouse through everywhere.</summary>
    /// <param name="style">The bits.</param>
    /// <returns><see langword="true"/> with both bits it takes: one of them alone still catches the mouse.</returns>
    private static bool LetsThrough(int style) => (style & (WS_EX_TRANSPARENT | WS_EX_LAYERED)) == (WS_EX_TRANSPARENT | WS_EX_LAYERED);

    /// <summary>One walk through the windows.</summary>
    /// <param name="at">The place.</param>
    private sealed class Visit(ScreenPoint at)
    {
        /// <summary>The place.</summary>
        public ScreenPoint At { get; } = at;

        /// <summary>What lies there, so far.</summary>
        public List<nint> Found { get; } = [];
    }
}
