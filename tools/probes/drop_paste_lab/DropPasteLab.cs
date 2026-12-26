// ─────────────────────────────────────────────────────────────────────────────────────────────────────
// Drop-paste lab: what a drag of BetterClipboard's meets where a program takes no drop, and what can be done about it
// (CLAUDE.md §2.95). The drag itself is the panel's (WinUI's StartDragAsync with BetterClipboard's own data object, chosen by
// drag_out_lab). Asked here:
//
//   DropPasteLab.exe --log FILE [--aside none|cloak|hide|away|layered] [--catch none|always|refused|words|wordscopy] [--after none|paste]
//
//   --aside   how the window gets out of the way once the pointer has left it with a row in hand, so that a drop reaches what
//             lies behind it: cloaked by DWM, hidden, moved off the screen, or faint and let through (layered, transparent).
//   --catch   a nearly invisible window under the pointer that takes the drop in place of what lies there, to put words of our
//             own where Windows draws its "no" sign. always: over every other program; refused: only where no window up to the
//             top-level one is registered for drops. words: like refused, but over the whole control and through Windows' newer
//             drop targets, whose caption is ours; it takes nothing (wordscopy: it does), so the window in front stays.
//   --after   what happens once the button came up over another program that took nothing: nothing, or a click there and Ctrl+V.
//
// The log has a line for everything that changes while a drag runs: the window under the pointer and whether it is registered
// for drops, the pointer's shape, the windows other programs bring up (Windows' own picture of the drag), and how it ended.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;

namespace DropPasteLab;

/// <summary>Entry point: WinUI's start-up with a custom Main, like BetterClipboard.App's Program.</summary>
public static class Program
{
    /// <summary>The folder that exists only inside claude-desktops Windows desktops.</summary>
    private const string GuardFolder = @"C:\ProgramData\claude-desktop";

    /// <summary>Starts the lab, or refuses outside a disposable desktop: it clicks and pastes into other programs.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>0, or 2 when refused.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (!Directory.Exists(GuardFolder))
        {
            Console.Error.WriteLine($"Refusing to run: {GuardFolder} is missing, so this is not a claude-desktops Windows desktop.");
            return 2;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new LabApp(args);
        });
        return 0;
    }
}

/// <summary>The lab application: one window of rows, each with another kind of content.</summary>
public sealed partial class LabApp : Application
{
    /// <summary>A valid picture of one pixel; the files a drag makes hold it.</summary>
    private static readonly byte[] OnePixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPj/HwADAgH/p7vVVAAAAABJRU5ErkJggg==");

    /// <summary>The rows: their name is what the log and the driver call them by.</summary>
    private static readonly string[] Kinds = ["text", "file", "files", "mixed", "picture", "rich"];

    /// <summary>How far the pointer goes beyond the window before it gets out of the way, in pixels.</summary>
    private const int LeaveMargin = 24;

    /// <summary>The options' values by name.</summary>
    private readonly Dictionary<string, string> options = [];

    /// <summary>Time since the start.</summary>
    private readonly Stopwatch clock = Stopwatch.StartNew();

    /// <summary>One line at a time.</summary>
    private readonly Lock logGate = new();

    /// <summary>What was last logged of each thing that is watched, so that only changes are written.</summary>
    private readonly Dictionary<string, string> last = [];

    /// <summary>The windows that were there when the drag began.</summary>
    private HashSet<nint> before = [];

    /// <summary>The window and its list.</summary>
    private Window? window;

    /// <summary>The rows' list.</summary>
    private ListView? list;

    /// <summary>The window's handle.</summary>
    private nint handle;

    /// <summary>The row the button went down on, with the press as WinUI told of it.</summary>
    private (ListViewItem Row, PointerPoint Point, POINT At)? press;

    /// <summary>WinUI's running drag.</summary>
    private IAsyncOperation<DataPackageOperation>? operation;

    /// <summary>The kind of the row in hand; null while nothing is dragged.</summary>
    private string? carried;

    /// <summary>Whether the window is out of the way.</summary>
    private bool aside;

    /// <summary>The place where the button came up.</summary>
    private POINT released;

    /// <summary>When the button came up; 0 while it is down.</summary>
    private long releasedAt;

