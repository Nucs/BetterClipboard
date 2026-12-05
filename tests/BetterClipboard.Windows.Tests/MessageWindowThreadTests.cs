using BetterClipboard.Windows.Interop;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests that only <see cref="MessageWindowThread.Dispose"/> ends a <see cref="MessageWindowThread"/>'s window (CLAUDE.md
/// §2.82).
/// </summary>
/// <remarks>
/// A program that closes an app sends <c>WM_CLOSE</c> to each of its windows. Answered by <c>DefWindowProc</c>, it destroyed
/// the window and ended the thread under the component that used it (the tray icon, the font watcher), and the app kept
/// running without them.
/// </remarks>
public sealed class MessageWindowThreadTests
{
    /// <summary>A top-level window without a handler answers <c>WM_CLOSE</c> with 0, stays, and its thread still runs work.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Close_FromOutside_LeavesTheWindowToDispose()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.True(IsWindow(thread.Handle));
        Assert.Equal(42, await thread.InvokeAsync(() => 42));
    }

    /// <summary>
    /// A handler that fails on <c>WM_CLOSE</c> (it is logged) does not hand the message on to <c>DefWindowProc</c> either:
    /// the window stays.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Close_AfterAFailingHandler_LeavesTheWindowToo()
    {
        using var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        thread.MessageHandler = FailOnClose;
        Assert.Equal(0, TrayIconTests.Send(thread.Handle, WM_CLOSE, 0, 0));
        Assert.True(IsWindow(thread.Handle));
        Assert.Equal(7, await thread.InvokeAsync(() => 7));
    }

    /// <summary>A message handler that fails on <c>WM_CLOSE</c>, as a buggy owner would, and leaves every other message alone.</summary>
    /// <param name="message">The message.</param>
    /// <param name="wParam">Its wParam.</param>
    /// <param name="lParam">Its lParam.</param>
    /// <returns><see langword="null"/>: every other message goes on to <c>DefWindowProc</c>.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="message"/> is <c>WM_CLOSE</c>: the failure under test.</exception>
    private static nint? FailOnClose(uint message, nint wParam, nint lParam) =>
        message == WM_CLOSE ? throw new InvalidOperationException("BC-TEST handler failure") : null;

    /// <summary>Dispose still destroys the window and ends its thread.</summary>
    [Fact]
    public void Dispose_StillEndsTheWindow()
    {
        var thread = new MessageWindowThread("BC-TEST close", messageOnly: false);
        nint handle = thread.Handle;
        thread.Dispose();
        Assert.False(IsWindow(handle));
    }
}
