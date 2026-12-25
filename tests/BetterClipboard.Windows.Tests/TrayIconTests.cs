using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for how the tray icon gets into the notification area (<see cref="TrayIcon"/>), and for Windows' request to close
/// the app that its hidden window hears, against a stand-in for Explorer's <c>Shell_NotifyIcon</c>: no icon ever reaches the
/// real notification area.
/// </summary>
/// <remarks>
/// <para>
/// The case the first tests guard (CLAUDE.md §6, 2026-11-13): a busy Explorer answers <c>NIM_ADD</c> with FALSE although it
/// adds the icon. Before the fix the icon was never set up for version-4 callbacks, so clicks and the menu did nothing.
/// </para>
/// <para>
/// The close requests (CLAUDE.md §2.82): before a package update or removal Windows sends <c>WM_QUERYENDSESSION</c> and
/// <c>WM_ENDSESSION</c> as these tests do, and ends a process that stays about 30 s later, which the Microsoft Store counts
/// as a hang. A <c>WM_CLOSE</c> to the icon's window counts as the same request.
/// </para>
/// </remarks>
public sealed class TrayIconTests
{
    /// <summary>The <c>NIM_*</c> commands, as the tray sends them.</summary>
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;

    /// <summary>An icon file that does not exist: the icon then has no picture, which the stand-in does not mind.</summary>
    private static readonly string NoIcon = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", "no-icon.ico");

    /// <summary>
    /// <c>ENDSESSION_LOGOFF</c>, the lParam of <c>WM_ENDSESSION</c> at a sign-out: the whole session ends, not this app
    /// alone. Built at run time: an <see cref="nint"/> constant cannot hold a value past <see cref="int.MaxValue"/>.
    /// </summary>
    private static readonly nint EndSessionLogoff = new(0x8000_0000L);

