using BetterClipboard.Windows.Interop;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// The crash watcher's hidden window (CLAUDE.md §2.85): how Windows reaches the watcher process. It hears a sign-out, a
/// shutdown and a package update coming (so a BetterClipboard that ends then is never taken for a crash), a request to
/// close the watcher itself, and the PC waking from sleep (so a minute the app spent asleep is never taken for a freeze).
/// </summary>
/// <remarks>
/// <para>
/// <b>A hidden top-level window, not a message-only one.</b> Windows sends <c>WM_QUERYENDSESSION</c>,
/// <c>WM_ENDSESSION</c> and <c>WM_POWERBROADCAST</c> to top-level windows only (<see cref="MessageWindowThread"/>'s remarks;
/// the tray icon's window is one for the same reason). Its title is <c>BetterClipboard Crash Watch</c> (<see cref="MessageWindowThread"/> titles its
/// windows <c>BetterClipboard {name}</c>), its class a made-up one per process.
/// </para>
/// <para>
/// <b>Answered at once.</b> Windows ends a process of the Microsoft Store edition's package that is still there about
/// 30 s after it asked it to close, and the Store counts that as a hang (CLAUDE.md §2.82). The watcher runs from the
/// package too, so a close request ends its watch at once (<see cref="CloseRequested"/>), whatever it was doing.
/// </para>
/// <para>
/// <b>The session's state</b> follows the tray icon's rule (<see cref="EndSessionState"/>): a question starts an end, an end
/// called off clears it, an end announced without a question counts. Kept on the window's thread, published through a
/// volatile field for the watcher's thread.
/// </para>
/// </remarks>
public sealed class CrashWatchWindow : IDisposable
{
    /// <summary>
    /// The window's name: its thread is <c>BetterClipboard.Crash Watch</c>, its title <c>BetterClipboard Crash Watch</c>.
    /// Not called <c>Name</c>: the translation guards' source scanner follows constants by their bare name across files,
    /// and a constant <c>Name</c> was taken for <c>icon.Name</c> in the group icon picker.
    /// </summary>
    private const string WindowName = "Crash Watch";

    /// <summary>The window and its message loop.</summary>
    private readonly MessageWindowThread window;

    /// <summary>Set when Windows or another program asks the watcher to close; never reset.</summary>
    private readonly ManualResetEvent closeRequested = new(initialState: false);

    /// <summary>What the window has heard of an end of the session or of this app. Window thread only.</summary>
    private EndSessionState state;

    /// <summary><see cref="EndSessionState.Ending"/> of <see cref="state"/>, for other threads.</summary>
    private volatile bool ending;

    /// <summary>How many times the PC resumed from sleep or hibernation since the window was made.</summary>
    private int resumes;

    /// <summary>What asked the watcher to close, for its log (<see cref="CloseReason"/>), or <see langword="null"/>.</summary>
    private volatile string? closeReason;

    /// <summary>Creates the window on a thread of its own and starts listening.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">The window could not be created.</exception>
    public CrashWatchWindow()
    {
        window = new MessageWindowThread(WindowName, messageOnly: false);
        window.MessageHandler = OnMessage;
    }

    /// <summary>Set when Windows or a program asks the watcher to close (a sign-out, a shutdown, a package update, <c>WM_CLOSE</c>).</summary>
    public WaitHandle CloseRequested => closeRequested;

    /// <summary>What asked the watcher to close, in English, for its log; <see langword="null"/> while nothing did.</summary>
    public string? CloseReason => closeReason;

    /// <summary>
    /// Whether the session is ending, or Windows asked whether it may end it or this app (and has not called that off):
    /// then nothing is ended as frozen, and nothing is started again. Also true while Windows shuts down
    /// (<c>SM_SHUTTINGDOWN</c>), which a process that Windows did not ask yet already sees.
    /// </summary>
    public bool SessionEnding => ending || GetSystemMetrics(SM_SHUTTINGDOWN) != 0;

    /// <summary>How many times the PC resumed from sleep or hibernation since the window was made.</summary>
    public int ResumeCount => Volatile.Read(ref resumes);

    /// <summary>The window's handle (tests post messages to it).</summary>
    internal nint Handle => window.Handle;

    /// <summary>Closes the window and ends its thread.</summary>
    public void Dispose()
    {
        window.Dispose();
        closeRequested.Dispose();
    }

    /// <summary>Handles the messages the watcher cares about; every other one goes to <c>DefWindowProc</c>.</summary>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its wParam.</param>
    /// <param name="lParam">Its lParam.</param>
    /// <returns>The answer for a handled message, or <see langword="null"/> for <c>DefWindowProc</c>'s.</returns>
    private nint? OnMessage(uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_QUERYENDSESSION:
                state = state.After(message, wParam, lParam);
                ending = state.Ending;

                // Yes: the watcher never keeps Windows from ending anything; it only learns that an end is coming.
                return 1;

            case WM_ENDSESSION:
                state = state.After(message, wParam, lParam);
                ending = state.Ending;
                if (wParam != 0)
                {
                    // The end goes ahead: for this app alone (a package update or removal), or for the whole session.
                    RequestClose((lParam & ENDSESSION_CLOSEAPP) != 0 ? "Windows closes the app (WM_ENDSESSION for this app alone)" : "the session ends");
                }

                return 0;

            case WM_CLOSE:
                // A program that closes every window of the process (the Restart Manager's last resort). MessageWindowThread
                // keeps the window; the watch ends instead.
                RequestClose("WM_CLOSE");
                return 0;

            case WM_POWERBROADCAST when wParam == PBT_APMRESUMESUSPEND || wParam == PBT_APMRESUMEAUTOMATIC:
                // Both come after one wake (the automatic one always, the other when a user is there): each gives the app
                // a new minute, which costs nothing.
                Interlocked.Increment(ref resumes);
                return null;

            default:
                return null;
        }
    }

    /// <summary>Notes the first reason and sets <see cref="CloseRequested"/>.</summary>
    /// <param name="reason">What asked, in English.</param>
    private void RequestClose(string reason)
    {
        closeReason ??= reason;
        closeRequested.Set();
    }
}