    /// <summary>The window that takes drops in place of others.</summary>
    private Catcher? catcher;

    /// <summary>The window that says what a drop would do.</summary>
    private Sign? sign;

    /// <summary>Creates the app.</summary>
    /// <param name="args">The command line: pairs of option and value.</param>
    public LabApp(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            options[args[i]] = args[i + 1];
        }

        InitializeComponent();
    }

    /// <summary>An option's value.</summary>
    /// <param name="name">The option.</param>
    /// <param name="fallback">The value without it.</param>
    /// <returns>The value.</returns>
    private string Option(string name, string fallback) => options.GetValueOrDefault(name, fallback);

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        UnhandledException += (_, failure) => Log($"UNHANDLED {failure.Exception.GetType().Name}: {failure.Message}");
        try
        {
            Build();
        }
        catch (Exception ex)
        {
            Log($"FAILED to build: {ex}");
            throw;
        }
    }

    /// <summary>Writes a line into the log, from any thread.</summary>
    /// <param name="text">The line.</param>
    internal void Log(string text)
    {
        lock (logGate)
        {
            File.AppendAllText(Option("--log", Path.Combine(Path.GetTempPath(), "drop-paste-lab.log")), $"{clock.ElapsedMilliseconds,6} ms {text}{Environment.NewLine}");
        }
    }

    /// <summary>Writes a line only when it says something else than the last one about the same thing.</summary>
    /// <param name="about">The thing.</param>
    /// <param name="text">What is true of it now.</param>
    private void LogChange(string about, string text)
    {
        if (last.GetValueOrDefault(about) != text)
        {
            last[about] = text;
            Log($"{about}: {text}");
        }
    }

    /// <summary>Builds the window and shows it without taking the front, as the panel stands there.</summary>
    private void Build()
    {
        window = new Window { Title = "BC-TEST drop-paste lab" };
        var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        list = new ListView { IsItemClickEnabled = true, SelectionMode = ListViewSelectionMode.Single };
        foreach (string kind in Kinds)
        {
            list.Items.Add(new TextBlock { Text = $"BC-TEST {kind}", Height = 40, VerticalAlignment = VerticalAlignment.Center, Tag = kind });
        }

        window.Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.LightSteelBlue), Children = { list } };
        list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            for (var element = args.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is ListViewItem row && operation is null)
                {
                    GetCursorPos(out var at);
                    press = (row, args.GetCurrentPoint(row), at);
                }
            }
        }), true);

        handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        SetWindowLongPtr(handle, GWL_EXSTYLE, GetWindowLongPtr(handle, GWL_EXSTYLE) | WS_EX_NOACTIVATE);
        window.AppWindow.MoveAndResize(new RectInt32(int.Parse(Option("--x", "40")), int.Parse(Option("--y", "40")), 260, 330));
        window.AppWindow.Show(activateWindow: false);

        // Asked for before the first show, the flag gets lost, and the window refuses it from then on until WinUI sets it anew (the
        // panel's experience too, ClipboardFlyout.ShellSurface.cs): the window stood under others.
        presenter.IsAlwaysOnTop = false;
        presenter.IsAlwaysOnTop = true;
        string words = Option("--words", "Paste here").Replace('_', ' ');
        switch (Option("--catch", "none"))
        {
            case "always" or "refused":
                catcher = new Catcher(this, words);
                break;
            case "words":
                sign = new Sign(this, words, DataPackageOperation.None);
                break;
            case "wordscopy":
                sign = new Sign(this, words, DataPackageOperation.Copy);
                break;
        }

        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += (_, _) => Tick();
        timer.Start();
        ((Grid)window.Content).Loaded += (_, _) => window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            foreach (TextBlock text in list.Items.Cast<TextBlock>())
            {
                var row = (FrameworkElement)list.ContainerFromItem(text);
                double scale = row.XamlRoot.RasterizationScale;
                Point middle = row.TransformToVisual(null).TransformPoint(new Point(row.ActualWidth / 2, row.ActualHeight / 2));
                var origin = new POINT();
                ClientToScreen(handle, ref origin);
                Log($"place {text.Tag} {origin.X + (int)(middle.X * scale)},{origin.Y + (int)(middle.Y * scale)}");
            }

            Log("ready");
        });
    }

    /// <summary>One look at the mouse: a press becomes a drag; a drag is watched, and the window goes out of its way.</summary>
    private void Tick()
    {
        GetCursorPos(out var at);
        bool down = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
        if (press is { } pressed)
        {
            if (!down)
            {
                press = null;
            }
            else if (Math.Abs(at.X - pressed.At.X) > 8 || Math.Abs(at.Y - pressed.At.Y) > 8)
            {
                press = null;
                Start(pressed.Row, pressed.Point);
            }
        }

        if (carried is null)
        {
            return;
        }

        if (down)
        {
            released = at;
        }
        else if (releasedAt == 0)
        {
            releasedAt = clock.ElapsedMilliseconds;
            Log($"button up at {released.X},{released.Y}");
        }

        if (down && !aside)
        {
            GetWindowRect(handle, out var mine);
            if (at.X < mine.Left - LeaveMargin || at.X >= mine.Right + LeaveMargin || at.Y < mine.Top - LeaveMargin || at.Y >= mine.Bottom + LeaveMargin)
            {
                StepAside();
            }
        }

        Watch(at);
        if (down && catcher is not null)
        {
            catcher.Follow(at, Option("--catch", "none"), handle);
        }

        if (down)
        {
            sign?.Follow(at, handle);
        }
    }

    /// <summary>Starts the drag of a row.</summary>
    /// <param name="row">The row.</param>
    /// <param name="point">The press on it.</param>
    private void Start(ListViewItem row, PointerPoint point)
    {
        string kind = (string)((TextBlock)list!.ItemFromContainer(row)).Tag;
        before = TopLevelWindows();
        last.Clear();
        releasedAt = 0;
        TypedEventHandler<UIElement, DragStartingEventArgs>? starting = null;
        starting = (sender, start) =>
        {
            sender.DragStarting -= starting;
            start.AllowedOperations = DataPackageOperation.Copy;
            DragData.Give(start.Data, Formats(kind), format => Log($"asked for {format}"));
            Log($"begin {kind}");
        };
        row.DragStarting += starting;
        try
        {
            operation = row.StartDragAsync(point);
            carried = kind;
            operation.Completed = (finished, status) => window!.DispatcherQueue.TryEnqueue(() =>
                End(kind, status == AsyncStatus.Completed ? finished.GetResults() : DataPackageOperation.None, status));
        }
        catch (Exception ex)
        {
            row.DragStarting -= starting;
            operation = null;
            Log($"StartDragAsync failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
        }
    }

    /// <summary>A drag is over: puts the window back, and pastes where nothing took the row, when asked to.</summary>
    /// <param name="kind">What was dragged.</param>
    /// <param name="result">What the target did with it.</param>
    /// <param name="status">How WinUI ended the drag.</param>
    private async void End(string kind, DataPackageOperation result, AsyncStatus status)
    {
        operation = null;
        carried = null;
        long up = releasedAt;
        bool caught = catcher?.TakeCaught() == true;
        catcher?.Hide();
        sign?.Hide();
        Log($"END {kind} result={result} status={status} caught={caught} after={(up == 0 ? "-" : (clock.ElapsedMilliseconds - up).ToString())}ms");
        nint under = GetAncestor(WindowFromPoint(released), GA_ROOT);
        if (up != 0 && (result == DataPackageOperation.None || caught) && under != handle && Option("--after", "none") == "paste")
        {
            var package = new DataPackage();
            package.SetText(TextOf(kind));
            Clipboard.SetContent(package);
            Clipboard.Flush();
            Click();
            await Task.Delay(60);
            Log($"pointer after the click: {PointerShape()}; in front: {Describe(GetForegroundWindow())}");
            SendKeys(VK_CONTROL, VK_V);
            Log("pasted");
        }

        await Task.Delay(80);
        ComeBack();
        Log("back");
    }

    /// <summary>The words of a row.</summary>
    /// <param name="kind">The row.</param>
    /// <returns>The text it stands for.</returns>
    private static string TextOf(string kind) => $"[{kind}]";

    /// <summary>What a row offers other programs, made when one of them asks.</summary>
    /// <param name="kind">The row.</param>
    /// <returns>The formats, the best first.</returns>
    private IReadOnlyList<DragFormat> Formats(string kind)
    {
        DragFormat plain = new(ClipFormatNames.UnicodeText, () => UnicodeTextCodec.Encode(TextOf(kind)));
        DragFormat[] Files(int count) =>
        [
            new(ClipFormatNames.HDrop, () => DropFilesCodec.Encode(MakeFiles(count))),
            new(ClipFormatNames.PreferredDropEffect, () => [1, 0, 0, 0]),
        ];
        return kind switch
        {
            "file" => Files(1),
            "files" => Files(3),
            "mixed" => [.. Files(2), plain],
            "picture" => [.. Files(1), new("PNG", () => OnePixel), new(ClipFormatNames.Dib, OnePixelBitmap)],
            "rich" =>
            [
                new(ClipFormatNames.Html, () => Encoding.UTF8.GetBytes(HtmlFormatHelper.CreateHtmlFormat($"<b>{TextOf(kind)}</b>") + "\0")),
                new(ClipFormatNames.Rtf, () => Encoding.ASCII.GetBytes(@"{\rtf1\ansi {\b " + TextOf(kind) + "}}\0")),
                plain,
            ],
            _ => [plain],
        };
    }

    /// <summary>A red picture of 32 by 32 pixels as a device-independent bitmap.</summary>
    /// <returns>Its bytes: header, then pixels.</returns>
    private static byte[] OnePixelBitmap()
    {
        const int side = 32;
        var bytes = new byte[40 + (side * side * 4)];
        BitConverter.TryWriteBytes(bytes.AsSpan(0), 40);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), side);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), side);
        BitConverter.TryWriteBytes(bytes.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(bytes.AsSpan(14), (short)32);
        for (int i = 40; i < bytes.Length; i += 4)
        {
            bytes[i + 2] = 0xE0;
            bytes[i + 3] = 0xFF;
        }

        return bytes;
    }

    /// <summary>Writes the pictures a drag brings.</summary>
    /// <param name="count">How many.</param>
    /// <returns>Their paths.</returns>
    private static string[] MakeFiles(int count)
    {
        string folder = Path.Combine(Path.GetTempPath(), "BC-TEST-drop");
        Directory.CreateDirectory(folder);
        string[] paths = [.. Enumerable.Range(1, count).Select(number => Path.Combine(folder, $"BC-TEST-{number}.png"))];
        foreach (string path in paths)
        {
            File.WriteAllBytes(path, OnePixel);
        }

        return paths;
    }

    /// <summary>The window gets out of the way, in the way under test.</summary>
    private void StepAside()
    {
        aside = true;
        string how = Option("--aside", "none");
        switch (how)
        {
            case "cloak":
                int cloaked = 1;
                DwmSetWindowAttribute(handle, DWMWA_CLOAK, ref cloaked, sizeof(int));
                break;
            case "hide":
                window!.AppWindow.Hide();
                break;
            case "away":
                SetWindowPos(handle, 0, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                break;
            case "layered":
                SetWindowLongPtr(handle, GWL_EXSTYLE, GetWindowLongPtr(handle, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TRANSPARENT);
                SetLayeredWindowAttributes(handle, 0, 70, LWA_ALPHA);
                break;
        }

        Log($"left the window; aside={how}");
    }

    /// <summary>The window is back where it was.</summary>
    private void ComeBack()
    {
        if (!aside)
        {
            return;
        }

        aside = false;
        switch (Option("--aside", "none"))
        {
            case "cloak":
                int cloaked = 0;
                DwmSetWindowAttribute(handle, DWMWA_CLOAK, ref cloaked, sizeof(int));
                break;
            case "hide":
                window!.AppWindow.Show(activateWindow: false);
                break;
            case "away":
                SetWindowPos(handle, 0, int.Parse(Option("--x", "40")), int.Parse(Option("--y", "40")), 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                break;
            case "layered":
                SetLayeredWindowAttributes(handle, 0, 255, LWA_ALPHA);
                SetWindowLongPtr(handle, GWL_EXSTYLE, GetWindowLongPtr(handle, GWL_EXSTYLE) & ~(WS_EX_LAYERED | WS_EX_TRANSPARENT));
                break;
        }
    }

    /// <summary>Logs what changed since the last look: under the pointer, its shape, new windows, the front.</summary>
    /// <param name="at">Where the pointer is.</param>
    private void Watch(POINT at)
    {
        LogChange("under", Describe(WindowFromPoint(at)));
        LogChange("pointer", PointerShape());
        LogChange("front", Describe(GetForegroundWindow()));
        foreach (nint other in TopLevelWindows())
        {
            if (!before.Contains(other) && other != handle && other != catcher?.Handle && other != sign?.Handle)
            {
                GetWindowRect(other, out var area);
                LogChange($"new window {other:X}", $"{Describe(other)} {area.Right - area.Left}x{area.Bottom - area.Top} style={GetWindowLongPtr(other, GWL_EXSTYLE):X}");
            }
        }
    }

    /// <summary>The visible top-level windows.</summary>
    /// <returns>Their handles.</returns>
    private static HashSet<nint> TopLevelWindows()
    {
        var found = new HashSet<nint>();
        EnumWindows((other, _) =>
        {
            if (IsWindowVisible(other))
            {
                found.Add(other);
            }

            return true;
        }, 0);
        return found;
    }

    /// <summary>The pointer's shape by Windows' own name for it.</summary>
    /// <returns>The name, the handle for a program's own shape, and whether it shows.</returns>
    internal static string PointerShape()
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info))
        {
            return "?";
        }

        foreach (var (id, name) in new[] { (32512, "arrow"), (32513, "ibeam"), (32514, "wait"), (32515, "cross"), (32516, "up"), (32646, "sizeall"), (32648, "no"), (32649, "hand"), (32650, "appstarting") })
        {
            if (info.hCursor == LoadCursor(0, id))
            {
                return $"{name} flags={info.flags}";
            }
        }

        return $"{info.hCursor:X} flags={info.flags}";
    }

    /// <summary>Names a window: its class, its program, and which window above it takes drops.</summary>
    /// <param name="target">The window.</param>
    /// <returns>The description, without its title.</returns>
    internal static string Describe(nint target)
    {
        if (target == 0)
        {
            return "none";
        }

        return $"{ClassOf(target)} of {ProgramOf(target)}; drops: {TakesDrops(target)}";
    }

    /// <summary>A window's class.</summary>
    /// <param name="target">The window.</param>
    /// <returns>Its name.</returns>
    internal static string ClassOf(nint target)
    {
        var name = new char[256];
        return new string(name, 0, GetClassName(target, name, name.Length));
    }

    /// <summary>The program a window belongs to.</summary>
    /// <param name="target">The window.</param>
    /// <returns>Its name without the extension.</returns>
    internal static string ProgramOf(nint target)
    {
        GetWindowThreadProcessId(target, out uint id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return "?";
        }
    }

    /// <summary>Who takes a drop on a window: itself or the nearest window above it that is registered, or takes files the old way.</summary>
    /// <param name="target">The window.</param>
    /// <returns>"ole CLASS", "files CLASS", or "nobody".</returns>
    internal static string TakesDrops(nint target)
    {
        string old = "nobody";
        for (nint at = target; at != 0; at = GetAncestor(at, GA_PARENT))
        {
            if (GetProp(at, "OleDropTargetInterface") != 0)
            {
                return $"ole {ClassOf(at)}";
            }

            if (old == "nobody" && (GetWindowLongPtr(at, GWL_EXSTYLE) & WS_EX_ACCEPTFILES) != 0)
            {
                old = $"files {ClassOf(at)}";
            }

            if ((GetWindowLongPtr(at, GWL_STYLE) & WS_CHILD) == 0)
            {
                break;
            }
        }

        return old;
    }

    /// <summary>A click of the left button at the place of the release, whatever the pointer did since.</summary>
    private void Click()
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        int x = (int)Math.Ceiling((released.X - left) * 65536.0 / width), y = (int)Math.Ceiling((released.Y - top) * 65536.0 / height);
        const uint place = 0x8000 | 0x4000 | 0x0001;
        Send([Mouse(x, y, place), Mouse(x, y, place | 0x0002), Mouse(x, y, place | 0x0004)]);
        Log($"clicked at {released.X},{released.Y}");
    }

    /// <summary>Presses a key with another one held.</summary>
    /// <param name="held">The key that is held.</param>
    /// <param name="key">The key.</param>
    private static void SendKeys(ushort held, ushort key) => Send([Key(held, 0), Key(key, 0), Key(key, 2), Key(held, 2)]);

    /// <summary>A mouse event.</summary>
    /// <param name="x">Place from the left, in 65,536ths of all screens.</param>
    /// <param name="y">Place from the top.</param>
    /// <param name="flags">What happens.</param>
    /// <returns>The event.</returns>
    private static INPUT Mouse(int x, int y, uint flags) => new() { type = 0, mouse = new MOUSEINPUT { dx = x, dy = y, dwFlags = flags } };

    /// <summary>A key event.</summary>
    /// <param name="key">The virtual key.</param>
    /// <param name="flags">2 for the key going up.</param>
    /// <returns>The event.</returns>
    private static INPUT Key(ushort key, uint flags) => new() { type = 1, key = new KEYBDINPUT { wVk = key, dwFlags = flags } };

    /// <summary>Injects events.</summary>
    /// <param name="events">The events.</param>
    private static void Send(INPUT[] events) => SendInput((uint)events.Length, events, Marshal.SizeOf<INPUT>());
}

