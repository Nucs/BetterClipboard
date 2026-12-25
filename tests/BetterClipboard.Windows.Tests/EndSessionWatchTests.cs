using System.ComponentModel;
using BetterClipboard.Windows.Interop;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for telling a window's close by Windows (ending the app or the session) from the user's
/// (<see cref="EndSessionWatch"/>, <see cref="EndSessionState"/>; CLAUDE.md §2.82).
/// </summary>
/// <remarks>
/// The case they guard (found in the release QA of 2026-12-05): an update of the Microsoft Store edition while the first
/// start's language picker showed closed the picker the way its close button does, and the picker saved the selected
/// language as the user's answer, so the next start never asked. Windows asks <c>WM_QUERYENDSESSION</c> before it ends
/// anything; a window that heard the question closes for Windows. These tests send the messages the way Windows does.
/// </remarks>
public sealed class EndSessionWatchTests
{
    /// <summary><c>ENDSESSION_LOGOFF</c>, the lParam of a sign-out: the whole session ends, not this app alone.</summary>
    private const long Logoff = 0x8000_0000L;

    /// <summary><c>WM_PAINT</c>: a message that has nothing to do with ending.</summary>
    private const uint WM_PAINT = 0x000F;

    /// <summary>
    /// The rule: a question starts an end (for this app alone with <c>ENDSESSION_CLOSEAPP</c>, else for the session), an
    /// announced end keeps it, an end called off clears it, an end announced without a question counts, and every other
    /// message (a <c>WM_CLOSE</c> too) leaves the state as it was.
    /// </summary>
    /// <param name="ending">The state's <see cref="EndSessionState.Ending"/> before the message.</param>
    /// <param name="appAlone">The state's <see cref="EndSessionState.AppAlone"/> before the message.</param>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its wParam.</param>
    /// <param name="lParam">Its lParam.</param>
    /// <param name="endingAfter">The expected <see cref="EndSessionState.Ending"/> afterwards.</param>
    /// <param name="appAloneAfter">The expected <see cref="EndSessionState.AppAlone"/> afterwards.</param>
    [Theory]
    [InlineData(false, false, WM_QUERYENDSESSION, 0L, 1L, true, true)]
    [InlineData(false, false, WM_QUERYENDSESSION, 0L, Logoff, true, false)]
    [InlineData(false, false, WM_QUERYENDSESSION, 0L, 0L, true, false)]
    [InlineData(true, false, WM_QUERYENDSESSION, 0L, 1L, true, true)]
    [InlineData(true, true, WM_ENDSESSION, 1L, 1L, true, true)]
    [InlineData(true, true, WM_ENDSESSION, 0L, 1L, false, false)]
    [InlineData(true, false, WM_ENDSESSION, 0L, Logoff, false, false)]
    [InlineData(false, false, WM_ENDSESSION, 0L, 0L, false, false)]
    [InlineData(false, false, WM_ENDSESSION, 1L, 0L, true, false)]
    [InlineData(false, false, WM_ENDSESSION, 1L, 1L, true, true)]
    [InlineData(false, false, WM_CLOSE, 0L, 0L, false, false)]
    [InlineData(true, true, WM_CLOSE, 0L, 0L, true, true)]
    [InlineData(true, false, WM_PAINT, 0L, 0L, true, false)]
    [InlineData(false, false, WM_DESTROY, 0L, 1L, false, false)]
    public void After_FollowsWindowsQuestionAndItsOutcome(
        bool ending, bool appAlone, uint message, long wParam, long lParam, bool endingAfter, bool appAloneAfter)
    {
        var after = new EndSessionState(ending, appAlone).After(message, (nint)wParam, (nint)lParam);
        Assert.Equal(new EndSessionState(endingAfter, appAloneAfter), after);
    }

    /// <summary>
    /// What two windows of one app heard together (<see cref="EndSessionState.Or"/>): the first state while it heard Windows
    /// end something, else the second, unchanged; so whichever window heard the question speaks for the app (the clipboard
    /// panel's close came about 2 ms after the tray icon's window answered, CLAUDE.md §2.82).
    /// </summary>
    /// <param name="ending">The first state's <see cref="EndSessionState.Ending"/> (the closing window's own).</param>
    /// <param name="appAlone">The first state's <see cref="EndSessionState.AppAlone"/>.</param>
    /// <param name="otherEnding">The second state's <see cref="EndSessionState.Ending"/> (another window's).</param>
    /// <param name="otherAppAlone">The second state's <see cref="EndSessionState.AppAlone"/>.</param>
    /// <param name="endingAfter">The expected merged <see cref="EndSessionState.Ending"/>.</param>
    /// <param name="appAloneAfter">The expected merged <see cref="EndSessionState.AppAlone"/>.</param>
    [Theory]
    [MemberData(nameof(OrRows))]
    public void Or_TheWindowThatHeardSpeaksForTheApp(
        bool ending, bool appAlone, bool otherEnding, bool otherAppAlone, bool endingAfter, bool appAloneAfter)
    {
        var own = new EndSessionState(ending, appAlone);
        var other = new EndSessionState(otherEnding, otherAppAlone);
        Assert.Equal(new EndSessionState(endingAfter, appAloneAfter), own.Or(other));
    }

