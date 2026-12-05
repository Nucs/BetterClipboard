using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Win32 declarations used by BetterClipboard, via source-generated <see cref="LibraryImportAttribute"/>
/// stubs (no runtime marshalling IL, trimming/AOT friendly).
/// </summary>
/// <remarks>
/// Conventions: every function whose failure is diagnosed with <c>GetLastError</c> sets
/// <c>SetLastError = true</c> — read it immediately with <see cref="Marshal.GetLastPInvokeError"/>, before any
/// other P/Invoke clobbers it. Handles are plain <see cref="nint"/>; ownership is documented at each
/// call site (clipboard HGLOBALs, for instance, belong to the system after a successful
/// <see cref="SetClipboardData"/> and must then never be freed by us).
/// </remarks>
internal static partial class NativeMethods
{
    // ───── Window messages ─────

    /// <summary>Sent to a window being destroyed.</summary>
    internal const uint WM_DESTROY = 0x0002;

    /// <summary>
    /// A request to close a window. Passed to <c>DefWindowProc</c> it destroys the window, so a hidden window that must live
    /// until its owner disposes it answers it itself (<see cref="MessageWindowThread"/>).
    /// </summary>
    internal const uint WM_CLOSE = 0x0010;

    /// <summary>
    /// Windows asks every top-level window whether the session may end, or (lParam <see cref="ENDSESSION_CLOSEAPP"/>) whether
    /// this app may close for a package update or removal; returning nonzero agrees. Nothing must close yet: the answer
    /// of another app can still call it off.
    /// </summary>
    internal const uint WM_QUERYENDSESSION = 0x0011;

    /// <summary>
    /// The outcome of <see cref="WM_QUERYENDSESSION"/>: wParam nonzero means the session ends, or, with lParam
    /// <see cref="ENDSESSION_CLOSEAPP"/>, that this app is to close now.
    /// </summary>
    internal const uint WM_ENDSESSION = 0x0016;

    /// <summary>
    /// lParam flag of <see cref="WM_QUERYENDSESSION"/> and <see cref="WM_ENDSESSION"/>: not the session but this app is to
    /// close (package servicing, or an installer using the Restart Manager), and Windows ends the process if it stays.
    /// </summary>
    internal const nint ENDSESSION_CLOSEAPP = 0x1;

    /// <summary>No-op message; posted after <c>TrackPopupMenuEx</c> so the menu dismisses correctly (KB135788).</summary>
    internal const uint WM_NULL = 0x0000;

    /// <summary>Timer tick for <see cref="SetTimer"/> timers without a callback.</summary>
    internal const uint WM_TIMER = 0x0113;

    /// <summary>A <see cref="RegisterHotKey"/> hotkey was pressed; wParam = hotkey id.</summary>
    internal const uint WM_HOTKEY = 0x0312;

    /// <summary>Clipboard content changed (sent to windows registered with <see cref="AddClipboardFormatListener"/>).</summary>
    internal const uint WM_CLIPBOARDUPDATE = 0x031D;

    /// <summary>Tray icon context-menu request (NOTIFYICON_VERSION_4 callback event).</summary>
    internal const uint WM_CONTEXTMENU = 0x007B;

    /// <summary>Base of the private application message range.</summary>
    internal const uint WM_APP = 0x8000;

    /// <summary>Base of the <c>WM_USER</c> range; tray <c>NIN_*</c> events live here.</summary>
    internal const uint WM_USER = 0x0400;

    /// <summary>Key pressed (low-level hook wParam).</summary>
    internal const uint WM_KEYDOWN = 0x0100;

    /// <summary>Key released (low-level hook wParam).</summary>
    internal const uint WM_KEYUP = 0x0101;

    /// <summary>Key pressed while Alt is held, or F10 (low-level hook wParam).</summary>
    internal const uint WM_SYSKEYDOWN = 0x0104;

    /// <summary>Key released while Alt is held (low-level hook wParam).</summary>
    internal const uint WM_SYSKEYUP = 0x0105;

    /// <summary>Parent value that creates a message-only window (no UI, no broadcasts, invisible to enumeration).</summary>
    internal static readonly nint HWND_MESSAGE = -3;

    // ───── Window management ─────

    /// <summary>Window procedure signature; kept alive by its owner for the window's whole lifetime.</summary>
    /// <param name="hwnd">Target window.</param>
    /// <param name="msg">Message id.</param>
    /// <param name="wParam">Message parameter.</param>
    /// <param name="lParam">Message parameter.</param>
    /// <returns>Message-specific result.</returns>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

    /// <summary>Window class registration data (<c>WNDCLASSEXW</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WNDCLASSEXW
    {
        /// <summary>Must be <c>sizeof(WNDCLASSEXW)</c>.</summary>
        public uint cbSize;
        /// <summary>Class styles (<c>CS_*</c>).</summary>
        public uint style;
        /// <summary>Function pointer to the window procedure.</summary>
        public nint lpfnWndProc;
        /// <summary>Extra class bytes.</summary>
        public int cbClsExtra;
        /// <summary>Extra window bytes.</summary>
        public int cbWndExtra;
        /// <summary>Module instance that owns the class.</summary>
        public nint hInstance;
        /// <summary>Class icon.</summary>
        public nint hIcon;
        /// <summary>Class cursor.</summary>
        public nint hCursor;
        /// <summary>Background brush.</summary>
        public nint hbrBackground;
        /// <summary>Menu resource name.</summary>
        public nint lpszMenuName;
        /// <summary>Pointer to the NUL-terminated UTF-16 class name (must stay valid while registered).</summary>
        public nint lpszClassName;
        /// <summary>Small class icon.</summary>
        public nint hIconSm;
    }

