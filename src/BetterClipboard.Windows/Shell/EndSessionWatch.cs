using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// What one top-level window has heard of Windows ending this app or the whole session: the state
/// <see cref="EndSessionWatch"/> keeps, and its rule as a pure function (<see cref="After"/>).
/// </summary>
/// <param name="Ending">
/// Windows asked whether this app or the session may end (<c>WM_QUERYENDSESSION</c>), or announced that it ends
/// (<c>WM_ENDSESSION</c> with wParam nonzero), and has not called it off since (<c>WM_ENDSESSION</c> with wParam 0).
/// </param>
/// <param name="AppAlone">
/// The last of those messages carried <c>ENDSESSION_CLOSEAPP</c>: this app alone is to close (a package update or removal,
/// an installer that uses the Restart Manager), not the session (a sign-out, a shutdown).
/// </param>
public readonly record struct EndSessionState(bool Ending, bool AppAlone)
{
    /// <summary>
    /// The state after one more message reached the window. Only the two end-session messages change it; every other message,
    /// <c>WM_CLOSE</c> included, leaves it as it was.
    /// </summary>
    /// <param name="message">The window message.</param>
    /// <param name="wParam">Its wParam (for <c>WM_ENDSESSION</c>: nonzero when the end goes ahead).</param>
    /// <param name="lParam">Its lParam (the <c>ENDSESSION_*</c> flags).</param>
    /// <returns>The new state.</returns>
    /// <remarks>
    /// <para>
    /// <b>A <c>WM_CLOSE</c> is not Windows ending anything:</b> it is also what the window's close button, Alt+F4 and
    /// <c>taskkill</c> send, so it says nothing about who closes; the question that comes before it does.
    /// </para>
    /// <para>
    /// <b>A <c>WM_ENDSESSION</c> without a question</b> (a forced end, where Windows may skip the question) still counts:
    /// the end is announced, and the window may close on it.
    /// </para>
    /// </remarks>
    public EndSessionState After(uint message, nint wParam, nint lParam) => message switch
    {
        WM_QUERYENDSESSION => new EndSessionState(true, (lParam & ENDSESSION_CLOSEAPP) != 0),

        // wParam 0: another app (or the user, in Windows' "these apps are blocking" screen) called the end off; the window
        // stays, and a later close is the user's again.
        WM_ENDSESSION when wParam == 0 => default,
        WM_ENDSESSION => new EndSessionState(true, (lParam & ENDSESSION_CLOSEAPP) != 0),
        _ => this,
    };

    /// <summary>
    /// What two windows of one app heard together: this state when it heard Windows end something, otherwise
    /// <paramref name="other"/>'s.
    /// </summary>
    /// <param name="other">What another window of the app heard (the tray icon's hidden window, for the clipboard panel).</param>
    /// <returns>
    /// This state while <see cref="Ending"/>; otherwise <paramref name="other"/>, unchanged (so its
    /// <see cref="AppAlone"/> comes with it).
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Why merge.</b> Windows asks the question of each top-level window in turn, and may close one window before it asked
    /// it: during a package update the clipboard panel's close came about 2 ms after the tray icon's window had answered
    /// [verified 2026-12-13, CLAUDE.md §2.82]. Whichever window heard it first speaks for the app.
    /// </para>
    /// <para>
    /// <b>This one first.</b> When both heard something, the closing window's own state wins: it is the newest word on that
    /// window, and the two can differ only while one window has not heard yet.
    /// </para>
    /// </remarks>
    public EndSessionState Or(EndSessionState other) => Ending ? this : other;
}