    /// <summary>Explorer accepts the icon at once: added, then set up for version-4 callbacks, nothing else.</summary>
    [Fact]
    public void Add_Accepted_IsSetUpAtOnce()
    {
        var shell = new FakeShell((_, _) => true);
        using (new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30)))
        {
            Assert.Equal(new[] { Add, SetVersion }, shell.Calls());
        }

        Assert.Equal(Delete, shell.Calls()[^1]);
    }

    /// <summary>
    /// Explorer answers the add with FALSE but has the icon (it answered late): a modify finds it, the icon is set up for
    /// version-4 callbacks, and later calls that need an icon in place (a tooltip, the removal) are made.
    /// </summary>
    [Fact]
    public void Add_RefusedButThere_IsSetUp()
    {
        var shell = new FakeShell((message, _) => message != Add);
        using (var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30)))
        {
            Assert.Equal(new[] { Add, Modify, SetVersion }, shell.Calls());
            tray.SetTooltip("BC-TEST tooltip");
            Assert.True(shell.WaitFor(calls => calls.Count(m => m == Modify) == 2));
        }

        Assert.Equal(Delete, shell.Calls()[^1]);
    }

    /// <summary>
    /// Explorer refuses the icon and does not have it (not running yet, or hung): the tray tries again on its timer until
    /// Explorer takes it, then sets it up; nothing that needs the icon is sent while it is not there.
    /// </summary>
    [Fact]
    public void Add_Refused_IsTriedAgainUntilAccepted()
    {
        // The first two adds are refused and the icon is not there; the third add is accepted.
        var shell = new FakeShell((message, nth) => message switch
        {
            Add => nth >= 3,
            Modify => false,
            _ => true,
        });
        using (new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30)))
        {
            Assert.True(shell.WaitFor(calls => calls.Contains(SetVersion)), string.Join(",", shell.Calls()));
            var calls = shell.Calls();
            Assert.Equal(3, calls.Count(m => m == Add));
            Assert.Equal(SetVersion, calls[^1]);

            // The timer stopped with the icon in place: no more adds come.
            Thread.Sleep(200);
            Assert.Equal(3, shell.Calls().Count(m => m == Add));
        }
    }

    /// <summary>
    /// A notification asked for while the icon is hidden (a silent restart's new process, before the hand-over) waits, and
    /// goes out once the icon shows; it is never lost and never shown twice.
    /// </summary>
    [Fact]
    public void Notification_WhileHidden_WaitsForTheIcon()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: true, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        tray.ShowNotification("BC-TEST title", "BC-TEST text", "bc-test");
        Sync(tray, shell);
        Assert.Equal(0, shell.Notifications());

        tray.Reveal();
        Assert.True(shell.WaitFor(_ => shell.Notifications() == 1));
        Sync(tray, shell);
        Assert.Equal(1, shell.Notifications());
    }

    /// <summary>
    /// Windows 11 keeps a notification on screen after its icon is deleted: orphaned, it never times out, a click on it
    /// reaches no one, and newer notifications wait behind it (the review of 2026-12-21: "the click does nothing", after
    /// copies that had shown one exited). So the icon's removal takes its notification down first, with <c>NIF_INFO</c>
    /// and no text, the documented way (Windows logged it as "Some toast notifications have been cleared", also for one
    /// it still held back); an icon that showed none goes as before, with the delete alone.
    /// </summary>
    [Fact]
    public void Dispose_AfterANotification_TakesItDownFirst()
    {
        var shell = new FakeShell((_, _) => true);
        var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        tray.ShowNotification("BC-TEST title", "BC-TEST text", "error-report");
        Assert.True(shell.WaitFor(_ => shell.Notifications() == 1));

        tray.Dispose();

        // Added and set up, the notification shown, then taken down, then the icon deleted.
        Assert.Equal([Add, SetVersion, Modify, Modify, Delete], shell.Calls());
        Assert.Equal(1, shell.Clears());

        var quiet = new FakeShell((_, _) => true);
        var plain = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, quiet.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        Assert.True(quiet.WaitFor(calls => calls.Contains(SetVersion)));

        plain.Dispose();

        Assert.Equal([Add, SetVersion, Delete], quiet.Calls());
        Assert.Equal(0, quiet.Clears());
    }

    /// <summary>
    /// A click on a notification shown with a tag raises that tag once (the budget warning opens Settings with it); a
    /// second click event for the same notification, and a click on one shown without a tag, raise nothing.
    /// </summary>
    [Fact]
    public void NotificationClick_RaisesItsTagOnce()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        var clicks = new List<string>();
        tray.NotificationClicked += (_, tag) =>
        {
            lock (clicks)
            {
                clicks.Add(tag);
            }
        };

        int selects = 0;
        tray.Invoked += (_, _) => Interlocked.Increment(ref selects);

        // The notification is shown before the clicks are sent: Windows reports clicks only on a notification it shows.
        tray.ShowNotification("BC-TEST title", "BC-TEST text", "history-budget");
        Assert.True(shell.WaitFor(_ => shell.Notifications() == 1));
        Click(tray);
        Click(tray);
        Barrier(tray, () => Volatile.Read(ref selects));
        lock (clicks)
        {
            Assert.Equal(["history-budget"], clicks);
        }

        tray.ShowNotification("BC-TEST plain", "BC-TEST no tag");
        Assert.True(shell.WaitFor(_ => shell.Notifications() == 2));
        Click(tray);
        Barrier(tray, () => Volatile.Read(ref selects));
        lock (clicks)
        {
            Assert.Single(clicks);
        }
    }

    /// <summary>
    /// Windows' request to close the app before a package update or removal (CLAUDE.md §2.82): the question is answered yes
    /// and closes nothing, the end of a whole session (sign-out) and an end called off are no request, the request raises
    /// <see cref="TrayIcon.CloseRequested"/> once (also when <c>WM_CLOSE</c> follows), and the icon's window stays: only the
    /// app's exit disposes it.
    /// </summary>
    [Fact]
    public void CloseRequest_FromWindows_RaisedOnce_WindowStays()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        var requests = new List<string>();
        tray.CloseRequested += (_, reason) =>
        {
            lock (requests)
            {
                requests.Add(reason);
            }
        };

        Assert.Equal(1, Send(tray.HostWindow, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 1, EndSessionLogoff));
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Null(tray.CloseRequest);
        lock (requests)
        {
            Assert.Empty(requests);
        }

        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 1, ENDSESSION_CLOSEAPP));
        Assert.Equal(0, Send(tray.HostWindow, WM_CLOSE, 0, 0));
        Assert.Equal("WM_ENDSESSION for this app alone", tray.CloseRequest);
        lock (requests)
        {
            Assert.Equal(["WM_ENDSESSION for this app alone"], requests);
        }

        // The window stays, and still handles Explorer's callbacks (a click on the icon).
        Assert.True(IsWindow(tray.HostWindow));
        int selects = 0;
        tray.Invoked += (_, _) => Interlocked.Increment(ref selects);
        Barrier(tray, () => Volatile.Read(ref selects));
    }

    /// <summary>
    /// A request that comes before anyone listens (to a silent restart's icon, while the new process still starts) waits in
    /// <see cref="TrayIcon.CloseRequest"/> for the subscriber, a later one is not raised again, and a handler that throws
    /// does not take the icon's window down with it.
    /// </summary>
    [Fact]
    public void CloseRequest_BeforeAnyoneListens_Waits_AndAFailingHandlerLeavesTheWindow()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: true, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        Assert.Equal(0, Send(tray.HostWindow, WM_CLOSE, 0, 0));
        Assert.Equal("WM_CLOSE", tray.CloseRequest);
        Assert.True(IsWindow(tray.HostWindow));

        int raised = 0;
        tray.CloseRequested += (_, _) => Interlocked.Increment(ref raised);
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 1, ENDSESSION_CLOSEAPP));
        Assert.Equal(0, Volatile.Read(ref raised));

        using var second = new TrayIcon(NoIcon, "BC-TEST", startHidden: true, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        second.CloseRequested += FailingCloseHandler;
        Assert.Equal(0, Send(second.HostWindow, WM_CLOSE, 0, 0));
        Assert.Equal("WM_CLOSE", second.CloseRequest);
        Assert.True(IsWindow(second.HostWindow));
    }

    /// <summary>
    /// What the icon's window heard of Windows ending the app or the session (<see cref="TrayIcon.EndSession"/>, CLAUDE.md
    /// §2.82): the question for this app alone, an end called off, a shutdown's and a sign-out's question (the session, not
    /// this app alone), and a <c>WM_CLOSE</c> that says nothing; the state is already set when
    /// <see cref="TrayIcon.CloseRequested"/> is raised, also for an end announced without a question, so a window Windows
    /// closes right after reads Windows' end.
    /// </summary>
    [Fact]
    public void EndSession_FollowsWindowsQuestion_AndIsSetBeforeTheRequest()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: false, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        EndSessionState? duringRequest = null;
        tray.CloseRequested += (_, _) => duringRequest = tray.EndSession;
        Assert.Equal(default(EndSessionState), tray.EndSession);

        // A package update's question: this app alone.
        Assert.Equal(1, Send(tray.HostWindow, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Equal(new EndSessionState(true, true), tray.EndSession);

        // Another app refused: called off, nothing is ending.
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Equal(default(EndSessionState), tray.EndSession);

        // A shutdown's question (lParam 0) and a sign-out's: the session ends, not this app alone; no close request.
        Assert.Equal(1, Send(tray.HostWindow, WM_QUERYENDSESSION, 0, 0));
        Assert.Equal(new EndSessionState(true, false), tray.EndSession);
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 0, 0));
        Assert.Equal(1, Send(tray.HostWindow, WM_QUERYENDSESSION, 0, EndSessionLogoff));
        Assert.Equal(new EndSessionState(true, false), tray.EndSession);
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 0, EndSessionLogoff));
        Assert.Equal(default(EndSessionState), tray.EndSession);
        Assert.Null(tray.CloseRequest);
        Assert.Null(duringRequest);

        // An end for this app announced without a question (Windows may skip it): set before the request is raised.
        Assert.Equal(0, Send(tray.HostWindow, WM_ENDSESSION, 1, ENDSESSION_CLOSEAPP));
        Assert.Equal("WM_ENDSESSION for this app alone", tray.CloseRequest);
        Assert.Equal(new EndSessionState(true, true), duringRequest);

        // A WM_CLOSE afterwards says nothing about Windows' end, and leaves the state as it was.
        Assert.Equal(0, Send(tray.HostWindow, WM_CLOSE, 0, 0));
        Assert.Equal(new EndSessionState(true, true), tray.EndSession);
    }

    /// <summary>
    /// A <c>WM_CLOSE</c> to the icon's window before any question (taskkill, a script) raises the close request and leaves
    /// <see cref="TrayIcon.EndSession"/> as it was: it is no word of Windows ending anything.
    /// </summary>
    [Fact]
    public void EndSession_AClose_SaysNothing()
    {
        var shell = new FakeShell((_, _) => true);
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: true, shell.Notify, retryAddInterval: TimeSpan.FromMilliseconds(30));
        Assert.Equal(0, Send(tray.HostWindow, WM_CLOSE, 0, 0));
        Assert.Equal("WM_CLOSE", tray.CloseRequest);
        Assert.Equal(default(EndSessionState), tray.EndSession);
    }

    /// <summary>A <see cref="TrayIcon.CloseRequested"/> handler that fails, as a buggy subscriber would.</summary>
    /// <param name="sender">The icon.</param>
    /// <param name="reason">What Windows sent.</param>
    /// <exception cref="InvalidOperationException">Always: the failure under test.</exception>
    private static void FailingCloseHandler(object? sender, string reason) =>
        throw new InvalidOperationException("BC-TEST handler failure");

    /// <summary>
    /// Sends a window a message the way Windows does (and waits for its answer, at most five seconds).
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its wParam.</param>
    /// <param name="lParam">Its lParam.</param>
    /// <returns>The window procedure's answer.</returns>
    internal static nint Send(nint window, uint message, nint wParam, nint lParam)
    {
        Assert.NotEqual(0, SendMessageTimeout(window, message, wParam, lParam, SMTO_ABORTIFHUNG, 5000, out nint result));
        return result;
    }

    /// <summary>Sends the tray window the click event Windows sends for a notification (version-4 callback).</summary>
    /// <param name="tray">The tray icon.</param>
    private static void Click(TrayIcon tray) =>
        Assert.True(PostMessage(tray.HostWindow, TrayIcon.CallbackMessage, 0, (nint)TrayIcon.NotificationClickEvent));

    /// <summary>
    /// Waits until the tray window has handled every message posted to it before: a posted select event (a left click on
    /// the icon, <c>NIN_SELECT</c> = <c>WM_USER</c>) comes after them in the window's queue, and its <c>Invoked</c> shows
    /// it was handled. (Work queued with <c>Post</c> is no barrier for posted messages: one wake-up runs all of it.)
    /// </summary>
    /// <param name="tray">The tray icon.</param>
    /// <param name="selects">How many select events were handled so far.</param>
    private static void Barrier(TrayIcon tray, Func<int> selects)
    {
        int before = selects();
        Assert.True(PostMessage(tray.HostWindow, TrayIcon.CallbackMessage, 0, 0x400));
        Assert.True(SpinWait.SpinUntil(() => selects() > before, TimeSpan.FromSeconds(5)));
    }

    /// <summary>
    /// Waits until the tray thread has run everything queued with <c>Post</c> before: a tooltip change is queued the same
    /// way, so once Explorer's stand-in sees it, every earlier action ran.
    /// </summary>
    /// <param name="tray">The tray icon.</param>
    /// <param name="shell">The stand-in.</param>
    private static void Sync(TrayIcon tray, FakeShell shell)
    {
        int before = shell.Calls().Length;
        tray.SetTooltip("BC-TEST sync " + before);
        Assert.True(shell.WaitFor(calls => calls.Length > before));
    }

    /// <summary>A stand-in for <c>Shell_NotifyIcon</c> that records each command and answers as the test says.</summary>
    /// <param name="answer">The answer to a command, given the command and how many times it came so far (this one included).</param>
    private sealed class FakeShell(Func<uint, int, bool> answer)
    {
        /// <summary><c>NIF_INFO</c>: the call shows a notification, or with no text takes it down.</summary>
        private const uint InfoFlag = 0x10;

        private readonly List<uint> calls = [];
        private int notifications;
        private int clears;

        /// <summary>The <c>Shell_NotifyIcon</c> stand-in; runs on the tray thread.</summary>
        /// <param name="message">The <c>NIM_*</c> command.</param>
        /// <param name="data">The icon data: only its flags and whether it carries a notification's text are looked at.</param>
        /// <returns>The test's answer.</returns>
        public bool Notify(uint message, NOTIFYICONDATAW data)
        {
            lock (calls)
            {
                calls.Add(message);
                if (message == Modify && (data.uFlags & InfoFlag) != 0)
                {
                    // With text it shows a notification; without, it takes the icon's notification down.
                    if (TrayIcon.HasInfoText(data))
                    {
                        notifications++;
                    }
                    else
                    {
                        clears++;
                    }
                }

                return answer(message, calls.Count(m => m == message));
            }
        }

        /// <summary>How many notifications were shown so far.</summary>
        /// <returns>The count.</returns>
        public int Notifications()
        {
            lock (calls)
            {
                return notifications;
            }
        }

        /// <summary>How many times a notification was taken down (<c>NIF_INFO</c> with no text).</summary>
        /// <returns>The count.</returns>
        public int Clears()
        {
            lock (calls)
            {
                return clears;
            }
        }

        /// <summary>The commands so far, in order.</summary>
        /// <returns>A copy.</returns>
        public uint[] Calls()
        {
            lock (calls)
            {
                return [.. calls];
            }
        }

        /// <summary>Waits (at most five seconds) until the commands so far satisfy a condition.</summary>
        /// <param name="condition">The condition.</param>
        /// <returns><see langword="true"/> when it held in time.</returns>
        public bool WaitFor(Func<uint[], bool> condition) => SpinWait.SpinUntil(() => condition(Calls()), TimeSpan.FromSeconds(5));
    }
}