    /// <summary>A queued message (<c>MSG</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        /// <summary>Target window.</summary>
        public nint hwnd;
        /// <summary>Message id.</summary>
        public uint message;
        /// <summary>Parameter.</summary>
        public nint wParam;
        /// <summary>Parameter.</summary>
        public nint lParam;
        /// <summary>Post time.</summary>
        public uint time;
        /// <summary>Cursor position at post time.</summary>
        public POINT pt;
        /// <summary>Private.</summary>
        public uint lPrivate;
    }

    /// <summary>A screen or client point.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        /// <summary>X coordinate.</summary>
        public int X;
        /// <summary>Y coordinate.</summary>
        public int Y;
    }

    /// <summary>A rectangle (exclusive right/bottom).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        /// <summary>Left edge.</summary>
        public int Left;
        /// <summary>Top edge.</summary>
        public int Top;
        /// <summary>Right edge (exclusive).</summary>
        public int Right;
        /// <summary>Bottom edge (exclusive).</summary>
        public int Bottom;
    }

    /// <summary>Registers a window class.</summary>
    /// <param name="lpwcx">Class description.</param>
    /// <returns>The class atom, or 0 on failure (see last error).</returns>
    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    internal static partial ushort RegisterClassEx(in WNDCLASSEXW lpwcx);

    /// <summary>Unregisters a window class (all its windows must be destroyed first).</summary>
    /// <param name="lpClassName">Class name.</param>
    /// <param name="hInstance">Owning module.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterClass(string lpClassName, nint hInstance);

    /// <summary>Creates a window.</summary>
    /// <param name="dwExStyle">Extended style.</param>
    /// <param name="lpClassName">Registered class name.</param>
    /// <param name="lpWindowName">Window title.</param>
    /// <param name="dwStyle">Style.</param>
    /// <param name="x">X.</param>
    /// <param name="y">Y.</param>
    /// <param name="nWidth">Width.</param>
    /// <param name="nHeight">Height.</param>
    /// <param name="hWndParent">Parent, or <see cref="HWND_MESSAGE"/> for a message-only window.</param>
    /// <param name="hMenu">Menu or child id.</param>
    /// <param name="hInstance">Module instance.</param>
    /// <param name="lpParam">Creation parameter.</param>
    /// <returns>The window handle, or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    /// <summary>Destroys a window; must be called on the window's own thread.</summary>
    /// <param name="hWnd">The window.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint hWnd);

    /// <summary>Default message processing.</summary>
    /// <param name="hWnd">Window.</param>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter.</param>
    /// <returns>Message result.</returns>
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    internal static partial nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>Retrieves the next message, blocking until one arrives.</summary>
    /// <param name="lpMsg">Receives the message.</param>
    /// <param name="hWnd">Window filter (0 = any on this thread).</param>
    /// <param name="wMsgFilterMin">Min message filter.</param>
    /// <param name="wMsgFilterMax">Max message filter.</param>
    /// <returns>&gt;0 for a message, 0 for <c>WM_QUIT</c>, -1 on error.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
    internal static partial int GetMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    /// <summary>Translates virtual-key messages into character messages.</summary>
    /// <param name="lpMsg">The message.</param>
    /// <returns>Whether a character message was produced.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TranslateMessage(in MSG lpMsg);

    /// <summary>Dispatches a message to its window procedure.</summary>
    /// <param name="lpMsg">The message.</param>
    /// <returns>The window procedure's result.</returns>
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial nint DispatchMessage(in MSG lpMsg);

    /// <summary>Posts a message to a window's queue without waiting.</summary>
    /// <param name="hWnd">Target window.</param>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter.</param>
    /// <returns><see langword="true"/> when queued.</returns>
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    /// <summary>Posts <c>WM_QUIT</c> to the calling thread, ending its <see cref="GetMessage"/> loop.</summary>
    /// <param name="nExitCode">Exit code carried in wParam.</param>
    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int nExitCode);

    /// <summary>Creates or resets a timer that posts <see cref="WM_TIMER"/>.</summary>
    /// <param name="hWnd">Window receiving the ticks.</param>
    /// <param name="nIDEvent">Timer id (re-using an id resets that timer).</param>
    /// <param name="uElapse">Interval in ms.</param>
    /// <param name="lpTimerFunc">Callback (0 = post WM_TIMER).</param>
    /// <returns>Non-zero on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    /// <summary>Destroys a timer.</summary>
    /// <param name="hWnd">Owning window.</param>
    /// <param name="uIDEvent">Timer id.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool KillTimer(nint hWnd, nuint uIDEvent);

    /// <summary>Registers (or looks up) a system-wide message id by name, e.g. <c>TaskbarCreated</c>.</summary>
    /// <param name="lpString">Message name.</param>
    /// <returns>The message id (0xC000–0xFFFF), or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string lpString);

    /// <summary>Whether a handle identifies an existing window.</summary>
    /// <param name="hWnd">Handle.</param>
    /// <returns><see langword="true"/> for a live window.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(nint hWnd);

    /// <summary>Whether a window is minimized.</summary>
    /// <param name="hWnd">Window.</param>
    /// <returns><see langword="true"/> when minimized.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(nint hWnd);

    /// <summary>Whether a window has the <c>WS_VISIBLE</c> style (it may still be covered, off-screen or cloaked).</summary>
    /// <param name="hWnd">Window.</param>
    /// <returns><see langword="true"/> when the window and its parents are visible.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint hWnd);

    /// <summary>A window's rectangle in screen coordinates (physical pixels for a DPI-aware caller), invisible resize borders included.</summary>
    /// <param name="hWnd">Window.</param>
    /// <param name="lpRect">Receives the rectangle.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint hWnd, out RECT lpRect);

    /// <summary>A window's class name.</summary>
    /// <param name="hWnd">Window.</param>
    /// <param name="lpClassName">Output buffer (a raw pointer: <c>[Out] char[]</c> would need runtime marshalling).</param>
    /// <param name="nMaxCount">Buffer length in chars, terminating NUL included.</param>
    /// <returns>Characters copied (without the NUL), or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", SetLastError = true)]
    internal static unsafe partial int GetClassName(nint hWnd, char* lpClassName, int nMaxCount);

    /// <summary>Sets a window's show state.</summary>
    /// <param name="hWnd">Window.</param>
    /// <param name="nCmdShow"><c>SW_*</c> command.</param>
    /// <returns>Whether the window was previously visible.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(nint hWnd, int nCmdShow);

    /// <summary><c>SW_RESTORE</c>: activate and restore a minimized window.</summary>
    internal const int SW_RESTORE = 9;

    /// <summary>The current foreground (active top-level) window.</summary>
    /// <returns>The window, or 0 during activation transitions.</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    /// <summary>Asks to bring a window to the foreground; subject to the foreground lock rules.</summary>
    /// <param name="hWnd">Window.</param>
    /// <returns><see langword="true"/> when the window was brought to the foreground.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(nint hWnd);

    /// <summary>Brings a window to the top of the Z order (activates it when top-level).</summary>
    /// <param name="hWnd">Window.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BringWindowToTop(nint hWnd);

    /// <summary>Shares input state (focus, active window, key state) between two threads.</summary>
    /// <param name="idAttach">Thread to attach.</param>
    /// <param name="idAttachTo">Thread to attach to.</param>
    /// <param name="fAttach"><see langword="true"/> to attach, <see langword="false"/> to detach.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    /// <summary>Gets the thread (and process) that created a window.</summary>
    /// <param name="hWnd">Window.</param>
    /// <param name="lpdwProcessId">Receives the process id.</param>
    /// <returns>The thread id, or 0 for an invalid window.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    /// <summary>Root/owner ancestor of a window.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="gaFlags"><c>GA_*</c> flag.</param>
    /// <returns>The ancestor window.</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint GetAncestor(nint hwnd, uint gaFlags);

    /// <summary><c>GA_ROOTOWNER</c>: the owned-window chain's root.</summary>
    internal const uint GA_ROOTOWNER = 3;

    /// <summary>GUI state of a thread (<c>GUITHREADINFO</c>): focus, caret, capture…</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GUITHREADINFO
    {
        /// <summary>Must be <c>sizeof(GUITHREADINFO)</c>.</summary>
        public uint cbSize;
        /// <summary><c>GUI_*</c> flags (e.g. caret blinking, in menu mode).</summary>
        public uint flags;
        /// <summary>Active window.</summary>
        public nint hwndActive;
        /// <summary>Focused window.</summary>
        public nint hwndFocus;
        /// <summary>Mouse capture window.</summary>
        public nint hwndCapture;
        /// <summary>Menu owner window.</summary>
        public nint hwndMenuOwner;
        /// <summary>Move/size loop window.</summary>
        public nint hwndMoveSize;
        /// <summary>Window owning the system caret (0 when the app draws its own caret).</summary>
        public nint hwndCaret;
        /// <summary>Caret rectangle in <see cref="hwndCaret"/> client coordinates.</summary>
        public RECT rcCaret;
    }

    /// <summary>Reads a GUI thread's focus/caret state.</summary>
    /// <param name="idThread">Thread id (0 = foreground thread).</param>
    /// <param name="pgui">In: <c>cbSize</c> set; out: the state.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO pgui);

    /// <summary>Converts a client point to screen coordinates.</summary>
    /// <param name="hWnd">Window whose client area the point is in.</param>
    /// <param name="lpPoint">In/out point.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    /// <summary>Current cursor position in screen coordinates.</summary>
    /// <param name="lpPoint">Receives the position.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT lpPoint);

    /// <summary>
    /// Binds the calling thread to a desktop (used only to run clipboard tests inside a private window
    /// station). Fails with <c>ERROR_BUSY</c> once the thread owns any window or hook — including COM's
    /// hidden STA window.
    /// </summary>
    /// <param name="hDesktop">Desktop handle from <c>CreateDesktop</c>/<c>OpenDesktop</c>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetThreadDesktop(nint hDesktop);

    // ───── Clipboard ─────

    /// <summary>Starts sending <see cref="WM_CLIPBOARDUPDATE"/> to a window.</summary>
    /// <param name="hwnd">Listener window.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AddClipboardFormatListener(nint hwnd);

    /// <summary>Stops sending <see cref="WM_CLIPBOARDUPDATE"/> to a window.</summary>
    /// <param name="hwnd">Listener window.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RemoveClipboardFormatListener(nint hwnd);

    /// <summary>The window-station clipboard serial number (incremented on every change).</summary>
    /// <returns>The sequence number (0 if the caller has no window-station access).</returns>
    [LibraryImport("user32.dll")]
    internal static partial uint GetClipboardSequenceNumber();

    /// <summary>Opens the clipboard; fails while another window holds it open.</summary>
    /// <param name="hWndNewOwner">Window to associate (required for <see cref="EmptyClipboard"/> to set an owner).</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(nint hWndNewOwner);

    /// <summary>Closes the clipboard (must pair every successful <see cref="OpenClipboard"/>).</summary>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();

    /// <summary>Empties the clipboard and makes the opener the owner.</summary>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EmptyClipboard();

    /// <summary>Enumerates available formats (original ones first, then synthesized ones).</summary>
    /// <param name="format">Previous format (0 to start).</param>
    /// <returns>Next format, or 0 at the end/on error.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint EnumClipboardFormats(uint format);

    /// <summary>Gets a format's data handle (renders delayed formats on demand).</summary>
    /// <param name="uFormat">Format id.</param>
    /// <returns>The handle (owned by the clipboard — never free it), or 0.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint GetClipboardData(uint uFormat);

    /// <summary>Places data on the clipboard; on success the system owns <paramref name="hMem"/>.</summary>
    /// <param name="uFormat">Format id.</param>
    /// <param name="hMem">A <c>GMEM_MOVEABLE</c> HGLOBAL (or GDI handle for GDI formats).</param>
    /// <returns><paramref name="hMem"/> on success, 0 on failure (then the caller still owns and must free it).</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetClipboardData(uint uFormat, nint hMem);

    /// <summary>Whether a format is on the clipboard (does not require opening it).</summary>
    /// <param name="format">Format id.</param>
    /// <returns><see langword="true"/> when available.</returns>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsClipboardFormatAvailable(uint format);

    /// <summary>Registers (or looks up) a clipboard format by name; idempotent per session.</summary>
    /// <param name="lpszFormat">Format name.</param>
    /// <returns>The format id (0xC000–0xFFFF), or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterClipboardFormat(string lpszFormat);

    /// <summary>Gets a registered format's name (fails for standard formats).</summary>
    /// <param name="format">Format id.</param>
    /// <param name="lpszFormatName">Pinned output buffer (a raw pointer: <c>[Out] char[]</c> would need runtime marshalling).</param>
    /// <param name="cchMaxCount">Buffer length in chars.</param>
    /// <returns>Characters copied, or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetClipboardFormatNameW", SetLastError = true)]
    internal static unsafe partial int GetClipboardFormatName(uint format, char* lpszFormatName, int cchMaxCount);

    /// <summary>Window that owns the current clipboard content (0 if emptied with a NULL owner).</summary>
    /// <returns>The owner window.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint GetClipboardOwner();

    /// <summary>Window that currently has the clipboard open (diagnostics for "clipboard busy").</summary>
    /// <returns>The window, or 0.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint GetOpenClipboardWindow();

    // ───── Keyboard / input ─────

    /// <summary>Low-level keyboard hook procedure signature.</summary>
    /// <param name="nCode">Hook code (&lt;0 = pass to next hook without processing).</param>
    /// <param name="wParam">Key message (<see cref="WM_KEYDOWN"/> etc.).</param>
    /// <param name="lParam">Pointer to <see cref="KBDLLHOOKSTRUCT"/>.</param>
    /// <returns>Non-zero to swallow the event; otherwise the result of <see cref="CallNextHookEx"/>.</returns>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint HookProc(int nCode, nint wParam, nint lParam);

    /// <summary><c>WH_KEYBOARD_LL</c> hook id.</summary>
    internal const int WH_KEYBOARD_LL = 13;

    /// <summary><c>LLKHF_INJECTED</c>: the event came from <c>SendInput</c>/<c>keybd_event</c>.</summary>
    internal const uint LLKHF_INJECTED = 0x10;

    /// <summary>Low-level keyboard event data.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct KBDLLHOOKSTRUCT
    {
        /// <summary>Virtual-key code.</summary>
        public uint vkCode;
        /// <summary>Hardware scan code.</summary>
        public uint scanCode;
        /// <summary><c>LLKHF_*</c> flags.</summary>
        public uint flags;
        /// <summary>Event time.</summary>
        public uint time;
        /// <summary>Extra info (set by injectors).</summary>
        public nuint dwExtraInfo;
    }

    /// <summary>Installs a hook.</summary>
    /// <param name="idHook">Hook type.</param>
    /// <param name="lpfn">Hook procedure pointer (must stay alive until unhooked).</param>
    /// <param name="hmod">Module handle (for LL hooks any module of the process works).</param>
    /// <param name="dwThreadId">0 for global LL hooks.</param>
    /// <returns>The hook handle, or 0 on failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial nint SetWindowsHookEx(int idHook, nint lpfn, nint hmod, uint dwThreadId);

    /// <summary>Removes a hook.</summary>
    /// <param name="hhk">Hook handle.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(nint hhk);

    /// <summary>Passes a hook event to the next hook.</summary>
    /// <param name="hhk">Ignored.</param>
    /// <param name="nCode">Hook code.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter.</param>
    /// <returns>The next hook's result.</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    /// <summary>Asynchronous (physical + injected) key state; bit 15 = currently down.</summary>
    /// <param name="vKey">Virtual key.</param>
    /// <returns>The state bits.</returns>
    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int vKey);

    /// <summary>Registers a system-wide hotkey; fails with 1409 when another thread owns the combination.</summary>
    /// <param name="hWnd">Window receiving <see cref="WM_HOTKEY"/>.</param>
    /// <param name="id">Hotkey id.</param>
    /// <param name="fsModifiers"><c>MOD_*</c> flags.</param>
    /// <param name="vk">Virtual key.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    /// <summary>Unregisters a hotkey.</summary>
    /// <param name="hWnd">Registering window.</param>
    /// <param name="id">Hotkey id.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(nint hWnd, int id);

    /// <summary><c>MOD_NOREPEAT</c>: do not repeat WM_HOTKEY while the combination is held.</summary>
    internal const uint MOD_NOREPEAT = 0x4000;

    /// <summary><c>ERROR_HOTKEY_ALREADY_REGISTERED</c>.</summary>
    internal const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    /// <summary><c>INPUT_MOUSE</c>.</summary>
    internal const uint INPUT_MOUSE = 0;

    /// <summary><c>INPUT_KEYBOARD</c>.</summary>
    internal const uint INPUT_KEYBOARD = 1;

    /// <summary><c>KEYEVENTF_KEYUP</c>.</summary>
    internal const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary><c>KEYEVENTF_EXTENDEDKEY</c>: the key is an extended key (right Ctrl, the arrows, the numpad's Enter, …).</summary>
    internal const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    /// <summary><c>KEYEVENTF_UNICODE</c>: <c>wScan</c> is a UTF-16 code unit, sent as <c>VK_PACKET</c>.</summary>
    internal const uint KEYEVENTF_UNICODE = 0x0004;

    /// <summary><c>VK_PACKET</c>: the virtual key of a character typed with <see cref="KEYEVENTF_UNICODE"/>.</summary>
    internal const uint VK_PACKET = 0xE7;

    /// <summary><c>LLKHF_EXTENDED</c>: a low-level keyboard event of an extended key.</summary>
    internal const uint LLKHF_EXTENDED = 0x01;

    /// <summary><c>LLKHF_UP</c>: a low-level keyboard event of a key-up.</summary>
    internal const uint LLKHF_UP = 0x80;

    /// <summary>Synthetic input event (<c>INPUT</c>); the union is laid out at the platform's natural alignment.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        /// <summary><see cref="INPUT_MOUSE"/> or <see cref="INPUT_KEYBOARD"/>.</summary>
        public uint type;
        /// <summary>Event payload.</summary>
        public InputUnion u;
    }

    /// <summary>Payload union of <see cref="INPUT"/>.</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        /// <summary>Mouse payload (the largest member; defines the union size).</summary>
        [FieldOffset(0)] public MOUSEINPUT mi;
        /// <summary>Keyboard payload.</summary>
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    /// <summary>Mouse event payload.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        /// <summary>X delta/position.</summary>
        public int dx;
        /// <summary>Y delta/position.</summary>
        public int dy;
        /// <summary>Wheel/X-button data.</summary>
        public uint mouseData;
        /// <summary><c>MOUSEEVENTF_*</c> flags (0 = no-op event).</summary>
        public uint dwFlags;
        /// <summary>Timestamp (0 = system).</summary>
        public uint time;
        /// <summary>Extra info.</summary>
        public nint dwExtraInfo;
    }

    /// <summary>Keyboard event payload.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        /// <summary>Virtual key.</summary>
        public ushort wVk;
        /// <summary>Scan code.</summary>
        public ushort wScan;
        /// <summary><c>KEYEVENTF_*</c> flags.</summary>
        public uint dwFlags;
        /// <summary>Timestamp (0 = system).</summary>
        public uint time;
        /// <summary>Extra info.</summary>
        public nint dwExtraInfo;
    }

    /// <summary>Injects synthetic input into the system input stream.</summary>
    /// <param name="cInputs">Number of events.</param>
    /// <param name="pInputs">Events.</param>
    /// <param name="cbSize">Must be <c>sizeof(INPUT)</c>.</param>
    /// <returns>Events injected (0 when blocked, e.g. by UIPI towards an elevated foreground app).</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint SendInput(uint cInputs, [In] INPUT[] pInputs, int cbSize);

    // ───── Tray icon & menus ─────

    /// <summary>Tray icon data (<c>NOTIFYICONDATAW</c>, full Vista+ layout).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct NOTIFYICONDATAW
    {
        /// <summary>Must be <c>sizeof(NOTIFYICONDATAW)</c>.</summary>
        public uint cbSize;
        /// <summary>Window receiving callback messages.</summary>
        public nint hWnd;
        /// <summary>Icon id (per window).</summary>
        public uint uID;
        /// <summary><c>NIF_*</c> flags naming the valid members.</summary>
        public uint uFlags;
        /// <summary>Callback message id.</summary>
        public uint uCallbackMessage;
        /// <summary>Icon handle.</summary>
        public nint hIcon;
        /// <summary>Tooltip text (NUL-terminated).</summary>
        public fixed char szTip[128];
        /// <summary>Icon state.</summary>
        public uint dwState;
        /// <summary>Valid state bits.</summary>
        public uint dwStateMask;
        /// <summary>Balloon text.</summary>
        public fixed char szInfo[256];
        /// <summary>Balloon timeout / interface version (union).</summary>
        public uint uTimeoutOrVersion;
        /// <summary>Balloon title.</summary>
        public fixed char szInfoTitle[64];
        /// <summary>Balloon flags.</summary>
        public uint dwInfoFlags;
        /// <summary>Icon GUID (unused).</summary>
        public Guid guidItem;
        /// <summary>Balloon icon.</summary>
        public nint hBalloonIcon;
    }

    /// <summary>Adds, modifies or deletes a tray icon.</summary>
    /// <param name="dwMessage"><c>NIM_*</c> command.</param>
    /// <param name="lpData">Icon data.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Shell_NotifyIcon(uint dwMessage, in NOTIFYICONDATAW lpData);

    /// <summary>Creates an empty popup menu.</summary>
    /// <returns>The menu handle, or 0.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint CreatePopupMenu();

    /// <summary>Appends an item to a menu.</summary>
    /// <param name="hMenu">Menu.</param>
    /// <param name="uFlags"><c>MF_*</c> flags.</param>
    /// <param name="uIDNewItem">Command id.</param>
    /// <param name="lpNewItem">Item text.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AppendMenu(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    /// <summary>Destroys a menu.</summary>
    /// <param name="hMenu">Menu.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyMenu(nint hMenu);

    /// <summary>Shows a popup menu and (with <c>TPM_RETURNCMD</c>) returns the chosen command id.</summary>
    /// <param name="hMenu">Menu.</param>
    /// <param name="uFlags"><c>TPM_*</c> flags.</param>
    /// <param name="x">Screen X.</param>
    /// <param name="y">Screen Y.</param>
    /// <param name="hwnd">Owner window (must be foreground for correct dismissal).</param>
    /// <param name="lptpm">Exclusion rectangle (0 = none).</param>
    /// <returns>The chosen command id, or 0.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);

    /// <summary>Loads an icon/image.</summary>
    /// <param name="hInst">Module (0 with <c>LR_LOADFROMFILE</c>).</param>
    /// <param name="name">File path or resource name.</param>
    /// <param name="type"><c>IMAGE_ICON</c> etc.</param>
    /// <param name="cx">Desired width.</param>
    /// <param name="cy">Desired height.</param>
    /// <param name="fuLoad"><c>LR_*</c> flags.</param>
    /// <returns>The handle, or 0.</returns>
    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint LoadImage(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    /// <summary>Destroys an icon created by <see cref="LoadImage"/>.</summary>
    /// <param name="hIcon">Icon.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(nint hIcon);

    /// <summary>System metric for a specific DPI (PMv2-correct).</summary>
    /// <param name="nIndex"><c>SM_*</c> index.</param>
    /// <param name="dpi">DPI.</param>
    /// <returns>The metric.</returns>
    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetricsForDpi(int nIndex, uint dpi);

    /// <summary>System DPI.</summary>
    /// <returns>The DPI.</returns>
    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    // ───── Monitors ─────

    /// <summary>Monitor information (<c>MONITORINFO</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        /// <summary>Must be <c>sizeof(MONITORINFO)</c>.</summary>
        public uint cbSize;
        /// <summary>Full monitor rectangle.</summary>
        public RECT rcMonitor;
        /// <summary>Work area (excludes taskbar).</summary>
        public RECT rcWork;
        /// <summary><c>MONITORINFOF_PRIMARY</c> etc.</summary>
        public uint dwFlags;
    }

    /// <summary>Monitor containing (or nearest to) a point.</summary>
    /// <param name="pt">Screen point.</param>
    /// <param name="dwFlags"><c>MONITOR_DEFAULTTONEAREST</c> = 2.</param>
    /// <returns>The monitor handle.</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    /// <summary>Monitor containing (or nearest to) a window.</summary>
    /// <param name="hwnd">Window.</param>
    /// <param name="dwFlags"><c>MONITOR_DEFAULTTONEAREST</c> = 2.</param>
    /// <returns>The monitor handle.</returns>
    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    /// <summary>Monitor rectangles.</summary>
    /// <param name="hMonitor">Monitor.</param>
    /// <param name="lpmi">In: <c>cbSize</c>; out: info.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    /// <summary>Effective DPI of a monitor.</summary>
    /// <param name="hmonitor">Monitor.</param>
    /// <param name="dpiType">0 = effective DPI.</param>
    /// <param name="dpiX">Horizontal DPI.</param>
    /// <param name="dpiY">Vertical DPI.</param>
    /// <returns>HRESULT.</returns>
    [LibraryImport("shcore.dll")]
    internal static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    // ───── Memory, processes, modules ─────

    /// <summary><c>GMEM_MOVEABLE</c>: required for clipboard HGLOBALs.</summary>
    internal const uint GMEM_MOVEABLE = 0x0002;

    /// <summary>Allocates global memory.</summary>
    /// <param name="uFlags"><c>GMEM_*</c> flags.</param>
    /// <param name="dwBytes">Size.</param>
    /// <returns>The handle, or 0.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    /// <summary>Locks global memory and returns a pointer to it.</summary>
    /// <param name="hMem">Handle.</param>
    /// <returns>Pointer, or 0 (e.g. not an HGLOBAL, or discarded).</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalLock(nint hMem);

    /// <summary>Unlocks global memory.</summary>
    /// <param name="hMem">Handle.</param>
    /// <returns><see langword="true"/> while still locked; <see langword="false"/> when unlocked (check last error for real failures).</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalUnlock(nint hMem);

    /// <summary>Size of a global memory block (may exceed the size requested at allocation).</summary>
    /// <param name="hMem">Handle.</param>
    /// <returns>Size in bytes, or 0 on failure.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nuint GlobalSize(nint hMem);

    /// <summary>Frees global memory.</summary>
    /// <param name="hMem">Handle.</param>
    /// <returns>0 on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalFree(nint hMem);

    /// <summary>Frees memory allocated by <c>LocalAlloc</c> (e.g. NCrypt output buffers).</summary>
    /// <param name="hMem">Handle.</param>
    /// <returns>0 on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint LocalFree(nint hMem);

    /// <summary>Module handle of a loaded module (<see langword="null"/> = the process EXE).</summary>
    /// <param name="lpModuleName">Module name or <see langword="null"/>.</param>
    /// <returns>The handle, or 0.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetModuleHandle(string? lpModuleName);

    /// <summary>Native id of the calling thread.</summary>
    /// <returns>The thread id.</returns>
    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    /// <summary><c>MUI_LANGUAGE_NAME</c>: the language list holds names (<c>zh-CN</c>), not hexadecimal ids.</summary>
    internal const uint MUI_LANGUAGE_NAME = 0x8;

    /// <summary>
    /// Sets the languages Windows' resource loader prefers for this process (the <c>.mui</c> files of every DLL it
    /// loads strings from, WinUI's own included).
    /// </summary>
    /// <param name="dwFlags"><see cref="MUI_LANGUAGE_NAME"/>.</param>
    /// <param name="pwszLanguagesBuffer">
    /// The names, each followed by a NUL; the marshaller adds the final NUL that ends the list. <see langword="null"/>
    /// clears the process's preference.
    /// </param>
    /// <param name="pulNumLanguages">How many languages Windows accepted.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessPreferredUILanguages(uint dwFlags, string? pwszLanguagesBuffer, out uint pulNumLanguages);

    /// <summary><c>PROCESS_QUERY_LIMITED_INFORMATION</c>: enough for the image path, allowed even for most elevated processes.</summary>
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    /// <summary>Opens a process handle.</summary>
    /// <param name="dwDesiredAccess">Access mask.</param>
    /// <param name="bInheritHandle">Inheritable.</param>
    /// <param name="dwProcessId">Process id.</param>
    /// <returns>The handle (close with <see cref="CloseHandle"/>), or 0.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    /// <summary>Closes a kernel handle.</summary>
    /// <param name="hObject">Handle.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint hObject);

    /// <summary><c>TOKEN_QUERY</c>: read a token's information (its integrity level).</summary>
    internal const uint TOKEN_QUERY = 0x0008;

    /// <summary><c>TokenIntegrityLevel</c>: the <c>TOKEN_INFORMATION_CLASS</c> value that returns a <c>TOKEN_MANDATORY_LABEL</c>.</summary>
    internal const int TokenIntegrityLevel = 25;

    /// <summary>Opens a process's access token.</summary>
    /// <param name="processHandle">A process handle with <see cref="PROCESS_QUERY_LIMITED_INFORMATION"/>.</param>
    /// <param name="desiredAccess">Token access, e.g. <see cref="TOKEN_QUERY"/>.</param>
    /// <param name="tokenHandle">The token handle (close with <see cref="CloseHandle"/>).</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    /// <summary>Reads one class of token information into a caller buffer (call with 0 bytes first to learn the size).</summary>
    /// <param name="tokenHandle">Token with <see cref="TOKEN_QUERY"/>.</param>
    /// <param name="tokenInformationClass">The class, e.g. <see cref="TokenIntegrityLevel"/>.</param>
    /// <param name="tokenInformation">Buffer, or 0 to ask for the size.</param>
    /// <param name="tokenInformationLength">Buffer size in bytes.</param>
    /// <param name="returnLength">Bytes needed or written.</param>
    /// <returns><see langword="true"/> on success (false with ERROR_INSUFFICIENT_BUFFER for the size query).</returns>
    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTokenInformation(nint tokenHandle, int tokenInformationClass, nint tokenInformation, int tokenInformationLength, out int returnLength);

    /// <summary>Pointer to a SID's sub-authority count (a byte).</summary>
    /// <param name="sid">The SID.</param>
    /// <returns>Pointer into the SID.</returns>
    [LibraryImport("advapi32.dll")]
    internal static partial nint GetSidSubAuthorityCount(nint sid);

    /// <summary>Pointer to one of a SID's sub-authorities (a 32-bit value).</summary>
    /// <param name="sid">The SID.</param>
    /// <param name="subAuthority">Zero-based index.</param>
    /// <returns>Pointer into the SID.</returns>
    [LibraryImport("advapi32.dll")]
    internal static partial nint GetSidSubAuthority(nint sid, uint subAuthority);

    /// <summary>Pseudo-handle of the calling process (needs no closing).</summary>
    /// <returns>The pseudo-handle.</returns>
    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    /// <summary>Full Win32 path of a process image.</summary>
    /// <param name="hProcess">Process handle with query access.</param>
    /// <param name="dwFlags">0 = Win32 path format.</param>
    /// <param name="lpExeName">Pinned output buffer.</param>
    /// <param name="lpdwSize">In: buffer chars; out: chars written.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool QueryFullProcessImageName(nint hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);

    /// <summary>Process id of the client connected to a named pipe instance (for the command-line audit log).</summary>
    /// <param name="pipe">Server end of a connected pipe.</param>
    /// <param name="clientProcessId">The client's process id.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);

    // ───── Environment ─────

    /// <summary><c>WM_SETTINGCHANGE</c>: broadcast after editing the user environment so Explorer (and new processes it starts) pick it up.</summary>
    internal const uint WM_SETTINGCHANGE = 0x001A;

    /// <summary><c>HWND_BROADCAST</c>: all top-level windows.</summary>
    internal const nint HWND_BROADCAST = 0xFFFF;

    /// <summary><c>SMTO_ABORTIFHUNG</c>: don't wait on hung windows during a broadcast.</summary>
    internal const uint SMTO_ABORTIFHUNG = 0x0002;

    /// <summary>Sends a message with a timeout (a plain broadcast <c>SendMessage</c> would hang on any unresponsive window).</summary>
    /// <param name="hWnd">Target (or <see cref="HWND_BROADCAST"/>).</param>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">String parameter (e.g. <c>"Environment"</c>).</param>
    /// <param name="flags"><c>SMTO_*</c>.</param>
    /// <param name="timeout">Per-window timeout in ms.</param>
    /// <param name="result">Message result.</param>
    /// <returns>Non-zero on success.</returns>
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint SendMessageTimeout(nint hWnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    // ───── Registry change notification (the Win+R history watch) ─────

    /// <summary><c>REG_NOTIFY_CHANGE_NAME</c>: a subkey was added or deleted (used on the parent while the watched key does not exist).</summary>
    internal const uint REG_NOTIFY_CHANGE_NAME = 0x00000001;

    /// <summary><c>REG_NOTIFY_CHANGE_LAST_SET</c>: a value of the key was added, changed or deleted.</summary>
    internal const uint REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;

    /// <summary>
    /// Asks Windows to signal <paramref name="hEvent"/> at the next change of <paramref name="hKey"/>. One change,
    /// one signal: call again after each one to keep watching.
    /// </summary>
    /// <remarks>
    /// The registration belongs to the calling <b>thread</b>: when that thread exits, the event is signaled and the
    /// watch ends. Make it on a thread that lives as long as the watch (never a pool thread).
    /// </remarks>
    /// <param name="hKey">Open key with <c>KEY_NOTIFY</c> access (<c>KEY_READ</c> includes it).</param>
    /// <param name="bWatchSubtree">Also report changes below the key.</param>
    /// <param name="dwNotifyFilter"><c>REG_NOTIFY_CHANGE_*</c> flags.</param>
    /// <param name="hEvent">The event to signal (required for asynchronous use).</param>
    /// <param name="fAsynchronous">Return at once and signal the event later (as opposed to blocking until a change).</param>
    /// <returns>A Win32 error code, 0 on success (the registry API returns it; it does not set the last error).</returns>
    [LibraryImport("advapi32.dll")]
    internal static partial int RegNotifyChangeKeyValue(
        Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey,
        [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        uint dwNotifyFilter,
        Microsoft.Win32.SafeHandles.SafeWaitHandle hEvent,
        [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);

    /// <summary>
    /// Reads a key's metadata. Only the last-write time is used here; every other output is optional and passed as
    /// 0 ("not wanted"). For the Win+R history that time is when its newest command ran — the only time Windows keeps.
    /// </summary>
    /// <param name="hKey">Open key with <c>KEY_QUERY_VALUE</c> access.</param>
    /// <param name="lpClass">Class buffer (0).</param>
    /// <param name="lpcchClass">Class buffer size (0).</param>
    /// <param name="lpReserved">Reserved (0).</param>
    /// <param name="lpcSubKeys">Subkey count (0).</param>
    /// <param name="lpcbMaxSubKeyLen">Longest subkey name (0).</param>
    /// <param name="lpcbMaxClassLen">Longest class (0).</param>
    /// <param name="lpcValues">Value count (0).</param>
    /// <param name="lpcbMaxValueNameLen">Longest value name (0).</param>
    /// <param name="lpcbMaxValueLen">Longest value (0).</param>
    /// <param name="lpcbSecurityDescriptor">Security descriptor size (0).</param>
    /// <param name="lpftLastWriteTime">Receives the last-write time as a FILETIME (UTC, 100 ns since 1601).</param>
    /// <returns>A Win32 error code, 0 on success.</returns>
    [LibraryImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW")]
    internal static partial int RegQueryInfoKey(
        Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey,
        nint lpClass,
        nint lpcchClass,
        nint lpReserved,
        nint lpcSubKeys,
        nint lpcbMaxSubKeyLen,
        nint lpcbMaxClassLen,
        nint lpcValues,
        nint lpcbMaxValueNameLen,
        nint lpcbMaxValueLen,
        nint lpcbSecurityDescriptor,
        out long lpftLastWriteTime);

    // ───── Windows' screenshots (the Snipping tab) ─────

    /// <summary>
    /// <c>KF_FLAG_DONT_VERIFY</c>: resolve a known folder's path without checking that it exists (and without creating
    /// it): a profile that never took a screenshot has no Screenshots folder yet, and the watch waits for it.
    /// </summary>
    internal const uint KF_FLAG_DONT_VERIFY = 0x00004000;

    /// <summary><c>KEY_READ</c>: query values, enumerate subkeys, notify — read access to a key (here: a private hive copy).</summary>
    internal const uint KEY_READ = 0x00020019;

    /// <summary>
    /// Resolves a known folder (for the Snipping tab: <c>FOLDERID_Screenshots</c>, which follows a redirected Pictures
    /// folder, e.g. OneDrive's folder backup). The returned string is allocated by the shell, also on some failures, and
    /// must be freed with <see cref="Marshal.FreeCoTaskMem"/> either way.
    /// </summary>
    /// <param name="rfid">The KNOWNFOLDERID.</param>
    /// <param name="dwFlags"><c>KF_FLAG_*</c>.</param>
    /// <param name="hToken">User token; 0 = the calling user.</param>
    /// <param name="ppszPath">Receives the path (CoTaskMem).</param>
    /// <returns>An HRESULT, 0 on success (for example <c>E_FAIL</c> for a folder redirected to something unreachable).</returns>
    [LibraryImport("shell32.dll")]
    internal static partial int SHGetKnownFolderPath(in Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);

    /// <summary>
    /// Loads an application hive (an app-data <c>settings.dat</c>) privately: invisible to other processes, unloaded when
    /// the last handle closes. Loading may replay the hive's logs into the file, so it is only ever given a private copy.
    /// </summary>
    /// <param name="lpFile">The hive file (a copy).</param>
    /// <param name="phkResult">Receives the hive's root key.</param>
    /// <param name="samDesired">Access (<c>KEY_READ</c>).</param>
    /// <param name="dwOptions">0 (sharing with other loaders allowed).</param>
    /// <param name="reserved">0.</param>
    /// <returns>A Win32 error code, 0 on success (the registry API does not set the last error).</returns>
    [LibraryImport("advapi32.dll", EntryPoint = "RegLoadAppKeyW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegLoadAppKey(string lpFile, out Microsoft.Win32.SafeHandles.SafeRegistryHandle phkResult, uint samDesired, uint dwOptions, uint reserved);

    /// <summary>
    /// Reads a value's raw type and bytes. Needed for ApplicationData's own value types (0x5F5E1xx), which
    /// <see cref="Microsoft.Win32.RegistryKey.GetValue(string)"/> does not return.
    /// </summary>
    /// <param name="hKey">Open key with <c>KEY_QUERY_VALUE</c> access.</param>
    /// <param name="lpValueName">Value name.</param>
    /// <param name="lpReserved">0.</param>
    /// <param name="lpType">Receives the registry type.</param>
    /// <param name="lpData">Receives the data; <see langword="null"/> to ask for the size only.</param>
    /// <param name="lpcbData">In: buffer size; out: the data's size.</param>
    /// <returns>A Win32 error code: 0, <c>ERROR_FILE_NOT_FOUND</c> (2) for a missing value, <c>ERROR_MORE_DATA</c> (234) for a short buffer.</returns>
    [LibraryImport("advapi32.dll", EntryPoint = "RegQueryValueExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static unsafe partial int RegQueryValueEx(Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey, string lpValueName, nint lpReserved, out uint lpType, byte* lpData, ref uint lpcbData);

    // ───── Running commands like Win+R ─────

    /// <summary><c>SEE_MASK_INVOKEIDLIST</c>: let the item's shell context-menu handlers run the verb (what the Run dialog does).</summary>
    internal const uint SEE_MASK_INVOKEIDLIST = 0x0000000C;

    /// <summary><c>SEE_MASK_NOASYNC</c>: finish all work before returning (the caller runs on its own thread, which may then end).</summary>
    internal const uint SEE_MASK_NOASYNC = 0x00000100;

    /// <summary><c>SEE_MASK_DOENVSUBST</c>: expand environment variables in the file and directory.</summary>
    internal const uint SEE_MASK_DOENVSUBST = 0x00000200;

    /// <summary><c>SEE_MASK_FLAG_NO_UI</c>: no error message boxes — the panel shows the error itself (consent prompts still appear).</summary>
    internal const uint SEE_MASK_FLAG_NO_UI = 0x00000400;

    /// <summary><c>SEE_MASK_FLAG_LOG_USAGE</c>: count the launch for Start's "most used", as the Run dialog does.</summary>
    internal const uint SEE_MASK_FLAG_LOG_USAGE = 0x04000000;

    /// <summary><c>SW_HIDE</c>: start without showing a window (tests only).</summary>
    internal const int SW_HIDE = 0;

    /// <summary><c>SW_SHOWNORMAL</c>: the Run dialog's show command (the <c>\1</c> in its history).</summary>
    internal const int SW_SHOWNORMAL = 1;

    /// <summary><c>ERROR_FILE_NOT_FOUND</c>.</summary>
    internal const int ERROR_FILE_NOT_FOUND = 2;

    /// <summary><c>ERROR_PATH_NOT_FOUND</c>.</summary>
    internal const int ERROR_PATH_NOT_FOUND = 3;

    /// <summary><c>ERROR_ACCESS_DENIED</c>.</summary>
    internal const int ERROR_ACCESS_DENIED = 5;

    /// <summary><c>ERROR_NO_ASSOCIATION</c>: no app is registered to open the file.</summary>
    internal const int ERROR_NO_ASSOCIATION = 1155;

    /// <summary><c>ERROR_CANCELLED</c>: the user declined the elevation prompt.</summary>
    internal const int ERROR_CANCELLED = 1223;

    /// <summary>
    /// <c>SHELLEXECUTEINFOW</c>. Strings are pointers to pinned UTF-16 buffers, so the struct stays blittable;
    /// sequential layout reproduces the native padding (112 bytes on x64 and ARM64).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SHELLEXECUTEINFOW
    {
        /// <summary>Struct size in bytes.</summary>
        public uint cbSize;

        /// <summary><c>SEE_MASK_*</c> flags.</summary>
        public uint fMask;

        /// <summary>Owner of any UI (consent prompt, errors).</summary>
        public nint hwnd;

        /// <summary>Verb (<c>runas</c> = as administrator), or null for the default.</summary>
        public char* lpVerb;

        /// <summary>File, folder, URI or program to open.</summary>
        public char* lpFile;

        /// <summary>Arguments for a program, or null.</summary>
        public char* lpParameters;

        /// <summary>Working directory, or null.</summary>
        public char* lpDirectory;

        /// <summary>Show command (<c>SW_*</c>).</summary>
        public int nShow;

        /// <summary>Legacy result (an error when ≤ 32).</summary>
        public nint hInstApp;

        /// <summary>Item id list (unused).</summary>
        public nint lpIDList;

        /// <summary>Class name or GUID (unused).</summary>
        public char* lpClass;

        /// <summary>Class key (unused).</summary>
        public nint hkeyClass;

        /// <summary>Hotkey (unused).</summary>
        public uint dwHotKey;

        /// <summary>Icon or monitor union (unused).</summary>
        public nint hIconOrMonitor;

        /// <summary>Process handle (only with <c>SEE_MASK_NOCLOSEPROCESS</c>, which is not used).</summary>
        public nint hProcess;
    }

    /// <summary>Opens a file, folder, URI or program the way Explorer and the Run dialog do.</summary>
    /// <param name="pExecInfo">What to open, how, and with which verb.</param>
    /// <returns><see langword="true"/> on success; otherwise read the last error.</returns>
    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShellExecuteEx(ref SHELLEXECUTEINFOW pExecInfo);

    /// <summary>
    /// Splits a command line into a program and its arguments the strict way Windows evaluates commands (finds the
    /// program, handles quotes); fails for anything that is not a program command (URIs, folders, documents).
    /// </summary>
    /// <param name="pszCmdTemplate">The command line.</param>
    /// <param name="ppszApplication">Receives the program's full path (free with <see cref="Marshal.FreeCoTaskMem"/>).</param>
    /// <param name="ppszCommandLine">Receives the normalized command line (free the same way).</param>
    /// <param name="ppszParameters">Receives the arguments (free the same way; may be 0).</param>
    /// <returns>HRESULT (0 = S_OK).</returns>
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHEvaluateSystemCommandTemplate(string pszCmdTemplate, out nint ppszApplication, out nint ppszCommandLine, out nint ppszParameters);

    // ───── Pointer input (dragging the flyout) ─────

    /// <summary>
    /// Common data of one pointer input frame (<c>POINTER_INFO</c>). Only <see cref="ptPixelLocation"/> is
    /// read; the rest is declared so the layout — and thus that field's offset — matches the native struct.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POINTER_INFO
    {
        /// <summary>Pointer type (<c>PT_TOUCH</c>, <c>PT_PEN</c>, <c>PT_MOUSE</c>…).</summary>
        public uint pointerType;
        /// <summary>Pointer id.</summary>
        public uint pointerId;
        /// <summary>Input frame id.</summary>
        public uint frameId;
        /// <summary><c>POINTER_FLAG_*</c>.</summary>
        public uint pointerFlags;
        /// <summary>Source device handle.</summary>
        public nint sourceDevice;
        /// <summary>Window the input was targeted at.</summary>
        public nint hwndTarget;
        /// <summary>Predicted screen position in physical pixels.</summary>
        public POINT ptPixelLocation;
        /// <summary>Position in HIMETRIC units.</summary>
        public POINT ptHimetricLocation;
        /// <summary>Raw screen position in pixels.</summary>
        public POINT ptPixelLocationRaw;
        /// <summary>Raw position in HIMETRIC units.</summary>
        public POINT ptHimetricLocationRaw;
        /// <summary>Message time.</summary>
        public uint dwTime;
        /// <summary>Coalesced history frames.</summary>
        public uint historyCount;
        /// <summary>Wheel/hwheel delta for mouse pointers.</summary>
        public int InputData;
        /// <summary>Modifier key state (<c>POINTER_MOD_*</c>).</summary>
        public uint dwKeyStates;
        /// <summary>High-resolution timestamp.</summary>
        public ulong PerformanceCount;
        /// <summary>Button transition of this frame.</summary>
        public int ButtonChangeType;
    }

    /// <summary>
    /// Reads the current frame of a pointer (the one whose message this thread is processing).
    /// </summary>
    /// <param name="pointerId">System pointer id.</param>
    /// <param name="pointerInfo">Receives the frame.</param>
    /// <returns><see langword="false"/> when the id is unknown to this thread (e.g. not a WM_POINTER pointer).</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerInfo(uint pointerId, out POINTER_INFO pointerInfo);

    // ───── DPAPI-NG (CNG data protection) ─────

    /// <summary><c>NCRYPT_SILENT_FLAG</c>: never show UI (e.g. for descriptors that could prompt).</summary>
    internal const uint NCRYPT_SILENT_FLAG = 0x40;

    /// <summary>Decrypts a DPAPI-NG blob; the protection descriptor is read from the blob itself.</summary>
    /// <param name="phDescriptor">Optional out descriptor handle (pass 0).</param>
    /// <param name="dwFlags">Flags.</param>
    /// <param name="pbProtectedBlob">Blob.</param>
    /// <param name="cbProtectedBlob">Blob length.</param>
    /// <param name="pMemPara">Custom allocator (0 = LocalAlloc).</param>
    /// <param name="hWnd">Parent for UI (0).</param>
    /// <param name="ppbData">Receives the plaintext (free with <see cref="LocalFree"/>).</param>
    /// <param name="pcbData">Receives the plaintext length.</param>
    /// <returns>SECURITY_STATUS (0 = success).</returns>
    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptUnprotectSecret(nint phDescriptor, uint dwFlags, [In] byte[] pbProtectedBlob, uint cbProtectedBlob,
        nint pMemPara, nint hWnd, out nint ppbData, out uint pcbData);

    /// <summary>Encrypts data under a protection descriptor.</summary>
    /// <param name="hDescriptor">Descriptor from <see cref="NCryptCreateProtectionDescriptor"/>.</param>
    /// <param name="dwFlags">Flags.</param>
    /// <param name="pbData">Plaintext.</param>
    /// <param name="cbData">Plaintext length.</param>
    /// <param name="pMemPara">Custom allocator (0 = LocalAlloc).</param>
    /// <param name="hWnd">Parent for UI (0).</param>
    /// <param name="ppbProtectedBlob">Receives the blob (free with <see cref="LocalFree"/>).</param>
    /// <param name="pcbProtectedBlob">Receives the blob length.</param>
    /// <returns>SECURITY_STATUS (0 = success).</returns>
    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptProtectSecret(nint hDescriptor, uint dwFlags, [In] byte[] pbData, uint cbData,
        nint pMemPara, nint hWnd, out nint ppbProtectedBlob, out uint pcbProtectedBlob);

    /// <summary>Creates a protection descriptor from a rule string such as <c>LOCAL=user</c>.</summary>
    /// <param name="pwszDescriptorString">Descriptor rule.</param>
    /// <param name="dwFlags">Flags.</param>
    /// <param name="phDescriptor">Receives the handle (close with <see cref="NCryptCloseProtectionDescriptor"/>).</param>
    /// <returns>SECURITY_STATUS (0 = success).</returns>
    [LibraryImport("ncrypt.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int NCryptCreateProtectionDescriptor(string pwszDescriptorString, uint dwFlags, out nint phDescriptor);

    /// <summary>Closes a protection descriptor.</summary>
    /// <param name="hDescriptor">Descriptor.</param>
    /// <returns>SECURITY_STATUS (0 = success).</returns>
    [LibraryImport("ncrypt.dll")]
    internal static partial int NCryptCloseProtectionDescriptor(nint hDescriptor);

    // ───── voidtools Everything IPC (window messages) and Authenticode checks ─────

    /// <summary><c>WM_COPYDATA</c>: carries a block of bytes to another process's window (Everything's queries and replies).</summary>
    internal const uint WM_COPYDATA = 0x004A;

    /// <summary><c>MSGFLT_ALLOW</c>: lets a lower-integrity process send the message to the window.</summary>
    internal const uint MSGFLT_ALLOW = 1;

    /// <summary><c>COPYDATASTRUCT</c>: the <c>lParam</c> of <see cref="WM_COPYDATA"/>; the system copies <c>lpData</c> into the receiver during the call.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct COPYDATASTRUCT
    {
        /// <summary>Application-defined value (Everything: the command or the reply id).</summary>
        public nuint dwData;

        /// <summary>Byte count of <see cref="lpData"/>.</summary>
        public uint cbData;

        /// <summary>The bytes; valid only during the call on the receiving side.</summary>
        public nint lpData;
    }

    /// <summary>Finds a top-level window by class (message-only windows are never found).</summary>
    /// <param name="lpClassName">Window class name.</param>
    /// <param name="lpWindowName">Window title, or <see langword="null"/> for any.</param>
    /// <returns>The window, or 0.</returns>
    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindow(string lpClassName, string? lpWindowName);

    /// <summary>
    /// Sends a message with a timeout and a pointer-sized <c>lParam</c>. With <see cref="SMTO_ABORTIFHUNG"/> a hung
    /// receiver fails at once instead of blocking; without <c>SMTO_BLOCK</c> the calling thread keeps handling
    /// messages sent to it while it waits.
    /// </summary>
    /// <param name="hWnd">Target window.</param>
    /// <param name="msg">Message.</param>
    /// <param name="wParam">Parameter.</param>
    /// <param name="lParam">Parameter (e.g. a pinned <see cref="COPYDATASTRUCT"/>).</param>
    /// <param name="flags"><c>SMTO_*</c>.</param>
    /// <param name="timeout">Timeout in ms.</param>
    /// <param name="result">Message result.</param>
    /// <returns>Non-zero on success; 0 on timeout, a hung target or failure.</returns>
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    internal static partial nint SendMessageTimeout(nint hWnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    /// <summary>Changes which messages a window accepts across integrity levels (UIPI).</summary>
    /// <param name="hwnd">The window.</param>
    /// <param name="message">The message.</param>
    /// <param name="action"><see cref="MSGFLT_ALLOW"/>.</param>
    /// <param name="pChangeFilterStruct">Optional extended result (0).</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint pChangeFilterStruct);

    /// <summary>
    /// Lets another process bring its window to the front. Only the process that may set the foreground itself
    /// (the one the user is working in) can grant it, so it is called right before asking that process to show a window.
    /// </summary>
    /// <param name="dwProcessId">The process allowed to take the foreground.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint dwProcessId);

    /// <summary><c>WINTRUST_ACTION_GENERIC_VERIFY_V2</c>: Authenticode policy (signature intact, chain to a trusted root).</summary>
    internal static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary><c>WTD_UI_NONE</c>: never show UI.</summary>
    internal const uint WTD_UI_NONE = 2;

    /// <summary><c>WTD_REVOKE_NONE</c>: no revocation checking (no network call that could stall or fail offline).</summary>
    internal const uint WTD_REVOKE_NONE = 0;

    /// <summary><c>WTD_CHOICE_FILE</c>: the subject is a file.</summary>
    internal const uint WTD_CHOICE_FILE = 1;

    /// <summary><c>WTD_STATEACTION_IGNORE</c>: verify and free the state in one call.</summary>
    internal const uint WTD_STATEACTION_IGNORE = 0;

    /// <summary><c>WTD_CACHE_ONLY_URL_RETRIEVAL</c>: build the chain from local caches only (never fetch over the network).</summary>
    internal const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;

    /// <summary><c>WINTRUST_FILE_INFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WINTRUST_FILE_INFO
    {
        /// <summary>Size of this structure.</summary>
        public uint cbStruct;

        /// <summary>Pointer to the NUL-terminated UTF-16 path.</summary>
        public nint pcwszFilePath;

        /// <summary>Optional open file handle (0).</summary>
        public nint hFile;

        /// <summary>Optional subject type GUID pointer (0 = detect).</summary>
        public nint pgKnownSubject;
    }

    /// <summary><c>WINTRUST_DATA</c> (with the Windows 8 <c>pSignatureSettings</c> member).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WINTRUST_DATA
    {
        /// <summary>Size of this structure.</summary>
        public uint cbStruct;

        /// <summary>Unused (0).</summary>
        public nint pPolicyCallbackData;

        /// <summary>Unused (0).</summary>
        public nint pSIPClientData;

        /// <summary><see cref="WTD_UI_NONE"/>.</summary>
        public uint dwUIChoice;

        /// <summary><see cref="WTD_REVOKE_NONE"/>.</summary>
        public uint fdwRevocationChecks;

        /// <summary><see cref="WTD_CHOICE_FILE"/>.</summary>
        public uint dwUnionChoice;

        /// <summary>Pointer to a <see cref="WINTRUST_FILE_INFO"/>.</summary>
        public nint pFile;

        /// <summary><see cref="WTD_STATEACTION_IGNORE"/>.</summary>
        public uint dwStateAction;

        /// <summary>State handle (unused with <see cref="WTD_STATEACTION_IGNORE"/>).</summary>
        public nint hWVTStateData;

        /// <summary>Unused (0).</summary>
        public nint pwszURLReference;

        /// <summary><c>WTD_*</c> provider flags.</summary>
        public uint dwProvFlags;

        /// <summary>UI context (0 = execute).</summary>
        public uint dwUIContext;

        /// <summary>Optional signature settings (0).</summary>
        public nint pSignatureSettings;
    }

    /// <summary>Verifies a file's Authenticode signature (no UI).</summary>
    /// <param name="hwnd">0 (no UI parent; <c>INVALID_HANDLE_VALUE</c> would also mean "no UI").</param>
    /// <param name="pgActionID">The policy, <see cref="WINTRUST_ACTION_GENERIC_VERIFY_V2"/>.</param>
    /// <param name="pWVTData">What to verify.</param>
    /// <returns>0 when the signature is valid and trusted; an HRESULT-style error otherwise.</returns>
    [LibraryImport("wintrust.dll")]
    internal static partial int WinVerifyTrust(nint hwnd, in Guid pgActionID, ref WINTRUST_DATA pWVTData);

    // ───── Console command history (the Cmd tab) and process snapshots ─────

    /// <summary>
    /// Attaches the calling process to another process's console. Only ever called by the short-lived helper
    /// (<c>--read-console-history</c>): a process still attached when that console closes is terminated with it.
    /// </summary>
    /// <param name="dwProcessId">A process using the console.</param>
    /// <returns><see langword="true"/> on success (fails when already attached to a console, or the process has none).</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AttachConsole(uint dwProcessId);

    /// <summary>Detaches the calling process from its console.</summary>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FreeConsole();

    /// <summary>
    /// Adds or removes a console control handler; with a 0 handler and <paramref name="add"/> set, the process ignores
    /// Ctrl+C (never Ctrl+Break or a closing console, which end it regardless).
    /// </summary>
    /// <param name="handler">A <c>HandlerRoutine</c>, or 0.</param>
    /// <param name="add">Add (<see langword="true"/>) or remove.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetConsoleCtrlHandler(nint handler, [MarshalAs(UnmanagedType.Bool)] bool add);

    /// <summary>
    /// Size of the attached console's command history for one program (what <c>doskey /history</c> reads), in bytes.
    /// </summary>
    /// <param name="exeName">The program's exe name, e.g. <c>cmd.exe</c> (pinned, NUL-terminated).</param>
    /// <returns>The size in bytes; 0 when there is none.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "GetConsoleCommandHistoryLengthW", SetLastError = true)]
    internal static unsafe partial uint GetConsoleCommandHistoryLength(char* exeName);

    /// <summary>
    /// Copies the attached console's command history for one program: UTF-16 commands, each NUL-terminated, oldest
    /// first.
    /// </summary>
    /// <param name="commands">Output buffer (pinned).</param>
    /// <param name="commandBufferLength">Its size in bytes.</param>
    /// <param name="exeName">The program's exe name (pinned, NUL-terminated).</param>
    /// <returns>Bytes copied; 0 on failure.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "GetConsoleCommandHistoryW", SetLastError = true)]
    internal static unsafe partial uint GetConsoleCommandHistory(byte* commands, uint commandBufferLength, char* exeName);

    /// <summary><c>TH32CS_SNAPPROCESS</c>: include every process in the snapshot.</summary>
    internal const uint TH32CS_SNAPPROCESS = 0x00000002;

    /// <summary>Returned by <see cref="CreateToolhelp32Snapshot"/> on failure.</summary>
    internal static readonly nint INVALID_HANDLE_VALUE = -1;

    /// <summary>Takes a snapshot of the running processes (ids, parents, image names).</summary>
    /// <param name="dwFlags"><see cref="TH32CS_SNAPPROCESS"/>.</param>
    /// <param name="th32ProcessID">0.</param>
    /// <returns>The snapshot (close with <see cref="CloseHandle"/>), or <see cref="INVALID_HANDLE_VALUE"/>.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    /// <summary>One process of a toolhelp snapshot.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct PROCESSENTRY32W
    {
        /// <summary>Size of this struct; set before the first call.</summary>
        public uint dwSize;

        /// <summary>Unused (0).</summary>
        public uint cntUsage;

        /// <summary>The process id.</summary>
        public uint th32ProcessID;

        /// <summary>Unused.</summary>
        public nint th32DefaultHeapID;

        /// <summary>Unused.</summary>
        public uint th32ModuleID;

        /// <summary>Thread count.</summary>
        public uint cntThreads;

        /// <summary>The id of the process that created it (it may have exited, and its id may be reused).</summary>
        public uint th32ParentProcessID;

        /// <summary>Base priority.</summary>
        public int pcPriClassBase;

        /// <summary>Unused.</summary>
        public uint dwFlags;

        /// <summary>The image name (no folder), NUL-terminated.</summary>
        public fixed char szExeFile[260];
    }

    /// <summary>First process of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot.</param>
    /// <param name="lppe">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32First(nint hSnapshot, ref PROCESSENTRY32W lppe);

    /// <summary>Next process of a snapshot.</summary>
    /// <param name="hSnapshot">The snapshot.</param>
    /// <param name="lppe">Entry with <c>dwSize</c> set.</param>
    /// <returns><see langword="true"/> when an entry was returned; <see langword="false"/> at the end.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Process32Next(nint hSnapshot, ref PROCESSENTRY32W lppe);

    /// <summary>The Remote Desktop session a process runs in.</summary>
    /// <param name="dwProcessId">The process id.</param>
    /// <param name="pSessionId">The session id.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    /// <summary>
    /// What <see cref="GetFileInformationByHandle"/> returns: attributes, times, size, link count, and the file's identity on
    /// its volume (serial number + index). The prompt archive uses the identity to tell an appended file from one replaced
    /// under the same name; the times are FILETIME halves (low, high).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BY_HANDLE_FILE_INFORMATION
    {
        /// <summary>File attributes.</summary>
        public uint dwFileAttributes;

        /// <summary>Creation time, low half.</summary>
        public uint ftCreationTimeLow;

        /// <summary>Creation time, high half.</summary>
        public uint ftCreationTimeHigh;

        /// <summary>Last access time, low half.</summary>
        public uint ftLastAccessTimeLow;

        /// <summary>Last access time, high half.</summary>
        public uint ftLastAccessTimeHigh;

        /// <summary>Last write time, low half.</summary>
        public uint ftLastWriteTimeLow;

        /// <summary>Last write time, high half.</summary>
        public uint ftLastWriteTimeHigh;

        /// <summary>Serial number of the volume holding the file.</summary>
        public uint dwVolumeSerialNumber;

        /// <summary>File size, high half.</summary>
        public uint nFileSizeHigh;

        /// <summary>File size, low half.</summary>
        public uint nFileSizeLow;

        /// <summary>Hard links to the file.</summary>
        public uint nNumberOfLinks;

        /// <summary>File index (identity on the volume), high half. Stable across renames and moves within the volume on NTFS.</summary>
        public uint nFileIndexHigh;

        /// <summary>File index, low half.</summary>
        public uint nFileIndexLow;
    }

    /// <summary>
    /// Reads a file's information from an open handle — current even while another process keeps the file open for
    /// appending, unlike the folder's copy of its size and times (which NTFS updates only when a handle closes or another
    /// one opens: measured, CLAUDE.md §2.21).
    /// </summary>
    /// <param name="hFile">The open file.</param>
    /// <param name="lpFileInformation">The information.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle hFile, out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    /// <summary>
    /// <c>THREAD_MODE_BACKGROUND_BEGIN</c>: the calling thread enters background processing mode — lower CPU, I/O and memory
    /// priority — so a long scan (the prompt archive's first import reads gigabytes) never competes with what the user is
    /// doing. Only valid for the current thread; ended by <see cref="THREAD_MODE_BACKGROUND_END"/>.
    /// </summary>
    internal const int THREAD_MODE_BACKGROUND_BEGIN = 0x00010000;

    /// <summary><c>THREAD_MODE_BACKGROUND_END</c>: the calling thread leaves background processing mode.</summary>
    internal const int THREAD_MODE_BACKGROUND_END = 0x00020000;

    /// <summary>The pseudo handle of the calling thread (never closed).</summary>
    /// <returns>The pseudo handle.</returns>
    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentThread();

    /// <summary>Sets a thread's priority, or (for the calling thread) enters or leaves background processing mode.</summary>
    /// <param name="hThread">The thread (<see cref="GetCurrentThread"/> for the background modes).</param>
    /// <param name="nPriority">A priority or <see cref="THREAD_MODE_BACKGROUND_BEGIN"/> / <see cref="THREAD_MODE_BACKGROUND_END"/>.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetThreadPriority(nint hThread, int nPriority);
}
