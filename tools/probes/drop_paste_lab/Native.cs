// What the drop-paste lab asks Windows for. Plain declarations: the lab reads nothing of a failure but that it failed.
global using static DropPasteLab.Native;
using System.Runtime.InteropServices;

namespace DropPasteLab;

/// <summary>Windows' functions, structures and constants the lab uses, named as in Windows' own headers.</summary>
internal static class Native
{
    /// <summary>Which of a window's numbers: its style bits, or the extended ones.</summary>
    internal const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    /// <summary>Which window above another: the next one, or the top-level one.</summary>
    internal const uint GA_PARENT = 1, GA_ROOT = 2;
    /// <summary>Style bits, plain and extended.</summary>
    internal const nint WS_CHILD = 0x40000000, WS_EX_ACCEPTFILES = 0x10, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000,
        WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 8;
    /// <summary>A window without a frame; how much of it shows is one number; the composer's switch that keeps it off the screen.</summary>
    internal const uint WS_POPUP = 0x80000000, LWA_ALPHA = 2, DWMWA_CLOAK = 13;
    /// <summary>What <see cref="SetWindowPos"/> leaves alone, and that it shows the window.</summary>
    internal const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    /// <summary>In front of every window that is not always on top.</summary>
    internal const nint HWND_TOPMOST = -1;
    /// <summary>The left mouse button.</summary>
    internal const int VK_LBUTTON = 1;
    /// <summary>The keys of a paste.</summary>
    internal const ushort VK_CONTROL = 0x11, VK_V = 0x56;

    /// <summary>A point in pixels.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { public int X, Y; }

    /// <summary>A rectangle in pixels.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>The pointer's shape.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CURSORINFO { public int cbSize, flags; public nint hCursor; public POINT at; }

    /// <summary>A mouse event.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }

    /// <summary>A key event.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

    /// <summary>One injected event.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public MOUSEINPUT mouse;
        [FieldOffset(8)] public KEYBDINPUT key;
    }

    /// <summary>A window class.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WNDCLASSEX
    {
        /// <summary>The size of this structure, and the class's own style bits.</summary>
        public uint cbSize, style;

        /// <summary>The window procedure's address.</summary>
        public nint lpfnWndProc;

        /// <summary>Extra bytes, unused.</summary>
        public int cbClsExtra, cbWndExtra;

        /// <summary>The module, and handles that stay 0 but for the name.</summary>
        public nint hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    /// <summary>COM's description of a format.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FORMATETC { public ushort cfFormat; public nint ptd; public uint dwAspect; public int lindex; public uint tymed; }

    /// <summary>COM's piece of data.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct STGMEDIUM { public uint tymed; public nint handle, pUnkForRelease; }

    /// <summary>A window procedure.</summary>
    internal delegate nint WindowProcedure(nint window, uint message, nint wide, nint small);

    /// <summary>What <see cref="EnumWindows"/> calls.</summary>
    internal delegate bool WindowVisitor(nint window, nint state);

    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] internal static extern nint LoadCursor(nint module, nint name);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(POINT point);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint window, out RECT area);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint window, ref POINT point);
    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)] internal static extern nint GetProp(nint window, string name);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint window, [Out] char[] name, int length);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowVisitor visitor, nint state);
    [DllImport("user32.dll")] internal static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] internal static extern uint SendInput(uint count, INPUT[] events, int size);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] internal static extern nint DefWindowProc(nint window, uint message, nint wide, nint small);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW")] internal static extern ushort RegisterClassEx(ref WNDCLASSEX description);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW")] internal static extern nint CreateWindowEx(nint style, nint name, nint title, uint kind, int x, int y, int width, int height, nint parent, nint menu, nint module, nint state);
    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode)] internal static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] internal static extern nint GetModuleHandle(nint name);
    [DllImport("kernel32.dll")] internal static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] internal static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] internal static extern bool GlobalUnlock(nint memory);
    [DllImport("ole32.dll")] internal static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] internal static extern int RegisterDragDrop(nint window, nint target);
    [DllImport("user32.dll")] internal static extern bool ScreenToClient(nint window, ref POINT point);
    [DllImport("user32.dll")] internal static extern nint ChildWindowFromPointEx(nint window, POINT point, uint skip);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);
}