/// <summary>
/// Tells whether a window was closed by Windows ending this app or the session (an update or removal of the Microsoft
/// Store edition, an installer, a sign-out) rather than by the user, by subclassing it (comctl32 <c>SetWindowSubclass</c>)
/// and noting <c>WM_QUERYENDSESSION</c> and <c>WM_ENDSESSION</c> before the window's own procedure sees them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> WinUI closes its windows when Windows ends the app: a window's <c>Closed</c> event then looks exactly like
/// the user's close button. The first start's language picker counts its close button as an answer, so an update or removal
/// that came while it showed answered the question for the user, and the next start never asked again [verified 2026-12-05
/// on Windows 11 26200 with the Store edition: <c>LanguageChosen</c> was saved true by <c>Add-AppxPackage
/// -ForceApplicationShutdown</c>, CLAUDE.md §2.82]. Windows asks <c>WM_QUERYENDSESSION</c> of every top-level window before
/// it ends anything, so a window that heard the question closes for Windows, not for the user (<see cref="IsEnding"/>).
/// </para>
/// <para>
/// <b>Order.</b> The subclass procedure runs in front of the window's own: the state is updated first, and only then is the
/// message passed on, so a <c>Closed</c> handler that WinUI raises while handling it already reads the new state.
/// </para>
/// <para>
/// <b>Lifetime and threading.</b> Create and dispose on the window's thread (subclassing is per thread; another thread's
/// window refuses it). The native side holds only a function pointer, so the delegate is kept in a field for as long as the
/// subclass exists; the subclass is removed by <see cref="Dispose"/> or when the window is destroyed
/// (<c>WM_NCDESTROY</c>), whichever comes first. Every message is passed on unchanged: the window's answers (agreeing to
/// close, for one) stay its own. The state is read with <see cref="Volatile"/>, so another thread may read it too.
/// </para>
/// </remarks>
public sealed partial class EndSessionWatch : IDisposable
{
    /// <summary>
    /// <c>ERROR_INVALID_WINDOW_HANDLE</c> (1400): the <see cref="Win32Exception.NativeErrorCode"/> of a watch refused because
    /// its window no longer exists.
    /// </summary>
    public const int ErrorInvalidWindowHandle = 1400;

    /// <summary>
    /// <c>ERROR_WINDOW_OF_OTHER_THREAD</c> (1408): the <see cref="Win32Exception.NativeErrorCode"/> of a watch refused because
    /// its window belongs to another thread (create the watch on the window's own thread).
    /// </summary>
    public const int ErrorWindowOfOtherThread = 1408;

    /// <summary><c>WM_NCDESTROY</c>: the last message a window gets; the subclass must go with it.</summary>
    private const uint WM_NCDESTROY = 0x0082;

    /// <summary>The subclass id: one watch per window (another class's subclasses use their own ids).</summary>
    private const nuint SubclassId = 0xB0C6;

    /// <summary><see cref="EndSessionState.Ending"/> as a bit of <see cref="bits"/>.</summary>
    private const int EndingBit = 1;

    /// <summary><see cref="EndSessionState.AppAlone"/> as a bit of <see cref="bits"/>.</summary>
    private const int AppAloneBit = 2;

    private readonly nint hwnd;

    /// <summary>The window procedure, kept alive here: comctl32 holds only <see cref="procPointer"/>.</summary>
    private readonly SubclassProc proc;
    private readonly nint procPointer;

    /// <summary>The state as two bits, so it can be read and written atomically from any thread.</summary>
    private int bits;

    /// <summary>Whether the subclass is installed (cleared by <see cref="Remove"/>).</summary>
    private bool installed;

