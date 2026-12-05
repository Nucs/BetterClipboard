using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for FUZZ's "wrong keyboard layout" level (<see cref="Input.KeyboardLayouts"/>, CLAUDE.md §2.78): the PC's
/// keyboard layouts, the key that types a character in one of them, and its scan code. Read-only: nothing here loads,
/// activates or adds a layout (<c>LoadKeyboardLayout</c> can add one to the user's language list).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>MAPVK_VK_TO_VSC</c>: a virtual key's scan code.</summary>
    internal const uint MAPVK_VK_TO_VSC = 0;

    /// <summary>
    /// The keyboard layouts loaded for the user (the input languages of Windows' language bar), as layout handles.
    /// </summary>
    /// <param name="nBuff">The buffer's size in handles; 0 asks for the count.</param>
    /// <param name="lpList">Receives the handles (may be <see langword="null"/> when <paramref name="nBuff"/> is 0).</param>
    /// <returns>The number of handles (copied, or available when <paramref name="nBuff"/> is 0).</returns>
    [LibraryImport("user32.dll")]
    internal static unsafe partial int GetKeyboardLayoutList(int nBuff, nint* lpList);

    /// <summary>
    /// The key that types a character in a layout: the low byte is the virtual key, the high byte the shift state (1 Shift,
    /// 2 Ctrl, 4 Alt).
    /// </summary>
    /// <param name="ch">The character (a UTF-16 code unit: <c>char</c> is not blittable for LibraryImport).</param>
    /// <param name="dwhkl">The layout.</param>
    /// <returns>The key and shift state, or −1 when no key types the character.</returns>
    [LibraryImport("user32.dll")]
    internal static partial short VkKeyScanExW(ushort ch, nint dwhkl);

    /// <summary>Translates a key code in a layout (here: a virtual key to its scan code).</summary>
    /// <param name="uCode">The code to translate.</param>
    /// <param name="uMapType">What to translate (<see cref="MAPVK_VK_TO_VSC"/>).</param>
    /// <param name="dwhkl">The layout.</param>
    /// <returns>The translated code, or 0 when there is none.</returns>
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    internal static partial uint MapVirtualKeyExW(uint uCode, uint uMapType, nint dwhkl);
}