/// <summary>COM's drop target, the methods in the vtable's order.</summary>
[GeneratedComInterface]
[Guid("00000122-0000-0000-C000-000000000046")]
internal unsafe partial interface IOleDropTarget
{
    /// <summary>A drag comes over the window.</summary>
    /// <param name="data">Its data object.</param>
    /// <param name="keys">Buttons and keys.</param>
    /// <param name="at">Where, in pixels of the screen.</param>
    /// <param name="effect">What is allowed; receives what a drop would do.</param>
    /// <returns>An HRESULT.</returns>
    [PreserveSig]
    int DragEnter(nint data, uint keys, POINT at, uint* effect);

    /// <summary>It moves on over the window.</summary>
    /// <param name="keys">Buttons and keys.</param>
    /// <param name="at">Where.</param>
    /// <param name="effect">As in <see cref="DragEnter"/>.</param>
    /// <returns>An HRESULT.</returns>
    [PreserveSig]
    int DragOver(uint keys, POINT at, uint* effect);

    /// <summary>It is gone.</summary>
    /// <returns>An HRESULT.</returns>
    [PreserveSig]
    int DragLeave();

    /// <summary>It is let go.</summary>
    /// <param name="data">Its data object.</param>
    /// <param name="keys">Buttons and keys.</param>
    /// <param name="at">Where.</param>
    /// <param name="effect">Receives what was done.</param>
    /// <returns>An HRESULT.</returns>
    [PreserveSig]
    int Drop(nint data, uint keys, POINT at, uint* effect);
}

