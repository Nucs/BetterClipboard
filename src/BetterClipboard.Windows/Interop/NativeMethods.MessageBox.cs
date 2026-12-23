using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>Declarations for Windows' message box (<see cref="Shell.NativeMessageBox"/>).</summary>
internal static partial class NativeMethods
{
    /// <summary><c>MB_OK</c>: one button.</summary>
    internal const uint MB_OK = 0x00000000;

    /// <summary><c>MB_ICONERROR</c>: the red error sign, and the sound that goes with it.</summary>
    internal const uint MB_ICONERROR = 0x00000010;

    /// <summary><c>MB_SETFOREGROUND</c>: the box asks for the foreground when it opens.</summary>
    internal const uint MB_SETFOREGROUND = 0x00010000;

    /// <summary>
    /// <c>MB_RIGHT</c>: the text is aligned right. A box that reads right to left needs it too: without it the text keeps to
    /// the left of the mirrored box, away from its sign.
    /// </summary>
    internal const uint MB_RIGHT = 0x00080000;

    /// <summary>
    /// <c>MB_RTLREADING</c>: every line of the text and the title read right to left, and the box is mirrored (the sign at the
    /// right, the close button at the left), in any language of Windows although its documentation names Hebrew and Arabic
    /// ones only.
    /// </summary>
    internal const uint MB_RTLREADING = 0x00100000;

    /// <summary>Shows a message box and returns once it is closed.</summary>
    /// <param name="hWnd">The owner window, or 0 for none.</param>
    /// <param name="lpText">The message.</param>
    /// <param name="lpCaption">The title.</param>
    /// <param name="uType">Buttons, icon and behavior (<c>MB_*</c>).</param>
    /// <returns>The button pressed, or 0 when the box could not be shown (the last error says why).</returns>
    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MessageBox(nint hWnd, string lpText, string lpCaption, uint uType);
}
