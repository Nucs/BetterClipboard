// The mouse, the keys, windows and pictures of the drop-paste lab's hand.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DropHand;

/// <summary>The mouse and the keyboard, through SendInput: what a target sees is what a person's hand makes.</summary>
internal static class Hand
{
    /// <summary>Whether the left button is down by this hand.</summary>
    private static bool down;

    /// <summary>Takes something from one place to another in small steps, rests there, and lets go.</summary>
    /// <param name="from">Where the button goes down.</param>
    /// <param name="to">Where it comes up.</param>
    /// <param name="resting">Runs while the hand rests over the target with the button down.</param>
    /// <param name="via">A place on the way: out of the window first, then back over it to what lies behind.</param>
    /// <param name="rest">How long it rests, in milliseconds; also at the place on the way.</param>
    /// <param name="stay">How long it rests over the target, when that is another time.</param>
    /// <param name="onTheWay">Runs at the place on the way instead of the rest there.</param>
    /// <param name="steps">In how many steps of nine milliseconds each way is gone: 14 is a calm hand, 3 a throw.</param>
    public static void Drag((int X, int Y) from, (int X, int Y) to, Action resting, (int X, int Y)? via = null, int rest = 170, int? stay = null, Action? onTheWay = null, int steps = 14)
    {
        Move(from.X, from.Y);
        Thread.Sleep(40);
        Button(from.X, from.Y, true);
        Thread.Sleep(40);
        if (via is { } corner)
        {
            Glide(from, corner, steps, 9);
            if (onTheWay is null)
            {
                Thread.Sleep(rest);
            }
            else
            {
                onTheWay();
            }

            from = corner;
        }

        Glide(from, to, steps, 9);
        Thread.Sleep(stay ?? rest);
        resting();
        Button(to.X, to.Y, false);
    }

    /// <summary>Moves in small steps, as a hand does.</summary>
    /// <param name="from">The start.</param>
    /// <param name="to">The end.</param>
    /// <param name="steps">How many steps.</param>
    /// <param name="pause">Between two, in milliseconds.</param>
    public static void Glide((int X, int Y) from, (int X, int Y) to, int steps, int pause)
    {
        for (int step = 1; step <= steps; step++)
        {
            Move(from.X + ((to.X - from.X) * step / steps), from.Y + ((to.Y - from.Y) * step / steps));
            Thread.Sleep(pause);
        }
    }

    /// <summary>Puts the pointer somewhere.</summary>
    /// <param name="x">Pixels from the left.</param>
    /// <param name="y">Pixels from the top.</param>
    public static void Move(int x, int y) => Mouse(x, y, 1);

    /// <summary>Clicks once.</summary>
    /// <param name="x">Pixels from the left.</param>
    /// <param name="y">Pixels from the top.</param>
    public static void Click(int x, int y)
    {
        Move(x, y);
        Thread.Sleep(50);
        Button(x, y, true);
        Thread.Sleep(30);
        Button(x, y, false);
        Thread.Sleep(80);
    }

    /// <summary>Presses or lets go of the left button.</summary>
    /// <param name="x">Pixels from the left.</param>
    /// <param name="y">Pixels from the top.</param>
    /// <param name="press">Which of the two.</param>
    public static void Button(int x, int y, bool press)
    {
        Mouse(x, y, 1u | (press ? 2u : 4u));
        down = press;
    }

    /// <summary>Lets go of a button a failed case left down.</summary>
    public static void Release()
    {
        if (down)
        {
            Win.GetCursorPos(out var at);
            Tap(0x1B);
            Button(at.X, at.Y, false);
        }
    }

    /// <summary>Taps a key, with others held.</summary>
    /// <param name="key">The virtual key.</param>
    /// <param name="held">The keys held meanwhile.</param>
    public static void Tap(byte key, params byte[] held)
    {
        foreach (byte other in held)
        {
            Win.keybd_event(other, 0, 0, IntPtr.Zero);
        }

        Win.keybd_event(key, 0, 0, IntPtr.Zero);
        Thread.Sleep(20);
        Win.keybd_event(key, 0, 2, IntPtr.Zero);
        for (int i = held.Length - 1; i >= 0; i--)
        {
            Win.keybd_event(held[i], 0, 2, IntPtr.Zero);
        }
    }

    /// <summary>One mouse event at a place.</summary>
    /// <param name="x">Pixels from the left.</param>
    /// <param name="y">Pixels from the top.</param>
    /// <param name="flags">What happens there.</param>
    private static void Mouse(int x, int y, uint flags)
    {
        int width = Win.GetSystemMetrics(0), height = Win.GetSystemMetrics(1);
        var input = new Win.INPUT { type = 0 };
        input.mi.dx = (int)Math.Ceiling(x * 65536.0 / width);
        input.mi.dy = (int)Math.Ceiling(y * 65536.0 / height);
        input.mi.dwFlags = flags | 0x8000;
        Win.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Win.INPUT)));
    }
}

