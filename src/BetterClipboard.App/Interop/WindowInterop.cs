using System.Runtime.InteropServices;

namespace BetterClipboard.App.Interop;

/// <summary>
/// Small Win32/DWM helpers for styling WinUI windows beyond what <c>AppWindow</c> exposes.
/// </summary>
internal static partial class WindowInterop
{
    private const uint DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private const uint DWMWA_CLOAK = 13;
    private const uint DWMWA_CLOAKED = 14;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x2;
    private const nint HWND_TOPMOST = -1;
    private const nint HWND_NOTOPMOST = -2;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    /// <summary>
    /// Whether a window is in the topmost band (<c>WS_EX_TOPMOST</c>): above every window that is not, whichever has the
    /// keyboard. <c>OverlappedPresenter.IsAlwaysOnTop</c> keeps answering what it was set to; this reads the window itself.
    /// </summary>
    /// <param name="hwnd">Top-level window.</param>
    /// <returns><see langword="true"/> when the window has the flag; <see langword="false"/> otherwise or when it cannot be read.</returns>
    public static bool IsTopmost(nint hwnd) => (GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    /// <summary>
    /// Puts a window back into the topmost band, at its top, without activating, moving or resizing it.
    /// </summary>
    /// <remarks>
    /// Raises it above every other topmost window too (another app's "always on top" window), so callers do it only when the
    /// flag is missing (<see cref="IsTopmost"/>), never on every occasion: a window the user put on top themselves would be
    /// covered again and again.
    /// </remarks>
    /// <param name="hwnd">Top-level window of this process.</param>
    /// <returns><see langword="true"/> when Windows took the change.</returns>
    public static bool MakeTopmost(nint hwnd) => SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>
    /// Puts an ordinary window in front of all other ordinary windows without activating it: for one that opens by itself while its
    /// user works in another program (the What's new window, CLAUDE.md §2.96).
    /// </summary>
    /// <remarks>
    /// Windows keeps a program in the background from placing its window above the one in front (<c>HWND_TOP</c> puts it behind that
    /// one). Through the topmost band it goes there all the same: in, and at once out again, which leaves it at the top of the
    /// ordinary windows, where the next click elsewhere covers it like any other.
    /// </remarks>
    /// <param name="hwnd">Top-level window of this process, shown already.</param>
    /// <returns><see langword="true"/> when Windows took both changes.</returns>
    public static bool RaiseWithoutActivating(nint hwnd)
    {
        const uint keep = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
        bool raised = SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, keep);

        // Whatever the first call said: a window left in the topmost band would cover everything until it is closed.
        return SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, keep) && raised;
    }

    /// <summary>
    /// Sets or clears <c>WS_EX_NOACTIVATE</c>: with it, a click on the window does not activate it, so the app the user types
    /// in keeps the keyboard — the panel that opens without the focus (CLAUDE.md §2.59), like an on-screen keyboard.
    /// </summary>
    /// <remarks>
    /// Programmatic activation (<c>SetForegroundWindow</c>, <c>Window.Activate</c>) still works with the flag, so the panel
    /// can take the keyboard on purpose (a click into its search box). The flag must be cleared for a panel that takes the
    /// keyboard the usual way: a pinned panel waiting behind another app is then activated by a click again, as before.
    /// </remarks>
    /// <param name="hwnd">Top-level window of this process.</param>
    /// <param name="noActivate">Set the flag (<see langword="true"/>) or clear it.</param>
    /// <returns><see langword="true"/> when the style holds what was asked (also when it already did).</returns>
    public static bool SetNoActivate(nint hwnd, bool noActivate)
    {
        long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long wanted = noActivate ? style | WS_EX_NOACTIVATE : style & ~WS_EX_NOACTIVATE;
        if (wanted == style)
        {
            return true;
        }

        // SetWindowLongPtr answers the previous value, which can be 0 for a window that had no extended style; the read
        // afterwards is the reliable answer.
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)wanted);
        return (GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_NOACTIVATE) == (noActivate ? WS_EX_NOACTIVATE : 0);
    }

    /// <summary>
    /// Makes a window see-through as a whole, its backdrop and shadow included, and lets the mouse, a drag and its drop go through it to what lies
    /// behind: the panel in the way of cards dragged out of it (CLAUDE.md §2.95).
    /// </summary>
    /// <remarks>
    /// The window stays where it is, shown and in its place above the others, and keeps the drag that began in it; hidden or closed, it would end that.
    /// It stays like this until <see cref="EndShowThrough"/>: a window forgotten here is an app that no longer opens.
    /// </remarks>
    /// <param name="hwnd">Top-level window of this process.</param>
    /// <param name="shows">How much of it shows: from 0, nothing, to 1, all of it. The mouse goes through it in any case.</param>
    /// <returns><see langword="true"/> when Windows took it.</returns>
    public static bool ShowThrough(nint hwnd, double shows)
    {
        long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long wanted = style | WS_EX_LAYERED | WS_EX_TRANSPARENT;
        if (style != wanted)
        {
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)wanted);
        }

        return SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Round(Math.Clamp(shows, 0, 1) * 255), LWA_ALPHA);
    }

    /// <summary>Makes a window whole again that was see-through (<see cref="ShowThrough"/>), and takes the mouse for it again. Harmless for any other.</summary>
    /// <param name="hwnd">Top-level window of this process.</param>
    public static void EndShowThrough(nint hwnd)
    {
        long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        long wanted = style & ~(WS_EX_LAYERED | WS_EX_TRANSPARENT);
        if (style != wanted)
        {
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)wanted);
        }
    }

    /// <summary>
    /// Draws a window's title bar (the one Windows draws: caption, icon, buttons) dark or light, to match the app's theme:
    /// Windows draws it in the light colors unless asked, whatever the content's theme.
    /// </summary>
    /// <remarks>Windows 10 2004 and later honor the attribute (20); earlier builds ignore it, which only costs the match.</remarks>
    /// <param name="hwnd">Top-level window.</param>
    /// <param name="dark">Dark title bar (<see langword="true"/>) or light.</param>
    /// <returns><see langword="true"/> when DWM took the setting.</returns>
    public static bool SetDarkTitleBar(nint hwnd, bool dark)
    {
        int value = dark ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) >= 0;
    }

    /// <summary>
    /// Turns off DWM's own show and hide animations for a window (the zoom-and-fade Windows plays when "Animation effects"
    /// is on), so it appears and disappears in one frame. For a panel summoned by a shortcut, that animation is pure delay.
    /// </summary>
    /// <param name="hwnd">Top-level window.</param>
    /// <returns><see langword="true"/> when DWM took the setting.</returns>
    public static bool DisableTransitions(nint hwnd)
    {
        int disabled = 1;
        return DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref disabled, sizeof(int)) >= 0;
    }

    /// <summary>
    /// Cloaks or uncloaks a window: a cloaked window stays shown as far as Windows and XAML are concerned (it keeps its
    /// rendered content and is redrawn when its content changes) but DWM does not put it on screen.
    /// </summary>
    /// <remarks>
    /// This is how the panel appears instantly: it is never hidden, only cloaked, so a summon uncloaks a picture that is
    /// already drawn instead of waiting for WinUI to render a window that was hidden (PowerToys' Command Palette does the
    /// same). Hiding a window also tells Windows to pick the next foreground window; cloaking does not, so callers that
    /// give up the foreground still hide the window once (see <c>ClipboardFlyout.PutAway</c>).
    /// </remarks>
    /// <param name="hwnd">Top-level window of this process (DWM refuses other processes' windows).</param>
    /// <param name="cloaked">Cloak (<see langword="true"/>) or uncloak.</param>
    /// <returns><see langword="true"/> when DWM took the setting; <see langword="false"/> means callers must hide and show instead.</returns>
    public static bool SetCloaked(nint hwnd, bool cloaked)
    {
        int value = cloaked ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) >= 0;
    }

    /// <summary>
    /// Whether DWM keeps a window off the screen for any reason: cloaked by this app, by the shell (a window on another
    /// virtual desktop), or by its owner.
    /// </summary>
    /// <param name="hwnd">Top-level window.</param>
    /// <returns><see langword="true"/> when cloaked; <see langword="false"/> when on screen or when DWM cannot say.</returns>
    public static bool IsCloaked(nint hwnd)
    {
        return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int reasons, sizeof(int)) >= 0 && reasons != 0;
    }

    /// <summary>
    /// Asks DWM for Windows 11 rounded corners. Needed for the caption-less flyout, which DWM would
    /// otherwise render square. No-op on Windows 10 (the attribute is ignored there).
    /// </summary>
    /// <param name="hwnd">Top-level window.</param>
    public static void UseRoundedCorners(nint hwnd)
    {
        int preference = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
    }

    /// <summary>
    /// Scale factor of the monitor a window is on (1.0 = 96 DPI).
    /// </summary>
    /// <param name="hwnd">Window.</param>
    /// <returns>The scale factor.</returns>
    public static double GetScale(nint hwnd)
    {
        uint dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>
    /// Screen position, in physical pixels, of a window's client-area top-left corner.
    /// </summary>
    /// <remarks>
    /// Needed to place a windowed popup (<c>ShouldConstrainToRootBounds = false</c>) over the whole monitor: a popup's
    /// offset is measured from the window content's origin, so the image overlays convert the monitor's work area into
    /// that space with this. Taken from the OS (<c>ClientToScreen</c>) rather than derived from <c>AppWindow.Position</c>
    /// plus a guessed frame width, which the caption-less resize border makes imprecise.
    /// </remarks>
    /// <param name="hwnd">Window.</param>
    /// <returns>The client origin in screen pixels; <c>(0, 0)</c> if the call fails (the overlay is then a few pixels off, never wrong).</returns>
    public static (int X, int Y) GetClientOrigin(nint hwnd)
    {
        var point = default(POINT);
        return ClientToScreen(hwnd, ref point) ? (point.X, point.Y) : (0, 0);
    }

    /// <summary>Sets a DWM window attribute.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="attribute">Attribute id.</param>
    /// <param name="value">Attribute value.</param>
    /// <param name="size">Value size.</param>
    /// <returns>HRESULT.</returns>
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, uint attribute, ref int value, int size);

    /// <summary>Reads a DWM window attribute that is a 32-bit value.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="attribute">Attribute id.</param>
    /// <param name="value">Receives the value.</param>
    /// <param name="size">Value size.</param>
    /// <returns>HRESULT.</returns>
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, uint attribute, out int value, int size);

    /// <summary>DPI of the monitor a window is on.</summary>
    /// <param name="hwnd">Window.</param>
    /// <returns>DPI (0 on failure).</returns>
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    /// <summary>Converts a client-area point to screen coordinates (both in physical pixels).</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="point">In: client point; out: the same point in screen pixels.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint hwnd, ref POINT point);

    /// <summary>Reads a window's long value (here its extended style), pointer-sized as on every architecture the app ships for.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="index">Which value (<see cref="GWL_EXSTYLE"/>).</param>
    /// <returns>The value; 0 when it cannot be read.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint hwnd, int index);

    /// <summary>Changes a window's long value (here its extended style), pointer-sized like <see cref="GetWindowLongPtr"/>.</summary>
    /// <param name="hwnd">Window of this process.</param>
    /// <param name="index">Which value (<see cref="GWL_EXSTYLE"/>).</param>
    /// <param name="value">The new value.</param>
    /// <returns>The previous value; 0 on failure, or when the previous value was 0.</returns>
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);

    /// <summary>Changes a window's size, position or place in the Z order.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="insertAfter">The window to place it after, or a band (<see cref="HWND_TOPMOST"/>).</param>
    /// <param name="x">New left edge (ignored with <see cref="SWP_NOMOVE"/>).</param>
    /// <param name="y">New top edge (ignored with <see cref="SWP_NOMOVE"/>).</param>
    /// <param name="cx">New width (ignored with <see cref="SWP_NOSIZE"/>).</param>
    /// <param name="cy">New height (ignored with <see cref="SWP_NOSIZE"/>).</param>
    /// <param name="flags">What to leave alone (<c>SWP_*</c>).</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Sets how much of a layered window shows.</summary>
    /// <param name="hwnd">Window with <see cref="WS_EX_LAYERED"/>.</param>
    /// <param name="key">Unused without a color key.</param>
    /// <param name="alpha">0 for nothing of it to 255 for all of it.</param>
    /// <param name="flags"><see cref="LWA_ALPHA"/>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    /// <summary>The Win32 <c>POINT</c> (two 32-bit screen/client coordinates).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        /// <summary>X coordinate.</summary>
        public int X;

        /// <summary>Y coordinate.</summary>
        public int Y;
    }
}