    /// <summary>The rows of <see cref="Or_TheWindowThatHeardSpeaksForTheApp"/>, each with the case it stands for.</summary>
    public static TheoryData<bool, bool, bool, bool, bool, bool> OrRows => new()
    {
        // Neither window heard anything: nothing is ending.
        { false, false, false, false, false, false },

        // Only the closing window heard (the question reached it first): its own state.
        { true, true, false, false, true, true },
        { true, false, false, false, true, false },

        // Only the other window heard (the tray icon answered first, the panel was closed before it was asked).
        { false, false, true, true, true, true },
        { false, false, true, false, true, false },

        // Both heard: the closing window's own state, its newest word, wins, also when the two differ.
        { true, false, true, true, true, false },
        { true, true, true, false, true, true },
        { true, true, true, true, true, true },

        // AppAlone without Ending never comes from After; it counts as nothing heard, and the other state passes unchanged.
        { false, true, false, false, false, false },
        { false, true, true, false, true, false },
        { false, false, false, true, false, true },
    };

    /// <summary>
    /// On a real top-level window: the question is noted before the window's own procedure sees it (the order a WinUI window
    /// that closes on the message relies on), the window's answer passes through unchanged, an end called off is noted, a
    /// <c>WM_CLOSE</c> is no question, and after <see cref="EndSessionWatch.Dispose"/> nothing more is noted.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_NotesTheQuestionFirst_AndPassesTheAnswerOn()
    {
        using var thread = new MessageWindowThread("BC-TEST end session", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new EndSessionWatch(thread.Handle));

        // What the window's own procedure read of the watch when each message reached it (window thread; read after a
        // SendMessage, which returns only once the window handled the message).
        var seen = new List<(uint Message, bool Ending)>();
        thread.MessageHandler = (message, _, _) =>
        {
            if (message is WM_QUERYENDSESSION or WM_ENDSESSION)
            {
                seen.Add((message, watch.IsEnding));
            }

            return null;
        };

        Assert.False(watch.IsEnding);

        // DefWindowProc agrees to the question (TRUE): the watch changes no answer.
        Assert.Equal(1, TrayIconTests.Send(thread.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.True(watch.IsEnding);
        Assert.True(watch.ClosesThisAppAlone);

        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_ENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.False(watch.IsEnding);

        Assert.Equal(1, TrayIconTests.Send(thread.Handle, WM_QUERYENDSESSION, 0, new nint(Logoff)));
        Assert.True(watch.IsEnding);
        Assert.False(watch.ClosesThisAppAlone);

        // A WM_CLOSE (the user's close button, Alt+F4, a script) says nothing about who closes: the state stays.
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.Equal(new EndSessionState(true, false), watch.State);

        Assert.Equal(
            new (uint, bool)[] { (WM_QUERYENDSESSION, true), (WM_ENDSESSION, false), (WM_QUERYENDSESSION, true) },
            seen.Select(entry => (entry.Message, entry.Ending)));

        // Removed: the end called off below is no longer noted, and the window works on with its own procedure.
        await thread.InvokeAsync(watch.Dispose);
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_ENDSESSION, 0, 0));
        Assert.True(watch.IsEnding);
        Assert.True(IsWindow(thread.Handle));
        Assert.Equal(5, await thread.InvokeAsync(() => 5));
    }

    /// <summary>
    /// Subclassing is per thread: a watch made on another thread's window is refused with <see cref="Win32Exception"/>
    /// naming the reason (the language picker then counts every close as the user's, as before), and the window is left as
    /// it was.
    /// </summary>
    [Fact]
    public void Watch_OnAnotherThreadsWindow_IsRefused()
    {
        using var thread = new MessageWindowThread("BC-TEST end session", messageOnly: false);
        var refusal = Assert.Throws<Win32Exception>(() => new EndSessionWatch(thread.Handle));
        Assert.Equal(EndSessionWatch.ErrorWindowOfOtherThread, refusal.NativeErrorCode);
        Assert.Equal(1, TrayIconTests.Send(thread.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        Assert.True(IsWindow(thread.Handle));
    }

    /// <summary>A watch on a window that no longer exists is refused with <see cref="EndSessionWatch.ErrorInvalidWindowHandle"/>.</summary>
    [Fact]
    public void Watch_OnAGoneWindow_IsRefused()
    {
        var thread = new MessageWindowThread("BC-TEST end session", messageOnly: false);
        nint handle = thread.Handle;
        thread.Dispose();
        Assert.False(IsWindow(handle));
        var refusal = Assert.Throws<Win32Exception>(() => new EndSessionWatch(handle));
        Assert.Equal(EndSessionWatch.ErrorInvalidWindowHandle, refusal.NativeErrorCode);
    }

    /// <summary>
    /// A watch outlives its window: the window's destruction removes the subclass (<c>WM_NCDESTROY</c>), the state heard
    /// before stays readable, and a later <see cref="EndSessionWatch.Dispose"/> does nothing.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_OutlivesItsWindow()
    {
        var thread = new MessageWindowThread("BC-TEST end session", messageOnly: false);
        var watch = await thread.InvokeAsync(() => new EndSessionWatch(thread.Handle));
        Assert.Equal(1, TrayIconTests.Send(thread.Handle, WM_QUERYENDSESSION, 0, ENDSESSION_CLOSEAPP));
        nint handle = thread.Handle;
        thread.Dispose();
        Assert.False(IsWindow(handle));
        Assert.Equal(new EndSessionState(true, true), watch.State);
        watch.Dispose();
        watch.Dispose();
    }
}
