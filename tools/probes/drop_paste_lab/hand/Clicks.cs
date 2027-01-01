// Where a click lands that a program makes while the user's hand moves the mouse (CLAUDE.md §2.95).
//
//   hand clicks [--count 200] [--every MS] [--say FILE]
//
// A window writes down where every press arrives. A second process moves the mouse meanwhile, by absolute places as a drawing tablet, a virtual machine or
// Remote Desktop does, or by steps as a mouse does, and a mouse hook that asks what lies under each click stands in between, as BetterClipboard's does. Four ways:
//
//   three   one SendInput with a move, a press and a release: nothing is said to come between them
//   two     the place is part of the press and of the release
//   clip    the pointer is held on the one pixel (ClipCursor) while the three are sent
//   still   the same as "three" with nobody moving the mouse: the control
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DropHand;

/// <summary>Counts how many clicks of each way land on the pixel they were meant for.</summary>
internal static class Clicks
{
    /// <summary>Marks the clicks under test.</summary>
    private static readonly IntPtr Mark = new(0x00BC95);

    /// <summary>What arrived at the window since the last click was sent.</summary>
    private static readonly List<(int X, int Y)> Arrived = new();

    /// <summary>Runs every way against both kinds of mouse.</summary>
    /// <param name="options">The command line.</param>
    public static void Run(Options options)
    {
        string file = options.Get("--say", @"C:\lab\clicks.txt");
        int count = int.Parse(options.Get("--count", "200"), CultureInfo.InvariantCulture);
        string every = options.Get("--every", "3");
        Win.MinimizeAll();
        using var shown = new ManualResetEventSlim();
        Window? form = null;
        var windows = new Thread(() =>
        {
            form = new Window();
            form.Shown += (_, _) => shown.Set();
            Application.Run(form);
        }) { IsBackground = true };
        windows.SetApartmentState(ApartmentState.STA);
        windows.Start();
        shown.Wait();
        Hook();
        Thread.Sleep(300);
        foreach (string hand in new[] { "absolute", "steps" })
        {
            foreach (string way in hand == "absolute" ? new[] { "still", "three", "two", "clip" } : new[] { "three", "two", "clip" })
            {
                using var mover = way == "still" ? null : Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule!.FileName, $"move {hand} {every}") { UseShellExecute = false });
                Thread.Sleep(250);
                int hit = 0, none = 0, farthest = 0;
                var took = Stopwatch.StartNew();
                var random = new Random(95);
                for (int number = 0; number < count; number++)
                {
                    var to = (X: 760 + random.Next(400), Y: 160 + random.Next(300));
                    lock (Arrived)
                    {
                        Arrived.Clear();
                    }

                    Click(way, to);
                    SpinWait.SpinUntil(() => { lock (Arrived) { return Arrived.Count > 0; } }, 250);
                    lock (Arrived)
                    {
                        if (Arrived.Count == 0)
                        {
                            none++;
                        }
                        else if (Arrived[0] == to)
                        {
                            hit++;
                        }
                        else
                        {
                            farthest = Math.Max(farthest, Math.Max(Math.Abs(Arrived[0].X - to.X), Math.Abs(Arrived[0].Y - to.Y)));
                        }
                    }
                }

                if (mover is { HasExited: false })
                {
                    mover.Kill();
                }

                File.AppendAllText(file, $"hand {hand,-8} | way {(way == "still" ? "three" : way),-5} | {(way == "still" ? "nobody moves" : "moving"),-12} | on the pixel {hit}/{count}, elsewhere {count - hit - none} (up to {farthest} px), none {none} | {took.ElapsedMilliseconds / (double)count:0.0} ms each{Environment.NewLine}");
            }
        }

        File.AppendAllText(file, "# done" + Environment.NewLine);
        Environment.Exit(0);
    }

    /// <summary>The second process: moves the mouse until it is ended.</summary>
    /// <param name="hand">"absolute" or "steps".</param>
    /// <param name="every">Milliseconds between two moves.</param>
    public static void Move(string hand, int every)
    {
        timeBeginPeriod(1);
        var clock = Stopwatch.StartNew();
        for (int step = 0; clock.ElapsedMilliseconds < 60_000; step++)
        {
            // Around the window's middle, so that a press that goes astray is seen there.
            if (hand == "absolute")
            {
                Send(Event(0xC001, 960 + (int)(150 * Math.Cos(step / 9.0)), 310 + (int)(120 * Math.Sin(step / 9.0)), IntPtr.Zero));
            }
            else
            {
                int way = step / 20 % 2 == 0 ? 5 : -5;
                Send(new INPUT { Kind = 0, X = way, Y = way / 2, Flags = 1 });
            }

            Thread.Sleep(every);
        }
    }

    /// <summary>Makes one click.</summary>
    /// <param name="way">How.</param>
    /// <param name="to">Where.</param>
    private static void Click(string way, (int X, int Y) to)
    {
        if (way == "two")
        {
            Send(Event(0xC003, to.X, to.Y, Mark), Event(0xC005, to.X, to.Y, Mark));
            return;
        }

        if (way == "clip")
        {
            var pixel = new RECT { Left = to.X, Top = to.Y, Right = to.X + 1, Bottom = to.Y + 1 };
            ClipCursor(ref pixel);
        }

        Send(Event(0xC001, to.X, to.Y, Mark), Event(2, 0, 0, Mark), Event(4, 0, 0, Mark));
        if (way == "clip")
        {
            ClipCursor(IntPtr.Zero);
        }
    }

    /// <summary>One event of the mouse.</summary>
    /// <param name="flags">What it does.</param>
    /// <param name="x">Where to, in pixels.</param>
    /// <param name="y">Where to, in pixels.</param>
    /// <param name="mark">Marks it.</param>
    /// <returns>The event.</returns>
    private static INPUT Event(uint flags, int x, int y, IntPtr mark)
    {
        int width = Win.GetSystemMetrics(78), height = Win.GetSystemMetrics(79);
        bool places = (flags & 0x8000) != 0;
        return new INPUT { Kind = 0, X = places ? (int)((((long)x * 65536) + width - 1) / width) : 0, Y = places ? (int)((((long)y * 65536) + height - 1) / height) : 0, Flags = flags, Extra = mark };
    }

    /// <summary>Sends events in one call.</summary>
    /// <param name="events">They.</param>
    private static void Send(params INPUT[] events) => SendInput((uint)events.Length, events, Marshal.SizeOf<INPUT>());

    /// <summary>A mouse hook on a thread of its own that asks what lies under every press, as the panel's does.</summary>
    private static void Hook()
    {
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            procedure = (code, message, data) =>
            {
                if (code >= 0 && (int)message is 0x201 or 0x204)
                {
                    Win.WindowFromPoint(Marshal.PtrToStructure<Win.POINT>(data));
                }

                return CallNextHookEx(IntPtr.Zero, code, message, data);
            };
            SetWindowsHookEx(14, procedure, GetModuleHandle(null), 0);
            ready.Set();
            Application.Run();
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        thread.Start();
        ready.Wait();
    }

    /// <summary>The hook's procedure; kept, for Windows holds only its address.</summary>
    private static HookProc? procedure;

    /// <summary>The window: writes down where each marked press arrives.</summary>
    private sealed class Window : Form
    {
        /// <summary>Makes it.</summary>
        public Window()
        {
            Text = "BC-TEST clicks";
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(700, 60, 520, 460);
            TopMost = true;
        }

        /// <inheritdoc/>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x201 && GetMessageExtraInfo() == Mark)
            {
                var at = PointToScreen(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                lock (Arrived)
                {
                    Arrived.Add((at.X, at.Y));
                }
            }

            base.WndProc(ref m);
        }
    }

    /// <summary>A hook's procedure.</summary>
    /// <param name="code">Whether to look.</param>
    /// <param name="message">What happened.</param>
    /// <param name="data">Where.</param>
    /// <returns>The next one's answer.</returns>
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    /// <summary>A rectangle.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        /// <summary>Its edges.</summary>
        public int Left, Top, Right, Bottom;
    }

    /// <summary><c>INPUT</c> with a <c>MOUSEINPUT</c>, as a 64-bit process has it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        /// <summary>0 for the mouse.</summary>
        public long Kind;

        /// <summary>Where to, or how far.</summary>
        public int X, Y;

        /// <summary>The wheel.</summary>
        public uint Data;

        /// <summary>What it does.</summary>
        public uint Flags;

        /// <summary>When; 0 for now.</summary>
        public uint Time;

        /// <summary>The mark.</summary>
        public IntPtr Extra;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] events, int size);
    [DllImport("user32.dll")] private static extern bool ClipCursor(ref RECT area);
    [DllImport("user32.dll")] private static extern bool ClipCursor(IntPtr none);
    [DllImport("user32.dll")] private static extern IntPtr GetMessageExtraInfo();
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int kind, HookProc procedure, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
}