    /// <summary>Subclasses <paramref name="hwnd"/>.</summary>
    /// <param name="hwnd">A top-level window of the calling thread.</param>
    /// <exception cref="Win32Exception">
    /// The subclass could not be installed: the window is gone (<see cref="Win32Exception.NativeErrorCode"/>
    /// <see cref="ErrorInvalidWindowHandle"/>), it belongs to another thread (<see cref="ErrorWindowOfOtherThread"/>), or
    /// comctl32 refused it (the error it reported).
    /// </exception>
    public EndSessionWatch(nint hwnd)
    {
        // Checked here rather than left to comctl32: its documentation only warns that subclassing across threads does not
        // work, so the refusal is made explicit, with an error that says why.
        uint owner = GetWindowThreadProcessId(hwnd, out _);
        if (owner == 0)
        {
            throw new Win32Exception(ErrorInvalidWindowHandle, "Watching the window for Windows' end of the session failed: the window is gone.");
        }

        if (owner != GetCurrentThreadId())
        {
            throw new Win32Exception(ErrorWindowOfOtherThread, "Watching the window for Windows' end of the session failed: the window belongs to another thread.");
        }

        this.hwnd = hwnd;
        proc = WindowProc;
        procPointer = Marshal.GetFunctionPointerForDelegate(proc);
        if (!SetWindowSubclass(hwnd, procPointer, SubclassId, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Watching the window for Windows' end of the session failed.");
        }

        installed = true;
    }

    /// <summary>What the window has heard so far (any thread).</summary>
    public EndSessionState State
    {
        get
        {
            int now = Volatile.Read(ref bits);
            return new EndSessionState((now & EndingBit) != 0, (now & AppAloneBit) != 0);
        }
    }

    /// <summary>
    /// Whether Windows is ending this app or the session (it asked, and has not called it off): a close of the window now is
    /// Windows', not the user's.
    /// </summary>
    public bool IsEnding => State.Ending;

    /// <summary>Whether that end is this app's alone (<c>ENDSESSION_CLOSEAPP</c>: an update, a removal, an installer).</summary>
    public bool ClosesThisAppAlone => State.AppAlone;

    /// <summary>Removes the subclass (idempotent); the window keeps working with its own procedure, and the state stays readable.</summary>
    public void Dispose() => Remove();

    /// <summary>The window procedure in front of the window's own.</summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Message data.</param>
    /// <param name="lParam">Message data.</param>
    /// <param name="id">The subclass id.</param>
    /// <param name="refData">Unused reference data.</param>
    /// <returns>The window's own answer (every message is passed on).</returns>
    private nint WindowProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint refData)
    {
        if (message == WM_NCDESTROY)
        {
            // The window is going: the subclass must be removed here (comctl32's documented order: remove, then pass the
            // message on), or comctl32 would keep calling a procedure whose owner may be collected.
            Remove();
            return DefSubclassProc(window, message, wParam, lParam);
        }

        // First the state, then the window: WinUI may close the window while it handles the message, and its Closed
        // handler must already see that Windows asked. Never throws into user32: the rule is arithmetic on two bits.
        if (message is WM_QUERYENDSESSION or WM_ENDSESSION)
        {
            try
            {
                var next = State.After(message, wParam, lParam);
                Volatile.Write(ref bits, (next.Ending ? EndingBit : 0) | (next.AppAlone ? AppAloneBit : 0));
            }
            catch (Exception ex)
            {
                AppLog.Error("Noting Windows' end of the session on a window failed.", ex);
            }
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    /// <summary>Uninstalls the subclass once; failures are logged (the window may already be gone).</summary>
    private void Remove()
    {
        if (!installed)
        {
            return;
        }

        installed = false;
        if (!RemoveWindowSubclass(hwnd, procPointer, SubclassId))
        {
            AppLog.Warn($"Removing a window's end-of-session watch failed (error {Marshal.GetLastPInvokeError()}).");
        }
    }

    /// <summary>comctl32's <c>SUBCLASSPROC</c>.</summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Message data.</param>
    /// <param name="lParam">Message data.</param>
    /// <param name="id">The subclass id.</param>
    /// <param name="refData">Reference data given to <c>SetWindowSubclass</c>.</param>
    /// <returns>The message's result.</returns>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint refData);

    /// <summary>Installs a subclass procedure (comctl32 5.8+, present in every supported Windows).</summary>
    /// <param name="window">A window of the calling thread.</param>
    /// <param name="subclassProc">The procedure (a function pointer from <see cref="Marshal.GetFunctionPointerForDelegate{TDelegate}(TDelegate)"/>).</param>
    /// <param name="id">The subclass id.</param>
    /// <param name="refData">Reference data passed back to the procedure.</param>
    /// <returns><see langword="true"/> on success; <see langword="false"/> for another thread's window or a destroyed one.</returns>
    [LibraryImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint window, nint subclassProc, nuint id, nuint refData);

    /// <summary>Calls the next procedure in the window's subclass chain (finally the window's own).</summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Message data.</param>
    /// <param name="lParam">Message data.</param>
    /// <returns>The message's result.</returns>
    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    /// <summary>Removes a subclass procedure installed by <see cref="SetWindowSubclass"/>.</summary>
    /// <param name="window">The window.</param>
    /// <param name="subclassProc">The procedure's function pointer.</param>
    /// <param name="id">The subclass id.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint window, nint subclassProc, nuint id);
}