/// <summary>A nearly invisible window under the pointer that takes a drop in place of the program behind it.</summary>
[GeneratedComClass]
internal sealed unsafe partial class Catcher : IOleDropTarget
{
    /// <summary>Its side, in pixels.</summary>
    private const int Side = 60;

    /// <summary>The lab, for its log.</summary>
    private readonly LabApp lab;

    /// <summary>The words shown beside the pointer.</summary>
    private readonly string words;

    /// <summary>The window procedure; kept, because Windows holds only its address.</summary>
    private readonly WindowProcedure procedure = DefWindowProc;

    /// <summary>Whether it stands under the pointer.</summary>
    private bool shown;

    /// <summary>Whether the last drop was taken here.</summary>
    private bool caught;

    /// <summary>Its handle.</summary>
    public nint Handle { get; }

    /// <summary>Creates the window, out of sight, and registers it for drops.</summary>
    /// <param name="lab">The lab.</param>
    /// <param name="words">The words beside the pointer.</param>
    public Catcher(LabApp lab, string words)
    {
        this.lab = lab;
        this.words = words;
        lab.Log($"OleInitialize 0x{OleInitialize(0):X8}");
        nint name = Marshal.StringToHGlobalUni("BC-TEST catcher");
        var description = new WNDCLASSEX { cbSize = (uint)sizeof(WNDCLASSEX), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedure), hInstance = GetModuleHandle(0), lpszClassName = name };
        RegisterClassEx(ref description);
        Handle = CreateWindowEx(
            WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, name, 0, WS_POPUP, 0, 0, Side, Side, 0, 0, description.hInstance, 0);
        SetLayeredWindowAttributes(Handle, 0, 1, LWA_ALPHA);
        nint target = (nint)ComInterfaceMarshaller<IOleDropTarget>.ConvertToUnmanaged(this);
        lab.Log($"catcher {Handle:X}; RegisterDragDrop 0x{RegisterDragDrop(Handle, target):X8}");
    }

    /// <summary>Stands under the pointer where it should, and gets out of the way elsewhere.</summary>
    /// <param name="at">The pointer.</param>
    /// <param name="when">"always" or "refused".</param>
    /// <param name="own">The lab's window, which it never covers.</param>
    public void Follow(POINT at, string when, nint own)
    {
        // What lies there without it: a window that lets hits through is not found.
        SetWindowLongPtr(Handle, GWL_EXSTYLE, GetWindowLongPtr(Handle, GWL_EXSTYLE) | WS_EX_TRANSPARENT);
        nint under = WindowFromPoint(at);
        SetWindowLongPtr(Handle, GWL_EXSTYLE, GetWindowLongPtr(Handle, GWL_EXSTYLE) & ~WS_EX_TRANSPARENT);
        bool wanted = under != 0 && GetAncestor(under, GA_ROOT) != own && (when == "always" || LabApp.TakesDrops(under) == "nobody");
        if (wanted)
        {
            SetWindowPos(Handle, HWND_TOPMOST, at.X - (Side / 2), at.Y - (Side / 2), Side, Side, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            if (!shown)
            {
                lab.Log($"catcher over {LabApp.Describe(under)}");
            }
        }
        else if (shown)
        {
            Hide();
        }

        shown = wanted;
    }

    /// <summary>Takes it off the screen.</summary>
    public void Hide()
    {
        shown = false;
        ShowWindow(Handle, 0);
    }

    /// <summary>Whether the last drop was taken here; asked once.</summary>
    /// <returns>Whether it was.</returns>
    public bool TakeCaught()
    {
        bool was = caught;
        caught = false;
        return was;
    }

    /// <inheritdoc/>
    public int DragEnter(nint data, uint keys, POINT at, uint* effect)
    {
        lab.Log($"catcher: enter, allowed {*effect}");
        *effect = 1;
        Say(data);
        return 0;
    }

    /// <inheritdoc/>
    public int DragOver(uint keys, POINT at, uint* effect)
    {
        *effect = 1;
        return 0;
    }

    /// <inheritdoc/>
    public int DragLeave()
    {
        lab.Log("catcher: leave");
        return 0;
    }

    /// <inheritdoc/>
    public int Drop(nint data, uint keys, POINT at, uint* effect)
    {
        lab.Log($"catcher: DROP at {at.X},{at.Y}");
        caught = true;
        *effect = 1;
        return 0;
    }

    /// <summary>Leaves the words for Windows' picture of the drag with the data object ("DropDescription").</summary>
    /// <param name="data">The data object.</param>
    private void Say(nint data)
    {
        var bytes = new byte[4 + (260 * 2 * 2)];
        BitConverter.TryWriteBytes(bytes, 1);
        Encoding.Unicode.GetBytes(words).CopyTo(bytes, 4);
        nint memory = GlobalAlloc(2, (nuint)bytes.Length);
        nint pointer = GlobalLock(memory);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        GlobalUnlock(memory);
        var format = new FORMATETC { cfFormat = (ushort)RegisterClipboardFormat("DropDescription"), dwAspect = 1, lindex = -1, tymed = 1 };
        var medium = new STGMEDIUM { tymed = 1, handle = memory };
        nint* table = *(nint**)data;
        int answer = ((delegate* unmanaged[Stdcall]<nint, FORMATETC*, STGMEDIUM*, int, int>)table[7])(data, &format, &medium, 1);
        lab.Log($"catcher: SetData(DropDescription) 0x{answer:X8}");
    }
}
