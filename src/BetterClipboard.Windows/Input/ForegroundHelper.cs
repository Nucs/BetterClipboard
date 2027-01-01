using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Reliable window activation despite Windows' foreground-lock rules.
/// </summary>
/// <remarks>
/// <c>SetForegroundWindow</c> only succeeds when the caller is allowed to steal focus (it owns the
/// foreground, received the last input event, got a <c>WM_HOTKEY</c>, …). A process woken by a
/// low-level hook qualifies for none of those, so escalating tricks are tried in order: plain call →
/// no-op <c>SendInput</c> ("we received the last input") → <c>AttachThreadInput</c> to the current
/// foreground thread. Each step is verified with <c>GetForegroundWindow</c>.
/// </remarks>
public static class ForegroundHelper
{
    /// <summary>
    /// Brings <paramref name="hwnd"/> to the foreground (restoring it if minimized).
    /// </summary>
    /// <param name="hwnd">Top-level window.</param>
    /// <returns><see langword="true"/> when the window is the foreground window afterwards.</returns>
    public static bool Activate(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd))
        {
            return false;
        }

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_RESTORE);
        }

        if (IsForeground(hwnd) || (SetForegroundWindow(hwnd) && IsForeground(hwnd)))
        {
            return true;
        }

        KeyboardInput.SendNoOpMouseInput();
        if (SetForegroundWindow(hwnd) && IsForeground(hwnd))
        {
            return true;
        }

        nint foreground = GetForegroundWindow();
        uint foregroundThread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
        uint self = GetCurrentThreadId();
        if (foregroundThread != 0 && foregroundThread != self && AttachThreadInput(self, foregroundThread, true))
        {
            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                // Always detach: a lingering attachment merges our input queue with another app's and
                // makes both hang when either stops pumping messages.
                AttachThreadInput(self, foregroundThread, false);

                // Joined, this thread had the other one's keys, and keeps them as that thread knew them last: a Ctrl it has not
                // read the release of yet stays down here for good.
                KeyboardInput.ForgetMissedReleases();
            }
        }

        return IsForeground(hwnd);
    }

    /// <summary>
    /// Waits (polling) until <paramref name="hwnd"/> is the foreground window.
    /// </summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="timeout">Maximum wait.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when it became foreground within the timeout.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<bool> WaitForForegroundAsync(nint hwnd, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (IsForeground(hwnd))
            {
                return true;
            }

            await Task.Delay(15, cancellationToken).ConfigureAwait(false);
        }

        return IsForeground(hwnd);
    }

    /// <summary>
    /// Whether <paramref name="hwnd"/> is the foreground window, or owns it: a popup window of <paramref name="hwnd"/>
    /// (a menu, a flyout that leaves the window's bounds) counts as the window itself, so "the user is still here" does
    /// not turn false while one of its own popups has the keyboard.
    /// </summary>
    /// <param name="hwnd">Window.</param>
    /// <returns><see langword="true"/> when foreground.</returns>
    public static bool IsForeground(nint hwnd)
    {
        nint foreground = GetForegroundWindow();
        return foreground == hwnd || (foreground != 0 && GetAncestor(foreground, GA_ROOTOWNER) == hwnd);
    }

    /// <summary>
    /// Whether a window other than <paramref name="hwnd"/> (or a popup it owns) is in front: the user went somewhere else.
    /// </summary>
    /// <remarks>
    /// The cautious question to ask before sending keys to a window that was in front a moment ago (a paste that waited for
    /// the window's input thread, CLAUDE.md §2.54). It is <see langword="false"/> in the moments in which Windows has no
    /// foreground window at all — during a switch, and while another program attaches to the window's thread
    /// (<c>AttachThreadInput</c>) — so neither is taken for the user leaving, unlike <c>!</c><see cref="IsForeground"/>.
    /// </remarks>
    /// <param name="hwnd">The window that should be in front.</param>
    /// <returns><see langword="true"/> only when a foreground window exists and is neither <paramref name="hwnd"/> nor owned by it.</returns>
    public static bool IsAnotherWindowInForeground(nint hwnd)
    {
        nint foreground = GetForegroundWindow();
        return foreground != 0 && foreground != hwnd && GetAncestor(foreground, GA_ROOTOWNER) != hwnd;
    }

    /// <summary>
    /// The window that is in front after a click into <paramref name="hwnd"/>: that one, or another one of the same family. A palette, for
    /// one, never comes to the front itself, and leaves the keyboard with the window it belongs to.
    /// </summary>
    /// <param name="hwnd">The window that was clicked.</param>
    /// <returns>The one in front when both belong to the same main window; otherwise <paramref name="hwnd"/>, whoever is in front.</returns>
    public static nint InFrontOfFamily(nint hwnd)
    {
        nint foreground = GetForegroundWindow();
        return foreground != 0 && GetAncestor(foreground, GA_ROOTOWNER) == GetAncestor(hwnd, GA_ROOTOWNER) ? foreground : hwnd;
    }

    /// <summary>
    /// Whether a window of another process is in front: the user really is somewhere else.
    /// </summary>
    /// <remarks>
    /// The cautious question to ask before closing something because "the user left". It is <see langword="false"/>
    /// while the keyboard is in any window of this process — a popup included, whoever owns it, which
    /// <see cref="IsForeground"/> gets right only for popups owned by the window asked about — and also in the moments
    /// during a switch in which Windows has no foreground window at all, so a transition is never taken for leaving.
    /// </remarks>
    /// <returns><see langword="true"/> only when a foreground window exists and belongs to another process.</returns>
    public static bool IsAnotherProcessInForeground()
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0)
        {
            return false;
        }

        // The thread id is not needed; the call's out value is.
        _ = GetWindowThreadProcessId(foreground, out uint processId);
        return processId != 0 && processId != (uint)Environment.ProcessId;
    }
}
