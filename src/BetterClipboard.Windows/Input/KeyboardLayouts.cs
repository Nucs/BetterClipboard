using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Search;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The PC's keyboard layouts for FUZZ's "wrong keyboard layout" level (CLAUDE.md §2.78; <see cref="WrongLayout"/>): the
/// search as it reads typed in each other layout the user has (Windows' input languages).
/// </summary>
/// <remarks>
/// <para>
/// <b>Read-only.</b> Only the layouts already loaded for the user are read (<c>GetKeyboardLayoutList</c>); none is loaded,
/// activated or added, and the keyboard state is never touched (<c>ToUnicodeEx</c> with flag 4, Windows 10 1607 and later):
/// a dead key in the middle of the user's typing stays theirs.
/// </para>
/// <para>
/// <b>Cost.</b> One layout list and a few calls per character and pair of layouts, on the caller's thread; the panel asks
/// once per search text, and only while FUZZ is on.
/// </para>
/// </remarks>
public static class KeyboardLayouts
{
    /// <summary>Most layouts read (a PC with more input languages than this is converted between its first ones).</summary>
    private const int MaxLayouts = 16;

    /// <summary>
    /// The search as it reads typed in the PC's other keyboard layouts (see <see cref="WrongLayout.Alternates"/>).
    /// </summary>
    /// <param name="text">The search as typed.</param>
    /// <returns>The readings; empty with one layout, or when the call fails.</returns>
    public static IReadOnlyList<string> SearchAlternates(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        try
        {
            return WrongLayout.Alternates(text, Installed());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A search must never fail because a layout could not be read: FUZZ then simply has no wrong-layout level.
            AppLog.Warn($"Reading the keyboard layouts for FUZZ failed: {ex.Message}");
            return [];
        }
    }

    /// <summary>The layouts loaded for the user, in Windows' order.</summary>
    /// <returns>The layouts; empty when there are none to read.</returns>
    internal static unsafe IReadOnlyList<WrongLayout.IKeyboardLayout> Installed()
    {
        var handles = stackalloc nint[MaxLayouts];
        int count = NativeMethods.GetKeyboardLayoutList(MaxLayouts, handles);
        var layouts = new List<WrongLayout.IKeyboardLayout>(count);
        for (int i = 0; i < count; i++)
        {
            layouts.Add(new Layout(handles[i]));
        }

        return layouts;
    }

    /// <summary>One loaded layout, read through user32.</summary>
    /// <param name="handle">The layout handle (<c>HKL</c>).</param>
    private sealed class Layout(nint handle) : WrongLayout.IKeyboardLayout
    {
        /// <summary>The virtual key of Shift.</summary>
        private const int VK_SHIFT = 0x10;

        /// <summary>The virtual key of Ctrl.</summary>
        private const int VK_CONTROL = 0x11;

        /// <summary>The virtual key of Alt.</summary>
        private const int VK_MENU = 0x12;

        /// <summary><c>ToUnicodeEx</c>'s flag that leaves the keyboard state alone.</summary>
        private const uint KeepKeyboardState = 4;

        /// <inheritdoc/>
        public LayoutKey? KeyOf(char c)
        {
            short scan = NativeMethods.VkKeyScanExW((ushort)c, handle);
            return scan == -1 ? null : new LayoutKey(scan & 0xFF, (scan >> 8) & 0xFF);
        }

        /// <inheritdoc/>
        public unsafe string? TextOf(LayoutKey key)
        {
            var state = stackalloc byte[256];
            new Span<byte>(state, 256).Clear();
            if ((key.Shift & 1) != 0)
            {
                state[VK_SHIFT] = 0x80;
            }

            if ((key.Shift & 2) != 0)
            {
                state[VK_CONTROL] = 0x80;
            }

            if ((key.Shift & 4) != 0)
            {
                state[VK_MENU] = 0x80;
            }

            uint scan = NativeMethods.MapVirtualKeyExW((uint)key.VirtualKey, NativeMethods.MAPVK_VK_TO_VSC, handle);
            var buffer = stackalloc char[8];
            int written = NativeMethods.ToUnicodeEx((uint)key.VirtualKey, scan, state, buffer, 8, KeepKeyboardState, handle);

            // −1 is a dead key (an accent waiting for its letter), 0 a key that types nothing: either way no reading.
            return written > 0 ? new string(buffer, 0, written) : null;
        }
    }
}