/// <summary>Pictures of the screen, the pointer included.</summary>
internal static class Picture
{
    /// <summary>The pointer's shape now.</summary>
    /// <returns>Windows' name for it, or its handle.</returns>
    public static string Pointer()
    {
        var info = new Win.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Win.CURSORINFO)) };
        Win.GetCursorInfo(ref info);
        return info.hCursor == Win.LoadCursor(IntPtr.Zero, new IntPtr(32513)) ? "ibeam" : info.hCursor == Win.LoadCursor(IntPtr.Zero, new IntPtr(32512)) ? "arrow"
            : info.hCursor == Win.LoadCursor(IntPtr.Zero, new IntPtr(32649)) ? "hand" : info.hCursor.ToInt64().ToString("X");
    }

    /// <summary>Saves the whole screen.</summary>
    /// <param name="path">The PNG file.</param>
    public static void Save(string path)
    {
        using var bitmap = new Bitmap(Win.GetSystemMetrics(0), Win.GetSystemMetrics(1));
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
            IntPtr dc = graphics.GetHdc();
            var info = new Win.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Win.CURSORINFO)) };
            if (Win.GetCursorInfo(ref info) && info.hCursor != IntPtr.Zero && Win.GetIconInfo(info.hCursor, out var icon))
            {
                Win.DrawIconEx(dc, info.at.X - icon.xHotspot, info.at.Y - icon.yHotspot, info.hCursor, 0, 0, 0, IntPtr.Zero, 3);
                Win.DeleteObject(icon.hbmMask);
                Win.DeleteObject(icon.hbmColor);
            }

            graphics.ReleaseHdc(dc);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}

