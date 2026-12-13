using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for telling who closed a window (<see cref="Shell.WindowCloseWatch"/>): the user (Alt+F4, the system
/// menu) or another program (Task Manager's End task, <c>taskkill</c> without <c>/F</c>, a script's
/// <c>CloseMainWindow</c>). The answer decides whether the panel goes away or BetterClipboard exits (CLAUDE.md §2.82).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>
    /// <c>WM_SYSCOMMAND</c>: a command of the window menu. Alt+F4, the system menu's Close and a title bar's close button
    /// arrive as one with <see cref="SC_CLOSE"/>, and <c>DefWindowProc</c> answers it with a <see cref="WM_CLOSE"/> of the
    /// window's own thread. Task Manager's End task sends one too, from its own process.
    /// </summary>
    internal const uint WM_SYSCOMMAND = 0x0112;

    /// <summary><c>SC_CLOSE</c>: <see cref="WM_SYSCOMMAND"/>'s command to close the window.</summary>
    internal const nint SC_CLOSE = 0xF060;

    /// <summary>
    /// Masks a <see cref="WM_SYSCOMMAND"/>'s command: Windows keeps the four low bits of <c>wParam</c> for itself, so a
    /// command is compared after <c>wParam &amp; SC_COMMAND_MASK</c> (as Microsoft's documentation of the message asks).
    /// </summary>
    internal const nint SC_COMMAND_MASK = 0xFFF0;

    /// <summary><c>VK_F4</c>: the F4 key, which with Alt held is the keyboard's way to close a window.</summary>
    internal const int VK_F4 = 0x73;

    /// <summary>
    /// <see cref="InSendMessageEx"/>'s answer while the thread processes a message that was posted, or sent by the thread
    /// itself (a direct call): nobody else waits for it.
    /// </summary>
    internal const uint ISMEX_NOSEND = 0x00000000;

    /// <summary><see cref="InSendMessageEx"/>: the message was sent by another thread with <c>SendMessage</c> and its kin.</summary>
    internal const uint ISMEX_SEND = 0x00000001;

    /// <summary><see cref="InSendMessageEx"/>: the message was sent by another thread with <c>SendNotifyMessage</c>.</summary>
    internal const uint ISMEX_NOTIFY = 0x00000002;

    /// <summary><see cref="InSendMessageEx"/>: the message was sent by another thread with <c>SendMessageCallback</c>.</summary>
    internal const uint ISMEX_CALLBACK = 0x00000004;

    /// <summary>
    /// <see cref="InSendMessageEx"/>: the window procedure already answered a message another thread sent
    /// (<c>ReplyMessage</c>); it comes with one of the three bits above.
    /// </summary>
    internal const uint ISMEX_REPLIED = 0x00000008;

    /// <summary>
    /// Whether the calling thread is processing a message that another thread sent it, and how it was sent: the one way
    /// a window procedure can tell a close another program asked for (Task Manager sends it, from its own process) from
    /// the user's (Alt+F4 and the system menu are input of the window's own thread).
    /// </summary>
    /// <param name="lpReserved">Reserved; <c>0</c>.</param>
    /// <returns>
    /// <see cref="ISMEX_NOSEND"/> for a posted message or a call of the thread's own; otherwise
    /// <see cref="ISMEX_SEND"/>, <see cref="ISMEX_NOTIFY"/> or <see cref="ISMEX_CALLBACK"/>, with
    /// <see cref="ISMEX_REPLIED"/> once answered. The answer is the thread's: while the thread processes another thread's
    /// message, a message it then dispatches itself (in a modal loop, say) reads as sent too.
    /// </returns>
    [LibraryImport("user32.dll")]
    internal static partial uint InSendMessageEx(nint lpReserved);
}
