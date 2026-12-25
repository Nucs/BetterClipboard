using System.ComponentModel;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>Who closed a window, as <see cref="WindowCloseWatch"/> tells it.</summary>
public enum WindowCloseSource
{
    /// <summary>
    /// The watch saw no close: read outside a close message (a programming error: read it while the window closes), or the
    /// close came through a path the watch does not stand in (another subclass that raised the close before the watch saw
    /// the message). The caller decides; the panel then does what it always did, which is the user's way.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The person at the PC: the window's close button, Alt+F4, the system menu's Close, a screen reader's or a script's
    /// UI Automation <c>WindowPattern.Close</c> (all of them a <c>WM_SYSCOMMAND</c>/<c>SC_CLOSE</c> of the window's own
    /// thread, or a <c>WM_CLOSE</c> while Alt+F4 is held).
    /// </summary>
    User = 1,

    /// <summary>
    /// Another program asked the window to close: Task Manager's <em>End task</em> (it sends <c>SC_CLOSE</c> from its own
    /// process, then ends the process with exit code 1 once the windows are gone, or logs an Application Hang and ends it
    /// when they stay), <c>taskkill</c> without <c>/F</c>, a script's <c>CloseMainWindow</c> or <c>WinClose</c> (each posts
    /// <c>WM_CLOSE</c>). Such a close must be let through: refusing it is a hang. A close that comes while Windows is ending
    /// the app or the session reads like this too, and is <see cref="Windows"/> once <see cref="WindowCloseWatch.Attribute"/>
    /// has weighed what the app heard.
    /// </summary>
    OtherProgram = 2,

    /// <summary>
    /// Windows closed the window while it ends this app (a package update or removal, an installer through the Restart
    /// Manager) or the whole session (a sign-out, a shutdown): it asked <c>WM_QUERYENDSESSION</c> before, and has not called
    /// the end off. <see cref="WindowCloseWatch.Classify"/> never answers it, since the close message alone does not show it;
    /// <see cref="WindowCloseWatch.Attribute"/> does, from an <see cref="EndSessionState"/>. Such a close must be let
    /// through: Windows ends a process that stays about 30 s later, and the Microsoft Store counts that as a hang.
    /// </summary>
    Windows = 3,
}