/// <summary>Windows' functions the hand uses, named as in Windows' own headers.</summary>
internal static class Win
{
    [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] internal struct INPUT { public uint type; public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)] internal struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT at; }
    [StructLayout(LayoutKind.Sequential)] internal struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    /// <summary>What the walks through windows call for each of them.</summary>
    /// <param name="window">The window.</param>
    /// <param name="state">Handed on from the walk's start.</param>
    /// <returns>False to end the walk.</returns>
    internal delegate bool Visit(IntPtr window, IntPtr state);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] internal static extern bool SystemParametersInfo(uint action, uint number, IntPtr value, uint how);
    [DllImport("user32.dll")] internal static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] internal static extern IntPtr LoadCursor(IntPtr module, IntPtr name);
    [DllImport("user32.dll")] internal static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] internal static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(Visit visit, IntPtr state);
    [DllImport("user32.dll")] internal static extern bool EnumChildWindows(IntPtr window, Visit visit, IntPtr state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out RECT area);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr window, out RECT area);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref POINT point);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr window, string name);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] internal static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wide, string small);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] internal static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wide, StringBuilder small);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] internal static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wide, IntPtr small);
    [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr small);

    /// <summary>Opens a thread.</summary>
    [DllImport("kernel32.dll")] private static extern IntPtr OpenThread(uint access, bool inherit, uint thread);

    /// <summary>Cycles of the processor a thread has used.</summary>
    [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

    /// <summary>Lets go of a handle.</summary>
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Opens a process.</summary>
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int process);

    /// <summary>Takes a process's memory out of use; it comes back page by page as the process touches it.</summary>
    [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet")] private static extern bool EmptyWorkingSet(IntPtr process);

    /// <summary>Makes a program slow at whatever it does next, as a long rest does.</summary>
    /// <param name="process">Its process.</param>
    /// <exception cref="InvalidOperationException">Windows did not let it happen, and the case would test nothing.</exception>
    public static void Trim(int process)
    {
        // PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION.
        var handle = OpenProcess(0x1100, false, process);
        bool done = EmptyWorkingSet(handle);
        CloseHandle(handle);
        if (!done)
        {
            throw new InvalidOperationException($"no memory was taken from process {process}");
        }
    }

    /// <summary>How much the thread of a window has worked: finer than its time, which Windows counts in steps of a sixtieth of a second.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Cycles of the processor since it began.</returns>
    public static ulong CyclesOf(IntPtr window)
    {
        var thread = OpenThread(0x0800, false, GetWindowThreadProcessId(window, out _));
        QueryThreadCycleTime(thread, out ulong cycles);
        CloseHandle(thread);
        return cycles;
    }

    /// <summary>The window that has the clipboard open.</summary>
    [DllImport("user32.dll")] private static extern IntPtr GetOpenClipboardWindow();

    /// <summary>Which window of a thread has the keyboard, and more.</summary>
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

    /// <summary>A thread's windows, as Windows tells of them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        /// <summary>Size, state, and the windows with their parts.</summary>
        public int Size, Flags;

        /// <summary>The windows.</summary>
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;

        /// <summary>The caret's rectangle.</summary>
        public RECT Place;
    }

    /// <summary>The class of the window that has the keyboard, in the window in front.</summary>
    /// <returns>The class.</returns>
    public static string KeyboardClass()
    {
        var info = new GUITHREADINFO { Size = Marshal.SizeOf(typeof(GUITHREADINFO)) };
        GetGUIThreadInfo(0, ref info);
        return Class(info.Focus);
    }

    /// <summary>The names of the programs met so far: asked for once each, for the clipboard is held for a millisecond or two.</summary>
    private static readonly Dictionary<uint, string> programs = new();

    /// <summary>Who has the clipboard open.</summary>
    /// <returns>The class of its window and its program; "free" for nobody.</returns>
    public static string ClipboardHolder()
    {
        var window = GetOpenClipboardWindow();
        if (window == IntPtr.Zero)
        {
            return "free";
        }

        GetWindowThreadProcessId(window, out uint process);
        if (!programs.TryGetValue(process, out string? name))
        {
            using var found = Process.GetProcessById((int)process);
            programs[process] = name = found.ProcessName;
        }

        return $"{Class(window)} of {name}";
    }

    /// <summary>A window's title.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Its text.</returns>
    public static string Title(IntPtr window)
    {
        var text = new StringBuilder(4000);
        GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>A window's class.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Its name.</returns>
    public static string Class(IntPtr window)
    {
        var text = new StringBuilder(256);
        GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>A control's text, however long.</summary>
    /// <param name="window">The control.</param>
    /// <returns>Its text.</returns>
    public static string TextOf(IntPtr window)
    {
        int length = SendMessage(window, 0x000E, IntPtr.Zero, IntPtr.Zero).ToInt32();
        var text = new StringBuilder(length + 2);
        SendMessage(window, 0x000D, new IntPtr(text.Capacity), text);
        return text.ToString();
    }

    /// <summary>Names a window: class, program, who above it takes drops.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The description.</returns>
    public static string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return "none";
        }

        GetWindowThreadProcessId(window, out uint id);
        string program;
        try
        {
            using var process = Process.GetProcessById((int)id);
            program = process.ProcessName;
        }
        catch (ArgumentException)
        {
            program = "?";
        }

        string drops = "nobody";
        for (var at = window; at != IntPtr.Zero; at = GetAncestor(at, 1))
        {
            if (GetProp(at, "OleDropTargetInterface") != IntPtr.Zero)
            {
                drops = $"ole {Class(at)}";
                break;
            }

            if (drops == "nobody" && (GetWindowLongPtr(at, -20).ToInt64() & 0x10) != 0)
            {
                drops = $"files {Class(at)}";
            }

            if ((GetWindowLongPtr(at, -16).ToInt64() & 0x40000000) == 0)
            {
                break;
            }
        }

        return $"{Class(window)} of {program}; drops: {drops}";
    }

    /// <summary>The first visible top-level window that fits.</summary>
    /// <param name="fits">By class and title.</param>
    /// <returns>The window, or zero.</returns>
    public static IntPtr Find(Func<string, string, bool> fits)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && fits(Class(window), Title(window)))
            {
                found = window;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>The first visible window below another that fits.</summary>
    /// <param name="parent">The one above.</param>
    /// <param name="fits">By handle.</param>
    /// <returns>The window, or zero.</returns>
    public static IntPtr FindBelow(IntPtr parent, Func<IntPtr, bool> fits)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (window, _) =>
        {
            if (IsWindowVisible(window) && fits(window))
            {
                found = window;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Waits for a top-level window.</summary>
    /// <param name="fits">By class and title.</param>
    /// <param name="milliseconds">The longest wait.</param>
    /// <returns>The window.</returns>
    /// <exception cref="TimeoutException">None came.</exception>
    public static IntPtr WaitFor(Func<string, string, bool> fits, int milliseconds = 12_000)
    {
        IntPtr found = IntPtr.Zero;
        return Program.Wait(() => (found = Find(fits)) != IntPtr.Zero, milliseconds) ? found : throw new TimeoutException("no such window");
    }

    /// <summary>Puts a window in its place, on top of all that are not always on top, and in front.</summary>
    /// <param name="window">The window.</param>
    /// <param name="x">Left.</param>
    /// <param name="y">Top.</param>
    /// <param name="width">Width; 0 leaves the size.</param>
    /// <param name="height">Height.</param>
    public static void Place(IntPtr window, int x, int y, int width, int height)
    {
        ShowWindow(window, 9);
        uint size = width == 0 ? 1u : 0u;
        SetWindowPos(window, new IntPtr(-1), x, y, width, height, 0x10 | size);
        SetWindowPos(window, new IntPtr(-2), x, y, width, height, 0x10 | size);
        Front(window);
    }

    /// <summary>Brings a window to the front.</summary>
    /// <param name="window">The window.</param>
    public static void Front(IntPtr window)
    {
        // A key nobody has: it makes this process the one that typed last, which may choose the window in front.
        keybd_event(0xE8, 0, 0, IntPtr.Zero);
        keybd_event(0xE8, 0, 2, IntPtr.Zero);
        SetForegroundWindow(window);
        Program.Wait(() => GetForegroundWindow() == window, 1_500);
    }

    /// <summary>Minimizes everything (Win+M would open the panel's shortcut's way).</summary>
    public static void MinimizeAll()
    {
        var shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application"));
        shell.GetType().InvokeMember("MinimizeAll", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
        Thread.Sleep(500);
    }
}
