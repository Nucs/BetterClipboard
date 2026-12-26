using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for a payload that is only promised to the clipboard (<see cref="Clipboard.ClipboardOffer"/>, CLAUDE.md §2.94):
/// the three messages its owner answers, and a look at the messages other threads sent.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>
    /// Asks the clipboard's owner for a format it promised with <see cref="SetClipboardData"/> and no data; wParam is the
    /// format. The reader has the clipboard open and waits, so the answer is <see cref="SetClipboardData"/> alone, without
    /// opening the clipboard. Footgun: it is a <i>sent</i> message, so an owner that sleeps without pumping keeps the reader
    /// and everybody else out of the clipboard.
    /// </summary>
    internal const uint WM_RENDERFORMAT = 0x0305;

    /// <summary>
    /// Sent to an owner whose window is being destroyed while some of its formats are only promised: they are lost unless it
    /// places them now. Unlike with <see cref="WM_RENDERFORMAT"/> the owner opens the clipboard itself, and looks whether it
    /// still is the owner.
    /// </summary>
    internal const uint WM_RENDERALLFORMATS = 0x0306;

    /// <summary>
    /// Tells the clipboard's owner that somebody empties the clipboard: what it promised is asked for no more. An owner that
    /// writes again gets it too, from its own <see cref="EmptyClipboard"/>.
    /// </summary>
    internal const uint WM_DESTROYCLIPBOARD = 0x0307;

    /// <summary><c>PM_NOREMOVE</c>: look, and leave the message where it is.</summary>
    internal const uint PM_NOREMOVE = 0x0000;

    /// <summary><c>PM_QS_SENDMESSAGE</c>: only messages sent by other threads, which are handled during the call.</summary>
    internal const uint PM_QS_SENDMESSAGE = 0x0040 << 16;

    /// <summary>
    /// Looks for a message without waiting. Every call also hands the messages other threads have sent to their windows, which
    /// is what a thread needs that must not go back to its message loop yet.
    /// </summary>
    /// <param name="lpMsg">Receives the message, when there is one.</param>
    /// <param name="hWnd">Window filter (0 = any on this thread).</param>
    /// <param name="wMsgFilterMin">Min message filter.</param>
    /// <param name="wMsgFilterMax">Max message filter.</param>
    /// <param name="wRemoveMsg"><c>PM_*</c> flags.</param>
    /// <returns><see langword="true"/> when a posted message waits; sent ones do not count.</returns>
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    /// <summary>
    /// The window of the shell, which belongs to the process that also draws the taskbar, the desktop and, unless the user set it
    /// otherwise, every folder window.
    /// </summary>
    /// <returns>The window, or 0 when no shell runs (another shell, a private window station).</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint GetShellWindow();
}