/// <summary>
/// Tells a window's close by the person at the PC (<see cref="WindowCloseSource.User"/>) from a close another program asked
/// for (<see cref="WindowCloseSource.OtherProgram"/>), by subclassing the window (comctl32 <c>SetWindowSubclass</c>) and
/// noting which close message it is handling, together with whether that message came from another thread.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The clipboard panel answers a close by going away and staying alive (CLAUDE.md §2.27): its window is cloaked,
/// never destroyed. That is right for Alt+F4, and a hang for Task Manager's <em>End task</em>, which waits about 0.75 s for
/// the windows to be destroyed, then logs Application Hang (event 1002) and ends the process [verified 2026-12-13 on Windows
/// 11 26200 with the Microsoft Store edition 1.2.15.0, CLAUDE.md §2.82]. The Store counts those events as hangs. With this
/// watch the panel refuses only the user's close, and lets every other program's through (and BetterClipboard exits).
/// </para>
/// <para>
/// <b>How the two are told apart</b> [verified with a probe in the same desktop]: Task Manager <em>sends</em>
/// <c>WM_SYSCOMMAND</c>/<c>SC_CLOSE</c> from its own process, and <c>DefWindowProc</c> answers it with a nested
/// <c>WM_CLOSE</c>; <c>InSendMessageEx</c> reads <c>ISMEX_SEND</c> in both, because the thread is still inside another
/// thread's message. Alt+F4, the system menu and UI Automation's Close arrive as a <c>SC_CLOSE</c> of the window's own thread
/// (posted, or sent by <c>DefWindowProc</c> itself), which reads <c>ISMEX_NOSEND</c>. <c>taskkill</c> without <c>/F</c> and
/// <c>CloseMainWindow</c> <em>post</em> a bare <c>WM_CLOSE</c>: no <c>SC_CLOSE</c> around it, and no Alt+F4 held. The rule
/// is <see cref="Classify"/>.
/// </para>
/// <para>
/// <b>Windows' own closes.</b> During a package update a close reaches the panel about 2 ms after the app agreed to
/// Windows' <c>WM_QUERYENDSESSION</c>, and it reads as another program's [verified 2026-12-13 with the Store edition
/// 1.2.17.0: <c>Add-AppxPackage -ForceApplicationShutdown</c>]. The close message alone cannot tell it from
/// <c>taskkill</c>'s; what the app heard before can (<see cref="EndSessionWatch"/>, and the tray icon's record of the
/// question). <see cref="Attribute"/> weighs the two: while Windows is ending the app or the session, a close is
/// <see cref="WindowCloseSource.Windows"/> whatever it looks like, and is never refused.
/// </para>
/// <para>
/// <b>Order.</b> The subclass procedure runs in front of the window's own and of every subclass installed before it (comctl32
/// calls the newest first): install the watch after the code that raises the close (WinUI's <c>AppWindow.Closing</c>), so
/// the frames are counted when the close is raised. Should another subclass raise it first, <c>InSendMessageEx</c> is still
/// read live, and a close from another thread is still told; only a posted <c>WM_CLOSE</c> then reads
/// <see cref="WindowCloseSource.Unknown"/>.
/// </para>
/// <para>
/// <b>Lifetime and threading.</b> Create, read and dispose on the window's thread (subclassing is per thread, and
/// <c>InSendMessageEx</c> answers for the calling thread). The native side holds only a function pointer, so the delegate is
/// kept in a field for as long as the subclass exists; the subclass is removed by <see cref="Dispose"/> or when the window
/// is destroyed (<c>WM_NCDESTROY</c>), whichever comes first. Every message is passed on unchanged: the window's own answers
/// stay its own.
/// </para>
/// </remarks>
public sealed partial class WindowCloseWatch : IDisposable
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

    /// <summary>
    /// The subclass id. comctl32 tells subclasses apart by procedure and id together, so watches never replace each other;
    /// an id of its own (<see cref="EndSessionWatch"/> uses 0xB0C6) keeps the two apart when a window carries both.
    /// </summary>
    private const nuint SubclassId = 0xB0C7;

    private readonly nint hwnd;

    /// <summary>The window procedure, kept alive here: comctl32 holds only <see cref="procPointer"/>.</summary>
    private readonly SubclassProc proc;
    private readonly nint procPointer;

    /// <summary>Whether Alt+F4 is held, as the window's thread saw the keyboard for the message it handles now.</summary>
    private readonly Func<bool> altF4Held;

    /// <summary>
    /// How many <c>WM_SYSCOMMAND</c>/<c>SC_CLOSE</c> messages the window is inside of right now (window thread only; a count,
    /// not a flag, so a close nested in a close still reads right).
    /// </summary>
    private int systemCloseFrames;

    /// <summary>How many <c>WM_CLOSE</c> messages the window is inside of right now (window thread only).</summary>
    private int closeMessageFrames;

    /// <summary>Whether the subclass is installed (cleared by <see cref="Remove"/>).</summary>
    private bool installed;

    /// <summary>Subclasses <paramref name="hwnd"/>, reading Alt+F4 from the thread's keyboard state.</summary>
    /// <param name="hwnd">A top-level window of the calling thread.</param>
    /// <exception cref="Win32Exception">
    /// The subclass could not be installed: the window is gone (<see cref="Win32Exception.NativeErrorCode"/>
    /// <see cref="ErrorInvalidWindowHandle"/>), it belongs to another thread (<see cref="ErrorWindowOfOtherThread"/>), or
    /// comctl32 refused it (the error it reported).
    /// </exception>
    public WindowCloseWatch(nint hwnd)
        : this(hwnd, AltF4HeldNow)
    {
    }

    /// <summary>Subclasses <paramref name="hwnd"/> with a probe of its own for Alt+F4 (tests).</summary>
    /// <param name="hwnd">A top-level window of the calling thread.</param>
    /// <param name="altF4Held">
    /// Answers whether Alt+F4 is held for the message the window's thread handles now; asked only for a close that is
    /// neither from another thread nor inside a <c>SC_CLOSE</c>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="altF4Held"/> is <see langword="null"/>.</exception>
    /// <exception cref="Win32Exception">As for <see cref="WindowCloseWatch(nint)"/>.</exception>
    internal WindowCloseWatch(nint hwnd, Func<bool> altF4Held)
    {
        ArgumentNullException.ThrowIfNull(altF4Held);

        // Checked here rather than left to comctl32: its documentation only warns that subclassing across threads does not
        // work, so the refusal is made explicit, with an error that says why.
        uint owner = GetWindowThreadProcessId(hwnd, out _);
        if (owner == 0)
        {
            throw new Win32Exception(ErrorInvalidWindowHandle, "Watching who closes the window failed: the window is gone.");
        }

        if (owner != GetCurrentThreadId())
        {
            throw new Win32Exception(ErrorWindowOfOtherThread, "Watching who closes the window failed: the window belongs to another thread.");
        }

        this.hwnd = hwnd;
        this.altF4Held = altF4Held;
        proc = WindowProc;
        procPointer = Marshal.GetFunctionPointerForDelegate(proc);
        if (!SetWindowSubclass(hwnd, procPointer, SubclassId, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Watching who closes the window failed.");
        }

        installed = true;
    }

    /// <summary>
    /// Who is closing the window now. Read it on the window's thread while the window handles its close (inside
    /// WinUI's <c>AppWindow.Closing</c>); read anywhere else, it answers <see cref="WindowCloseSource.Unknown"/>, or
    /// <see cref="WindowCloseSource.OtherProgram"/> inside another thread's message.
    /// </summary>
    public WindowCloseSource Source =>
        Classify(SentFromAnotherThread(), systemCloseFrames > 0, closeMessageFrames > 0, altF4Held());

    /// <summary>The rule: who closes the window, from what the window's thread is handling.</summary>
    /// <param name="sentFromAnotherThread">
    /// The thread is inside a message another thread sent it (<c>InSendMessageEx</c>): another program (Task Manager sends
    /// its <c>SC_CLOSE</c>), whatever the message.
    /// </param>
    /// <param name="inSystemClose">The window is inside a <c>WM_SYSCOMMAND</c>/<c>SC_CLOSE</c> of its own thread.</param>
    /// <param name="inCloseMessage">The window is inside a <c>WM_CLOSE</c>.</param>
    /// <param name="altF4Held">Alt and F4 are down for the message the thread handles now.</param>
    /// <returns>
    /// <see cref="WindowCloseSource.OtherProgram"/> for anything another thread sent; <see cref="WindowCloseSource.Unknown"/>
    /// outside a close; <see cref="WindowCloseSource.User"/> for a close inside the thread's own <c>SC_CLOSE</c>, or one
    /// while Alt+F4 is held; <see cref="WindowCloseSource.OtherProgram"/> for a bare <c>WM_CLOSE</c> (posted by
    /// <c>taskkill</c>, <c>CloseMainWindow</c>, a script).
    /// </returns>
    /// <remarks>
    /// The order matters. Another thread's message is checked first: Task Manager's <c>SC_CLOSE</c> looks exactly like the
    /// system menu's but for that. A bare <c>WM_CLOSE</c> of the window's own thread is another program's unless Alt+F4 is
    /// held, because the user's own ways to close all come through <c>SC_CLOSE</c> (Alt+F4 does too, through
    /// <c>DefWindowProc</c>; the key check covers a framework that turns Alt+F4 into a <c>WM_CLOSE</c> itself).
    /// </remarks>
    public static WindowCloseSource Classify(bool sentFromAnotherThread, bool inSystemClose, bool inCloseMessage, bool altF4Held)
    {
        if (sentFromAnotherThread)
        {
            return WindowCloseSource.OtherProgram;
        }

        if (!inSystemClose && !inCloseMessage)
        {
            return WindowCloseSource.Unknown;
        }

        if (inSystemClose || altF4Held)
        {
            return WindowCloseSource.User;
        }

        return WindowCloseSource.OtherProgram;
    }

    /// <summary>
    /// Who closes the window, weighing what the watch saw of the close (<paramref name="seen"/>) against what the app heard
    /// of Windows ending it (<paramref name="heard"/>): while Windows is ending the app or the session, the close is
    /// Windows'.
    /// </summary>
    /// <param name="seen">What <see cref="Classify"/> made of the close message (<see cref="Source"/>).</param>
    /// <param name="heard">
    /// What the app's windows heard of Windows' end: the closing window's own <see cref="EndSessionWatch.State"/>, merged with
    /// what its other windows heard (<see cref="EndSessionState.Or"/>), since Windows asks the windows one by one and the
    /// close may come to a window that was not asked yet.
    /// </param>
    /// <returns>
    /// <see cref="WindowCloseSource.Windows"/> while <paramref name="heard"/> says Windows is ending something, whatever the
    /// close looked like; otherwise <paramref name="seen"/>, unchanged.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Ending wins, also over <see cref="WindowCloseSource.User"/>.</b> A close Windows makes while it ends the app need not
    /// look like another program's: a framework may turn it into a <c>SC_CLOSE</c> of the window's own thread, which reads as
    /// the user's. Refusing it would keep the process alive until Windows ends it as hung, which the Microsoft Store counts.
    /// An Alt+F4 that lands in the same second exits BetterClipboard a moment before Windows would have ended it anyway.
    /// </para>
    /// <para>
    /// <b>Called off, the user's again.</b> Windows sends <c>WM_ENDSESSION</c> with wParam 0 when the end is called off
    /// (another app refused, or the user cancelled a sign-out): <see cref="EndSessionState.After"/> then answers
    /// <see langword="default"/>, and a later close is weighed by what it looks like.
    /// </para>
    /// </remarks>
    public static WindowCloseSource Attribute(WindowCloseSource seen, EndSessionState heard) =>
        heard.Ending ? WindowCloseSource.Windows : seen;

    /// <summary>
    /// Whether a window that only goes away for its user (the clipboard panel) lets a close go, by who closes it
    /// (<see cref="Attribute"/>'s answer): Windows' and another program's close always go through; the user's, and one that
    /// cannot be placed, may be refused.
    /// </summary>
    /// <param name="closer">Who closes the window, as <see cref="Attribute"/> weighed it.</param>
    /// <returns>
    /// <see langword="true"/> for <see cref="WindowCloseSource.Windows"/> and <see cref="WindowCloseSource.OtherProgram"/>: the
    /// close is not cancelled and the window is destroyed; <see langword="false"/> for <see cref="WindowCloseSource.User"/>
    /// and <see cref="WindowCloseSource.Unknown"/>, which the window may turn into its own way of going away.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>Why it may never refuse another program.</b> Task Manager's <em>End task</em> sends the window <c>SC_CLOSE</c> and
    /// logs Application Hang 1002 for a window still there about 0.75 s later, before it ends the process; the Microsoft Store
    /// counts that report as a hang of the app. Version 1.2.15.0 put its panel away for every close but its own exit's, so
    /// each <em>End task</em>, also with only the tray icon showing, became a hang in the Store's data (reproduced
    /// 2026-12-21 for the report of 2026-12-19). A window that stays for Windows' own close is ended about 30 s later as hung,
    /// which the Store counts the same way.
    /// </para>
    /// <para>
    /// <b>Unknown counts as the user's</b>, as every close did before 2026-12-13: a way to close not met so far is logged
    /// by the window rather than ending the app by surprise.
    /// </para>
    /// <para>
    /// One rule for the panel and for the tests that hold windows to it (<c>WindowCloseWatchTests</c>): a change here changes
    /// what both do.
    /// </para>
    /// </remarks>
    public static bool LetsGo(WindowCloseSource closer) => closer is WindowCloseSource.Windows or WindowCloseSource.OtherProgram;

    /// <summary>Removes the subclass (idempotent); the window keeps working with its own procedure.</summary>
    public void Dispose() => Remove();

    /// <summary>Whether the calling thread is inside a message another thread sent it, by any of the three ways to send.</summary>
    /// <returns><see langword="true"/> for <c>SendMessage</c>, <c>SendNotifyMessage</c> or <c>SendMessageCallback</c> from another thread.</returns>
    private static bool SentFromAnotherThread() =>
        (InSendMessageEx(0) & (ISMEX_SEND | ISMEX_NOTIFY | ISMEX_CALLBACK)) != 0;

    /// <summary>
    /// Whether Alt and F4 are both down as the thread saw the keyboard for its current message (<c>GetKeyState</c>, the
    /// state that travels with the message queue, not the keyboard's state now).
    /// </summary>
    /// <returns><see langword="true"/> while Alt+F4 is held.</returns>
    private static bool AltF4HeldNow() => GetKeyState(VK_F4) < 0 && GetKeyState((int)VK_MENU) < 0;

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

        // Windows keeps wParam's four low bits of a WM_SYSCOMMAND for itself: the command is compared without them.
        bool systemClose = message == WM_SYSCOMMAND && (wParam & SC_COMMAND_MASK) == SC_CLOSE;
        bool close = message == WM_CLOSE;
        if (!systemClose && !close)
        {
            return DefSubclassProc(window, message, wParam, lParam);
        }

        // Counted around the rest of the chain, so code that runs while the window handles the close (AppWindow.Closing)
        // reads it; taken off in finally, so a close that ended in an exception leaves no stale frame behind.
        if (systemClose)
        {
            systemCloseFrames++;
        }
        else
        {
            closeMessageFrames++;
        }

        try
        {
            return DefSubclassProc(window, message, wParam, lParam);
        }
        finally
        {
            if (systemClose)
            {
                systemCloseFrames--;
            }
            else
            {
                closeMessageFrames--;
            }
        }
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
            AppLog.Warn($"Removing a window's close watch failed (error {Marshal.GetLastPInvokeError()}).");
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
