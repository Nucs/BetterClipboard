using System.ComponentModel;
using BetterClipboard.Windows.Interop;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for telling the user's close of a window from another program's (<see cref="WindowCloseWatch"/>,
/// <see cref="WindowCloseSource"/>; CLAUDE.md §2.82).
/// </summary>
/// <remarks>
/// The case they guard (found 2026-12-13 in a Windows 11 test desktop with the Microsoft Store edition): Task Manager's
/// <em>End task</em> sends the panel <c>SC_CLOSE</c> from its own process, the panel refused the close the way it refuses
/// Alt+F4 (it only goes away), and Task Manager logged Application Hang 1002 before it ended the process: the Store counts
/// that as a hang. These tests send the close messages the way each closer does, to a real top-level window.
/// </remarks>
public sealed class WindowCloseWatchTests
{
    /// <summary>A private message of the test window: a message that is no close.</summary>
    private const uint WM_TEST = WM_APP + 0x31;

    /// <summary>How long a posted close may take to reach the window before the test fails.</summary>
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// An icon file that does not exist, for a <see cref="TrayIcon"/> whose stand-in for Explorer accepts everything: the
    /// icon then has no picture, and nothing reaches the real notification area.
    /// </summary>
    private static readonly string NoIcon = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", "no-icon.ico");

    /// <summary>
    /// The rule's whole table (16 rows): another thread's message is another program's whatever it is; no close is
    /// <see cref="WindowCloseSource.Unknown"/>; a <c>SC_CLOSE</c> of the window's own thread is the user's; a bare
    /// <c>WM_CLOSE</c> is another program's unless Alt+F4 is held. Kept as an array so a test can check that it holds every
    /// combination once (xunit's theory rows are not plain arrays to read back).
    /// </summary>
    private static readonly (bool Sent, bool SystemClose, bool Close, bool AltF4, WindowCloseSource Expected)[] Table =
    [
        // Task Manager's End task: its SC_CLOSE and the WM_CLOSE nested in it, sent from its process.
        (true, true, false, false, WindowCloseSource.OtherProgram),
        (true, true, true, false, WindowCloseSource.OtherProgram),

        // A WM_CLOSE sent from another thread (SendMessage, SendNotifyMessage), with or without Alt+F4 held meanwhile.
        (true, false, true, false, WindowCloseSource.OtherProgram),
        (true, false, true, true, WindowCloseSource.OtherProgram),
        (true, true, true, true, WindowCloseSource.OtherProgram),
        (true, true, false, true, WindowCloseSource.OtherProgram),

        // Read inside another thread's message that is no close: still another program's (read it during a close).
        (true, false, false, false, WindowCloseSource.OtherProgram),
        (true, false, false, true, WindowCloseSource.OtherProgram),

        // No close at all.
        (false, false, false, false, WindowCloseSource.Unknown),
        (false, false, false, true, WindowCloseSource.Unknown),

        // The user: Alt+F4, the system menu, UI Automation's Close (a SC_CLOSE of the window's own thread).
        (false, true, false, false, WindowCloseSource.User),
        (false, true, false, true, WindowCloseSource.User),
        (false, true, true, false, WindowCloseSource.User),
        (false, true, true, true, WindowCloseSource.User),

        // A bare WM_CLOSE of the window's own thread: posted by taskkill, CloseMainWindow, a script; the user's only with Alt+F4.
        (false, false, true, false, WindowCloseSource.OtherProgram),
        (false, false, true, true, WindowCloseSource.User),
    ];

    /// <summary>The rule's table (<see cref="Table"/>) as theory rows.</summary>
    public static TheoryData<bool, bool, bool, bool, WindowCloseSource> Rows
    {
        get
        {
            var rows = new TheoryData<bool, bool, bool, bool, WindowCloseSource>();
            foreach (var row in Table)
            {
                rows.Add(row.Sent, row.SystemClose, row.Close, row.AltF4, row.Expected);
            }

            return rows;
        }
    }

    /// <summary>The rule, row by row (<see cref="Rows"/>).</summary>
    /// <param name="sent">The thread is inside another thread's message.</param>
    /// <param name="systemClose">The window is inside a <c>SC_CLOSE</c> of its own thread.</param>
    /// <param name="close">The window is inside a <c>WM_CLOSE</c>.</param>
    /// <param name="altF4">Alt+F4 is held.</param>
    /// <param name="expected">Who closes.</param>
    [Theory]
    [MemberData(nameof(Rows))]
    public void Classify_FollowsTheTable(bool sent, bool systemClose, bool close, bool altF4, WindowCloseSource expected) =>
        Assert.Equal(expected, WindowCloseWatch.Classify(sent, systemClose, close, altF4));

    /// <summary>
    /// The table covers every combination of the four facts once: a new fact, or a row lost in an edit, fails here.
    /// </summary>
    [Fact]
    public void Rows_CoverEveryCombinationOnce()
    {
        var combinations = Table.Select(row => (row.Sent, row.SystemClose, row.Close, row.AltF4)).ToList();
        Assert.Equal(16, combinations.Count);
        Assert.Equal(16, combinations.Distinct().Count());
    }

    /// <summary>
    /// <see cref="WindowCloseWatch.Classify"/> never answers <see cref="WindowCloseSource.Windows"/>, for any of the 16
    /// combinations of its facts (built here bit by bit, apart from <see cref="Table"/>): the close message alone does not
    /// show that Windows ends the app; only <see cref="WindowCloseWatch.Attribute"/> says so, from what the app heard.
    /// </summary>
    [Fact]
    public void Classify_NeverAnswersWindows()
    {
        for (int facts = 0; facts < 16; facts++)
        {
            var source = WindowCloseWatch.Classify((facts & 1) != 0, (facts & 2) != 0, (facts & 4) != 0, (facts & 8) != 0);
            Assert.NotEqual(WindowCloseSource.Windows, source);
        }
    }

    /// <summary>
    /// The close weighed against what the app heard of Windows' end (<see cref="WindowCloseWatch.Attribute"/>): while
    /// Windows ends the app or the session, every close is Windows', the user's own included ("Ending wins"); otherwise the
    /// close is what it looked like.
    /// </summary>
    /// <param name="seen">What the close watch made of the close.</param>
    /// <param name="ending">What the app heard: <see cref="EndSessionState.Ending"/>.</param>
    /// <param name="appAlone">What the app heard: <see cref="EndSessionState.AppAlone"/>.</param>
    /// <param name="expected">Who closes.</param>
    [Theory]
    [MemberData(nameof(AttributeRows))]
    public void Attribute_WhileWindowsEndsTheApp_EveryCloseIsWindows(
        WindowCloseSource seen, bool ending, bool appAlone, WindowCloseSource expected) =>
        Assert.Equal(expected, WindowCloseWatch.Attribute(seen, new EndSessionState(ending, appAlone)));

    /// <summary>The rows of <see cref="Attribute_WhileWindowsEndsTheApp_EveryCloseIsWindows"/>, each with the case it stands for.</summary>
    public static TheoryData<WindowCloseSource, bool, bool, WindowCloseSource> AttributeRows => new()
    {
        // Nothing heard: the close is what it looked like (Task Manager's End task, Alt+F4, a close the watch did not see).
        { WindowCloseSource.Unknown, false, false, WindowCloseSource.Unknown },
        { WindowCloseSource.User, false, false, WindowCloseSource.User },
        { WindowCloseSource.OtherProgram, false, false, WindowCloseSource.OtherProgram },
        { WindowCloseSource.Windows, false, false, WindowCloseSource.Windows },

        // AppAlone without Ending never comes from EndSessionState.After; it counts as nothing heard.
        { WindowCloseSource.Unknown, false, true, WindowCloseSource.Unknown },
        { WindowCloseSource.User, false, true, WindowCloseSource.User },
        { WindowCloseSource.OtherProgram, false, true, WindowCloseSource.OtherProgram },
        { WindowCloseSource.Windows, false, true, WindowCloseSource.Windows },

        // Windows ends this app alone (a package update or removal): Windows', also a close that looked like the user's.
        { WindowCloseSource.Unknown, true, true, WindowCloseSource.Windows },
        { WindowCloseSource.User, true, true, WindowCloseSource.Windows },
        { WindowCloseSource.OtherProgram, true, true, WindowCloseSource.Windows },
        { WindowCloseSource.Windows, true, true, WindowCloseSource.Windows },

        // Windows ends the session (a sign-out, a shutdown): the same.
        { WindowCloseSource.Unknown, true, false, WindowCloseSource.Windows },
        { WindowCloseSource.User, true, false, WindowCloseSource.Windows },
        { WindowCloseSource.OtherProgram, true, false, WindowCloseSource.Windows },
        { WindowCloseSource.Windows, true, false, WindowCloseSource.Windows },
    };

    /// <summary>
    /// A package update as the clipboard panel meets it (CLAUDE.md §2.82), on two real windows: Windows asks the tray icon's
    /// window first and then closes the panel's window, which reads as another program's to the close watch; weighed against
    /// what the tray icon heard (<see cref="TrayIcon.EndSession"/>), it is Windows'. The same close before the question, and
    /// after Windows called the end off, is another program's; and a close nested in the panel window's own question is
    /// Windows' through the panel's own <see cref="EndSessionWatch"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task CloseDuringAnUpdate_IsWindows_ThroughEitherWindowsRecordOfTheQuestion()
    {
        using var tray = new TrayIcon(NoIcon, "BC-TEST", startHidden: true, (_, _) => true, TimeSpan.FromMilliseconds(30));
        using var panel = new MessageWindowThread("BC-TEST panel", messageOnly: false);

        // The panel's order: the close watch first, then the end-session watch, which is newer and so hears every message
        // first (ClipboardFlyout's constructor).
        var close = await panel.InvokeAsync(() => new WindowCloseWatch(panel.Handle, () => false));
        var endSession = await panel.InvokeAsync(() => new EndSessionWatch(panel.Handle));
        var seen = new List<WindowCloseSource>();
        panel.MessageHandler = (message, _, _) =>
        {
            if (message == WM_CLOSE)
            {
                // What the panel's OnClosing weighs.
                seen.Add(WindowCloseWatch.Attribute(close.Source, endSession.State.Or(tray.EndSession)));
            }
            else if (message == WM_QUERYENDSESSION)
            {
                // WinUI closes its window on Windows' end-session messages: a close nested in the question (sent to the
                // window's own procedure, in its own thread).
                SendMessageTimeout(panel.Handle, WM_CLOSE, 0, 0, SMTO_ABORTIFHUNG, 5000, out _);
                return 1;
            }

            return null;
        };

        // Before any question: Task Manager's way, another program's.
        Assert.Equal(0, TrayIconTests.Send(panel.Handle, WM_CLOSE, 0, 0));

        // The tray icon heard the question for this app alone; the panel was not asked yet when its window was closed.
        Assert.Equal(1, TrayIconTests.Send(tray.HostWindow, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Equal(0, TrayIconTests.Send(panel.Handle, WM_CLOSE, 0, 0));

        // Another app refused, and Windows called the end off: the same close is another program's again.
        Assert.Equal(0, TrayIconTests.Send(tray.HostWindow, WM_ENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.Equal(default(EndSessionState), tray.EndSession);
        Assert.Equal(0, TrayIconTests.Send(panel.Handle, WM_CLOSE, 0, 0));

        // The panel's own window asked, and closed inside the question: its own watch noted the question first.
        Assert.Equal(1, TrayIconTests.Send(panel.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));

        Assert.Equal(
            new[] { WindowCloseSource.OtherProgram, WindowCloseSource.Windows, WindowCloseSource.OtherProgram, WindowCloseSource.Windows },
            await panel.InvokeAsync(() => seen.ToArray()));
        await panel.InvokeAsync(() =>
        {
            endSession.Dispose();
            close.Dispose();
        });
    }

    /// <summary>
    /// Task Manager's way: <c>SC_CLOSE</c> sent from another thread, and the <c>WM_CLOSE</c> <c>DefWindowProc</c> nests in
    /// it, both read as another program's, also with Alt+F4 held meanwhile; the window's answers pass through unchanged.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task SystemClose_SentFromAnotherThread_IsAnotherProgram()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => true));
        var seen = Record(thread, watch);

        // MessageWindowThread answers WM_CLOSE with 0 and never destroys the window: the close can be read, not done.
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_SYSCOMMAND, SC_CLOSE, 0));
        Assert.Equal(
            new[] { (WM_SYSCOMMAND, WindowCloseSource.OtherProgram), (WM_CLOSE, WindowCloseSource.OtherProgram) },
            seen);
        Assert.True(IsWindow(thread.Handle));
        await thread.InvokeAsync(watch.Dispose);
    }

    /// <summary>A bare <c>WM_CLOSE</c> sent from another thread is another program's.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Close_SentFromAnotherThread_IsAnotherProgram()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => false));
        var seen = Record(thread, watch);
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.Equal(new[] { (WM_CLOSE, WindowCloseSource.OtherProgram) }, seen);
        await thread.InvokeAsync(watch.Dispose);
    }

    /// <summary>Who closes a window in <see cref="AWindowWithThePanelsRule_GoesForAnOutsideClose_StaysForTheUsers"/>.</summary>
    public enum Closer
    {
        /// <summary>Task Manager's <em>End task</em>: <c>SC_CLOSE</c> sent from its own process.</summary>
        TaskManager,

        /// <summary><c>taskkill</c> without <c>/F</c>, a script's <c>CloseMainWindow</c>: a bare <c>WM_CLOSE</c> posted to the window.</summary>
        PostedClose,

        /// <summary>The user's Alt+F4 (or the system menu, or UI Automation's Close): <c>SC_CLOSE</c> of the window's own thread.</summary>
        User,
    }

    /// <summary>The closers of <see cref="AWindowWithThePanelsRule_GoesForAnOutsideClose_StaysForTheUsers"/>, and whether the window must go.</summary>
    public static TheoryData<Closer, bool> PanelClosers => new()
    {
        // The Microsoft Store's hang report for 1.2.15.0 of 2026-12-19, reproduced 2026-12-21: also with only the tray icon
        // showing, Task Manager lists BetterClipboard under Apps (the cloaked panel is a visible window) and sends it this.
        { Closer.TaskManager, true },
        { Closer.PostedClose, true },

        // The panel only goes away for its user: the window stays (WinUI's close is cancelled).
        { Closer.User, false },
    };

    /// <summary>
    /// A window that decides its closes the way the clipboard panel does (<see cref="WindowCloseWatch.Attribute"/>, then
    /// <see cref="WindowCloseWatch.LetsGo"/>) is gone once it handled <em>End task</em>'s close or a posted <c>WM_CLOSE</c>,
    /// and stays for the user's Alt+F4. The window's <c>WM_CLOSE</c> does what the panel's <c>OnClosing</c> does: a close let
    /// go is not cancelled, so the window is destroyed right there (as WinUI's <c>AppWindow</c> does then); one refused is
    /// cancelled, and the panel is only put away.
    /// </summary>
    /// <param name="closer">Who closes the window.</param>
    /// <param name="goes">Whether the window must be gone (destroyed), rather than still there.</param>
    /// <returns>A task.</returns>
    /// <remarks>
    /// <para>
    /// <b>Why it matters.</b> Task Manager's <em>End task</em> sends the window <c>SC_CLOSE</c>, and for a window still there
    /// about 0.75 s later it logs Application Hang 1002 before it ends the process (measured 2026-12-13 in a test desktop);
    /// the Microsoft Store counts that report as a hang. Here the window decides inside the close itself, so "gone" or "still
    /// there" is final once the close was handled, with no time to wait out.
    /// </para>
    /// <para>
    /// <b>What failed before</b> (1.2.12.0 to 1.2.15.0): the panel cancelled every close but its own exit's, so its window
    /// stayed for Task Manager too, and each <em>End task</em> on BetterClipboard became a hang in the Store's data (the report
    /// of 2026-12-19, reproduced 2026-12-21). That rule, put back into <see cref="WindowCloseWatch.LetsGo"/>, fails the first
    /// two rows here.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(PanelClosers))]
    public async Task AWindowWithThePanelsRule_GoesForAnOutsideClose_StaysForTheUsers(Closer closer, bool goes)
    {
        using var thread = new MessageWindowThread("BC-TEST end task", messageOnly: false);
        nint window = thread.Handle;
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(window, () => false));
        var closeHandled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        thread.MessageHandler = (message, wParam, lParam) =>
        {
            if (message != WM_CLOSE)
            {
                return null;
            }

            // The panel's OnClosing: who closes (nothing heard of Windows ending the app here), then the panel's rule.
            if (WindowCloseWatch.LetsGo(WindowCloseWatch.Attribute(watch.Source, default)))
            {
                DestroyWindow(window);
            }

            // Answered either way, never by DefWindowProc: a refused close leaves the window as it is.
            closeHandled.TrySetResult();
            return 0;
        };

        switch (closer)
        {
            case Closer.TaskManager:
                // Sent from another thread, as Task Manager sends it from its process: the send returns once it was handled.
                TrayIconTests.Send(window, WM_SYSCOMMAND, SC_CLOSE, 0);
                break;
            case Closer.PostedClose:
                Assert.True(PostMessage(window, WM_CLOSE, 0, 0));
                break;
            default:
                // Posted to the window, so its own thread handles the SC_CLOSE: the way Alt+F4 and the system menu close it.
                Assert.True(PostMessage(window, WM_SYSCOMMAND, SC_CLOSE, 0));
                break;
        }

        // The window was destroyed inside its WM_CLOSE, or kept there: either is final once the close was handled.
        await closeHandled.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        bool gone = !IsWindow(window);
        if (goes)
        {
            Assert.True(
                gone,
                $"The window stayed after {closer}'s close: Task Manager then logs Application Hang 1002 and ends the app, "
                + "which the Microsoft Store counts as a hang (the 1.2.15.0 report of 2026-12-19).");

            // The watch went with its window (WM_NCDESTROY), and so did the thread's message loop: nothing to hop to.
            watch.Dispose();
        }
        else
        {
            Assert.False(gone, "The user's close destroyed the window: the panel only goes away for it.");
            await thread.InvokeAsync(watch.Dispose);
        }
    }

    /// <summary>
    /// The user's way: a <c>SC_CLOSE</c> of the window's own thread (Alt+F4, the system menu and UI Automation's Close post
    /// it, or <c>DefWindowProc</c> sends it in the thread) reads as the user's, and so does the <c>WM_CLOSE</c> nested in it,
    /// whatever the Alt+F4 probe says; also with the low bits Windows keeps for itself set in <c>wParam</c>.
    /// </summary>
    /// <param name="lowBits">The four low bits of <c>wParam</c>, which a command is compared without.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task SystemClose_OfTheWindowsOwnThread_IsTheUsers(int lowBits)
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => false));
        var seen = Record(thread, watch);
        var closed = WhenClosed(thread);
        Assert.True(PostMessage(thread.Handle, WM_SYSCOMMAND, SC_CLOSE | lowBits, 0));
        await closed.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[] { (WM_SYSCOMMAND, WindowCloseSource.User), (WM_CLOSE, WindowCloseSource.User) },
            seen);
        await thread.InvokeAsync(watch.Dispose);
    }

    /// <summary>
    /// <c>taskkill</c> without <c>/F</c> and <c>CloseMainWindow</c> post a bare <c>WM_CLOSE</c>: another program's; the same
    /// message while Alt+F4 is held is the user's.
    /// </summary>
    /// <param name="altF4Held">What the Alt+F4 probe answers.</param>
    /// <param name="expected">Who closes.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false, WindowCloseSource.OtherProgram)]
    [InlineData(true, WindowCloseSource.User)]
    public async Task Close_PostedToTheWindow_IsAnotherProgramUnlessAltF4IsHeld(bool altF4Held, WindowCloseSource expected)
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => altF4Held));
        var seen = Record(thread, watch);
        var closed = WhenClosed(thread);
        Assert.True(PostMessage(thread.Handle, WM_CLOSE, 0, 0));
        await closed.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { (WM_CLOSE, expected) }, seen);
        await thread.InvokeAsync(watch.Dispose);
    }

    /// <summary>
    /// Outside a close the watch answers <see cref="WindowCloseSource.Unknown"/>, and inside another thread's message that
    /// is no close it answers another program (the reason to read it only while the window closes); a close that came and
    /// went leaves no frame behind.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Source_OutsideAClose()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => true));
        WindowCloseSource? duringTestMessage = null;
        thread.MessageHandler = (message, _, _) =>
        {
            if (message == WM_TEST)
            {
                duringTestMessage = watch.Source;
            }

            return null;
        };

        Assert.Equal(WindowCloseSource.Unknown, await thread.InvokeAsync(() => watch.Source));
        TrayIconTests.Send(thread.Handle, WM_TEST, 0, 0);
        Assert.Equal(WindowCloseSource.OtherProgram, duringTestMessage);

        TrayIconTests.Send(thread.Handle, WM_SYSCOMMAND, SC_CLOSE, 0);
        Assert.Equal(WindowCloseSource.Unknown, await thread.InvokeAsync(() => watch.Source));
        await thread.InvokeAsync(watch.Dispose);
    }

    /// <summary>
    /// After <see cref="WindowCloseWatch.Dispose"/> nothing is counted: a <c>SC_CLOSE</c> of the window's own thread reads
    /// <see cref="WindowCloseSource.Unknown"/>, and the window works on with its own procedure.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Disposed_CountsNothing()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => false));
        await thread.InvokeAsync(watch.Dispose);
        var seen = Record(thread, watch);
        var closed = WhenClosed(thread);
        Assert.True(PostMessage(thread.Handle, WM_SYSCOMMAND, SC_CLOSE, 0));
        await closed.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[] { (WM_SYSCOMMAND, WindowCloseSource.Unknown), (WM_CLOSE, WindowCloseSource.Unknown) },
            seen);
        Assert.Equal(5, await thread.InvokeAsync(() => 5));
    }

    /// <summary>
    /// A window may carry an <see cref="EndSessionWatch"/> and a <see cref="WindowCloseWatch"/> together (the Microsoft Store
    /// edition's setup window does): each hears its own messages.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task BothWatches_OnOneWindow()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var endSession = await thread.InvokeAsync(() => new EndSessionWatch(thread.Handle));
        var close = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => false));
        var seen = Record(thread, close);
        Assert.Equal(1, TrayIconTests.Send(thread.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.True(endSession.IsEnding);
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.Equal(new[] { (WM_CLOSE, WindowCloseSource.OtherProgram) }, seen);
        await thread.InvokeAsync(() =>
        {
            close.Dispose();
            endSession.Dispose();
        });
    }

    /// <summary>
    /// Subclassing is per thread: a watch made on another thread's window is refused with <see cref="Win32Exception"/>
    /// naming the reason, and the window is left as it was.
    /// </summary>
    [Fact]
    public void Watch_OnAnotherThreadsWindow_IsRefused()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var refusal = Assert.Throws<Win32Exception>(() => new WindowCloseWatch(thread.Handle));
        Assert.Equal(WindowCloseWatch.ErrorWindowOfOtherThread, refusal.NativeErrorCode);
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.True(IsWindow(thread.Handle));
    }

    /// <summary>A watch on a window that no longer exists is refused with <see cref="WindowCloseWatch.ErrorInvalidWindowHandle"/>.</summary>
    [Fact]
    public void Watch_OnAGoneWindow_IsRefused()
    {
        var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        nint handle = thread.Handle;
        thread.Dispose();
        Assert.False(IsWindow(handle));
        var refusal = Assert.Throws<Win32Exception>(() => new WindowCloseWatch(handle));
        Assert.Equal(WindowCloseWatch.ErrorInvalidWindowHandle, refusal.NativeErrorCode);
    }

    /// <summary>An Alt+F4 probe is required.</summary>
    [Fact]
    public void Watch_WithoutAProbe_IsRefused() =>
        Assert.Throws<ArgumentNullException>(() => new WindowCloseWatch(0, null!));

    /// <summary>
    /// A watch outlives its window: the window's destruction removes the subclass (<c>WM_NCDESTROY</c>), and a later
    /// <see cref="WindowCloseWatch.Dispose"/> does nothing.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_OutlivesItsWindow()
    {
        var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new WindowCloseWatch(thread.Handle, () => false));
        nint handle = thread.Handle;
        thread.Dispose();
        Assert.False(IsWindow(handle));
        watch.Dispose();
        watch.Dispose();
    }

    /// <summary>
    /// Records, for every close message that reaches the window's own procedure, what the watch reads at that moment.
    /// </summary>
    /// <param name="thread">The window's thread.</param>
    /// <param name="watch">The watch on its window.</param>
    /// <returns>The list the window thread fills (read it after the messages were handled).</returns>
    private static List<(uint Message, WindowCloseSource Source)> Record(MessageWindowThread thread, WindowCloseWatch watch)
    {
        var seen = new List<(uint, WindowCloseSource)>();
        var previous = thread.MessageHandler;
        thread.MessageHandler = (message, wParam, lParam) =>
        {
            // A SC_CLOSE is recorded too, before DefWindowProc nests its WM_CLOSE in it.
            if (message == WM_CLOSE || (message == WM_SYSCOMMAND && (wParam & SC_COMMAND_MASK) == SC_CLOSE))
            {
                seen.Add((message, watch.Source));
            }

            return previous?.Invoke(message, wParam, lParam);
        };
        return seen;
    }

    /// <summary>Completes once the window's own procedure handled a <c>WM_CLOSE</c> (for a close that was posted).</summary>
    /// <param name="thread">The window's thread, its handler already set by <see cref="Record"/>.</param>
    /// <returns>The task.</returns>
    private static Task WhenClosed(MessageWindowThread thread)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = thread.MessageHandler;
        thread.MessageHandler = (message, wParam, lParam) =>
        {
            var answer = previous?.Invoke(message, wParam, lParam);
            if (message == WM_CLOSE)
            {
                closed.TrySetResult();
            }

            return answer;
        };
        return closed.Task;
    }
}
