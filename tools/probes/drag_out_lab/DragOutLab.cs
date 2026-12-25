// ─────────────────────────────────────────────────────────────────────────────────────────────────────
// Drag-out lab: which way of dragging a card out of a window like BetterClipboard's panel gives other programs what they
// need (files made late, texts, both), while another program keeps the keyboard (CLAUDE.md §2.94, issue #19).
//
//   DragOutLab.exe --mode W1|W1b|W2|W2p|W2t --cards text|file|files|mixed --log FILE [--esc] [--slow MS] [--hide] [--refuse]
//                  [--guard]
//
//   W1    WinUI's ListView drag (CanDragItems); the DataPackage makes its data late (SetDataProvider).
//   W1b   WinUI's ListView drag; the DataPackage carries BetterClipboard's own data object (DragData.Give).
//   W2    an own threshold, then UIElement.StartDragAsync; the own data object as in W1b.
//   W2p   W2 with a picture of its own under the pointer: the row and a number, drawn by WinUI while the drag starts.
//   W2t   W2p started by a timer that looks at the pointer from the press on, not by the list's own pointer events: those end
//         at the window's edge, so a hand that leaves the window at once never starts W2 (drive.ps1 -Jump).
//
// Windows' own DoDragDrop was tried too, on the UI thread and on a thread of its own, and is not here any more: it never
// ended, and no target ever saw it. WinUI has the mouse of its whole process delivered as pointer messages ("mouse as pointer
// messages: True" in the log), so DoDragDrop's loop, which waits for mouse messages, sees neither a move nor the button.
//
// The panel takes W2: the way that lets it say when a drag begins, draw the picture, and end the drag with Esc while another
// program has the keyboard. Two more things to know: a window that is hidden right after the button came up can end the drag
// before the target took anything (Explorer got nothing, the receiver everything: --hide --slow 2500), and a drop on a button
// of the window makes that window the one in front, whatever its style says: the app the user types in loses the keyboard, and a
// rename in it is over. A hook that refuses activations is not even asked (--guard). A button that says what a drop would do
// but takes none, and sees by itself that the cards were let go on it, leaves the front alone (--refuse); the panel does that.
//
// The window is always on top and never becomes the window in front (WS_EX_NOACTIVATE), as the panel is while the app keeps
// the keyboard. It has a list of rows and two "groups" that take drops. Everything goes into the log with a time: what
// starts, what is asked for and when, what the groups see, clicks, changes of the window in front, the UI thread's longest
// silence. drive.ps1 reads the rows' places from the log, moves the mouse and looks at the targets.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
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
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;

namespace DragOutLab;

/// <summary>Entry point: WinUI's start-up with a custom Main, like BetterClipboard.App's Program.</summary>
public static class Program
{
    /// <summary>The folder that exists only inside claude-desktops Windows desktops.</summary>
    private const string GuardFolder = @"C:\ProgramData\claude-desktop";

    /// <summary>Starts the lab, or refuses outside a disposable desktop.</summary>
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
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new LabApp(args);
        });
        return 0;
    }
}

/// <summary>The lab application: one window, one way of dragging, a log file.</summary>
public sealed partial class LabApp : Application
{
    /// <summary>A valid picture of one pixel; the files a drag makes hold it.</summary>
    private static readonly byte[] OnePixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    /// <summary>The way of dragging.</summary>
    private readonly string mode;

    /// <summary>What is dragged.</summary>
    private readonly string cards;

    /// <summary>The log file.</summary>
    private readonly string logPath;

    /// <summary>Whether Esc, read from the keyboard itself, gives a drag up (as the panel's hook will).</summary>
    private readonly bool esc;

    /// <summary>How long making a file takes, in milliseconds.</summary>
    private readonly int slow;

    /// <summary>Whether the window goes away a moment after the button came up, as the panel does, with the drop still at work.</summary>
    private readonly bool hide;

    /// <summary>Whether the groups say what a drop would do, but take none: nothing then puts the window in front.</summary>
    private readonly bool refuse;

    /// <summary>Whether a hook refuses every activation of the window while a drag runs (<see cref="OnCbt"/>).</summary>
    private readonly bool guard;

    /// <summary>The hook's procedure; kept, because Windows holds only its address.</summary>
    private static HookProcedure? cbt;

    /// <summary>The lab, for the hook's procedure.</summary>
    private static LabApp? hooked;

    /// <summary>When the button came up during the drag; 0 before.</summary>
    private long upSince;

    /// <summary>What W2p draws its picture from: the row's own picture under a number, invisible in the window.</summary>
    private Grid? picture;

    /// <summary>The row's picture inside <see cref="picture"/>.</summary>
    private Image? pictureRow;

    /// <summary>Time since the start.</summary>
    private readonly Stopwatch clock = Stopwatch.StartNew();

    /// <summary>One line at a time.</summary>
    private readonly Lock logGate = new();

    /// <summary>The window.</summary>
    private Window? window;

    /// <summary>The rows.</summary>
    private ListView? list;

    /// <summary>Where the left button went down, in the list's coordinates; null while it is up.</summary>
    private Point? pressed;

    /// <summary>The row the button went down on.</summary>
    private ListViewItem? pressedRow;

    /// <summary>The press as WinUI told of it, for a drag that a timer starts (W2t).</summary>
    private PointerPoint? pressedPoint;

    /// <summary>Where the pointer was at the press, in pixels of the screen (W2t).</summary>
    private POINT pressedAt;

    /// <summary>The running drag of WinUI's (W2), to give it up.</summary>
    private IAsyncOperation<DataPackageOperation>? operation;

    /// <summary>Whether a drag runs.</summary>
    private bool dragging;

    /// <summary>When the UI thread last ran its timer.</summary>
    private long lastTick;

    /// <summary>The longest time between two ticks during the current drag.</summary>
    private long longestGap;

    /// <summary>The window last seen in front.</summary>
    private nint lastForeground;

    /// <summary>Creates the app.</summary>
    /// <param name="args">The command line.</param>
    public LabApp(string[] args)
    {
        mode = Option(args, "--mode") ?? "W1";
        cards = Option(args, "--cards") ?? "file";
        logPath = Option(args, "--log") ?? Path.Combine(Path.GetTempPath(), "drag-out-lab.log");
        esc = args.Contains("--esc");
        slow = int.Parse(Option(args, "--slow") ?? "0", CultureInfo.InvariantCulture);
        hide = args.Contains("--hide");
        refuse = args.Contains("--refuse");
        guard = args.Contains("--guard");
        InitializeComponent();
    }

    /// <summary>The value after an option.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="name">The option.</param>
    /// <returns>The value, or null.</returns>
    private static string? Option(string[] args, string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;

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
    private void Log(string text)
    {
        string line = $"{clock.ElapsedMilliseconds,6} ms  [{Environment.CurrentManagedThreadId,2}] {(dragging ? "drag " : "     ")}{text}{Environment.NewLine}";
        lock (logGate)
        {
            File.AppendAllText(logPath, line);
        }
    }

    /// <summary>Builds the window and shows it without taking the front.</summary>
    private void Build()
    {
        window = new Window { Title = "BC-TEST drag-out lab" };
        var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);

        list = new ListView { IsItemClickEnabled = true, SelectionMode = ListViewSelectionMode.Single, Width = 260 };
        for (int row = 0; row < 7; row++)
        {
            list.Items.Add(new TextBlock { Text = $"BC-TEST row {row}", Height = 40, VerticalAlignment = VerticalAlignment.Center });
        }

        list.ItemClick += (_, args) => Log($"click row {list.Items.IndexOf(args.ClickedItem)}");
        var groups = new StackPanel { Width = 90, Spacing = 8 };
        for (int group = 0; group < 2; group++)
        {
            groups.Children.Add(MakeGroup(group));
        }

        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        columns.Children.Add(groups);
        columns.Children.Add(list);
        pictureRow = new Image { Width = 200, Height = 40, Stretch = Stretch.Uniform };
        picture = new Grid
        {
            Width = 220,
            Height = 56,
            Opacity = 0,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Children =
            {
                new Border
                {
                    Background = new SolidColorBrush(Microsoft.UI.Colors.White), BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 8, 12, 0), Child = pictureRow,
                },
                new Border
                {
                    Background = new SolidColorBrush(Microsoft.UI.Colors.DarkRed), CornerRadius = new CornerRadius(11), Height = 22, MinWidth = 22, Padding = new Thickness(6, 0, 6, 0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "3", Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        var root = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.LightSteelBlue) };
        root.Children.Add(picture);
        root.Children.Add(columns);
        window.Content = root;
        WireDrag();
        hooked = this;
        cbt = OnCbt;
        SetWindowsHookEx(5, cbt, 0, GetCurrentThreadId());

        nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | 0x08000000);
        window.AppWindow.MoveAndResize(new RectInt32(40, 40, 380, 420));
        window.AppWindow.Show(activateWindow: false);
        window.Activated += (_, args) => Log($"window {args.WindowActivationState}");

        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += (_, _) => Tick();
        timer.Start();

        root.Loaded += (_, _) => window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            for (int row = 0; row < list.Items.Count; row++)
            {
                LogPlace($"row {row}", (FrameworkElement)list.ContainerFromIndex(row), handle);
            }

            for (int group = 0; group < 2; group++)
            {
                LogPlace($"group {group}", (FrameworkElement)groups.Children[group], handle);
            }

            Log($"mouse as pointer messages: {IsMouseInPointerEnabled()}");
            Log($"ready mode={mode} cards={cards}");
        });
    }

    /// <summary>Logs where an element's middle is on the screen, in physical pixels.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="element">The element.</param>
    /// <param name="handle">The window.</param>
    private void LogPlace(string name, FrameworkElement element, nint handle)
    {
        double scale = element.XamlRoot.RasterizationScale;
        Point middle = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        var origin = new POINT();
        ClientToScreen(handle, ref origin);
        Log($"place {name} {origin.X + (int)(middle.X * scale)},{origin.Y + (int)(middle.Y * scale)}");
    }

    /// <summary>A place that takes drops, like a group's icon.</summary>
    /// <param name="index">Its number.</param>
    /// <returns>The button.</returns>
    private Button MakeGroup(int index)
    {
        var button = new Button { Content = $"group {index}", Width = 84, Height = 60, AllowDrop = true };
        button.DragEnter += (_, args) =>
        {
            Log($"group {index} enter: {string.Join('|', args.DataView.AvailableFormats)}");
            args.AcceptedOperation = refuse ? DataPackageOperation.None : DataPackageOperation.Copy;
        };
        button.DragOver += (_, args) =>
        {
            args.AcceptedOperation = refuse ? DataPackageOperation.None : DataPackageOperation.Copy;
            args.DragUIOverride.Caption = $"Add to group {index}";
        };
        button.DragLeave += (_, _) => Log($"group {index} leave; left button {((GetAsyncKeyState(1) & 0x8000) != 0 ? "down" : "up")}");
        button.Drop += (_, args) =>
        {
            args.AcceptedOperation = DataPackageOperation.Copy;
            Log($"group {index} DROP");
        };
        return button;
    }

    /// <summary>Connects the way of dragging under test.</summary>
    private void WireDrag()
    {
        if (mode is "W1" or "W1b")
        {
            list!.CanDragItems = true;
            list.DragItemsStarting += (_, args) =>
            {
                Begin();
                if (mode == "W1")
                {
                    OfferLate(args.Data);
                }
                else
                {
                    DragData.Give(args.Data, Formats(), Taken);
                }

                args.Data.RequestedOperation = DataPackageOperation.Copy;
            };
            list.DragItemsCompleted += (_, args) => End($"DropResult={args.DropResult}");
            return;
        }

        list!.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (args.GetCurrentPoint(list).Properties.IsLeftButtonPressed && RowUnder(args.OriginalSource as DependencyObject) is { } row)
            {
                pressed = args.GetCurrentPoint(list).Position;
                pressedRow = row;
                pressedPoint = args.GetCurrentPoint(row);
                GetCursorPos(out pressedAt);
            }
        }), true);
        list.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, args) =>
        {
            if (mode == "W2t" || pressed is not { } from || dragging || !args.GetCurrentPoint(list).Properties.IsLeftButtonPressed)
            {
                return;
            }

            Point now = args.GetCurrentPoint(list).Position;
            if (Math.Abs(now.X - from.X) > 8 || Math.Abs(now.Y - from.Y) > 8)
            {
                pressed = null;
                StartOwn(args.GetCurrentPoint(pressedRow!));
            }
        }), true);
        list.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) =>
        {
            Log("pointer released");
            pressed = null;
        }), true);
        list.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => Log("pointer capture lost")), true);
        list.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Log("pointer canceled")), true);
    }

    /// <summary>The row an element belongs to.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The row, or null.</returns>
    private static ListViewItem? RowUnder(DependencyObject? element)
    {
        while (element is not null and not ListViewItem)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element as ListViewItem;
    }

    /// <summary>Starts a drag the list knows nothing of.</summary>
    /// <param name="point">The pointer, in the row's coordinates: at the move that made it a drag, or at the press.</param>
    private void StartOwn(PointerPoint point)
    {
        switch (mode)
        {
            case "W2":
            case "W2p":
            case "W2t":
                var row = pressedRow!;
                TypedEventHandler<UIElement, DragStartingEventArgs>? starting = null;
                starting = async (sender, start) =>
                {
                    sender.DragStarting -= starting;
                    Begin();
                    DragData.Give(start.Data, Formats(), Taken);
                    start.AllowedOperations = DataPackageOperation.Copy;
                    if (mode != "W2")
                    {
                        await SetPictureAsync(row, start);
                    }
                };
                row.DragStarting += starting;
                try
                {
                    operation = row.StartDragAsync(point);
                    operation.Completed = (finished, status) => window!.DispatcherQueue.TryEnqueue(() =>
                    {
                        operation = null;
                        End($"status={status} result={(status == AsyncStatus.Completed ? finished.GetResults().ToString() : finished.ErrorCode?.Message ?? "-")}");
                    });
                }
                catch (Exception ex)
                {
                    row.DragStarting -= starting;
                    End($"StartDragAsync failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
                }

                break;
        }
    }

    /// <summary>Draws the picture of W2p and gives it to the drag, which waits for it.</summary>
    /// <param name="row">The dragged row.</param>
    /// <param name="start">The starting drag.</param>
    /// <returns>A task.</returns>
    private async Task SetPictureAsync(ListViewItem row, DragStartingEventArgs start)
    {
        long began = clock.ElapsedMilliseconds;
        var deferral = start.GetDeferral();
        try
        {
            var card = new RenderTargetBitmap();
            await card.RenderAsync(row, 200, 40);
            long first = clock.ElapsedMilliseconds;
            pictureRow!.Source = card;
            picture!.UpdateLayout();
            var whole = new RenderTargetBitmap();
            await whole.RenderAsync(picture);
            var pixels = await whole.GetPixelsAsync();
            var bitmap = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                pixels, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, whole.PixelWidth, whole.PixelHeight, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            start.DragUI.SetContentFromSoftwareBitmap(bitmap, new Point(30, 30));
            Log($"picture {whole.PixelWidth}x{whole.PixelHeight} after {first - began} + {clock.ElapsedMilliseconds - first} ms; left button {((GetAsyncKeyState(1) & 0x8000) != 0 ? "down" : "up")}");
        }
        catch (Exception ex)
        {
            Log($"picture failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>A drag begins.</summary>
    private void Begin()
    {
        dragging = true;
        upSince = 0;
        longestGap = 0;
        lastTick = clock.ElapsedMilliseconds;
        Log($"begin on row {(pressedRow is null ? "?" : list!.IndexFromContainer(pressedRow).ToString(CultureInfo.InvariantCulture))}");
    }

    /// <summary>
    /// Windows is about to activate a window of this thread, or to give one the keyboard: says who asks, by the modules on the
    /// stack, and refuses it with --guard while a drag runs.
    /// </summary>
    /// <param name="code">What is about to happen (5 activation, 9 focus).</param>
    /// <param name="wide">The window.</param>
    /// <param name="small">More about it.</param>
    /// <returns>1 to refuse it.</returns>
    private static nint OnCbt(int code, nint wide, nint small)
    {
        if (code is 5 or 9 && hooked is { } lab)
        {
            var frames = new nint[48];
            int count = RtlCaptureStackBackTrace(0, frames.Length, frames, 0);
            var modules = new List<string>();
            for (int i = 0; i < count; i++)
            {
                var path = new char[260];
                string name = GetModuleHandleEx(6, frames[i], out nint module) ? Path.GetFileName(new string(path, 0, GetModuleFileName(module, path, path.Length))) : "managed";
                if (modules.Count == 0 || modules[^1] != name)
                {
                    modules.Add(name);
                }
            }

            bool refused = lab.guard && lab.dragging;
            lab.Log($"about to {(code == 5 ? "activate" : "focus")} {wide:X}{(refused ? ", refused" : string.Empty)}: {string.Join(" < ", modules)}");
            if (refused)
            {
                return 1;
            }
        }

        return CallNextHookEx(0, code, wide, small);
    }

    /// <summary>A drag is over.</summary>
    /// <param name="how">How it ended.</param>
    private void End(string how)
    {
        Log($"END {how}; the UI thread's longest silence {longestGap} ms");
        dragging = false;
        pressed = null;
    }

    /// <summary>A program takes a format.</summary>
    /// <param name="format">Its name.</param>
    private void Taken(string format) => Log($"asked for {format}; left button {((GetAsyncKeyState(1) & 0x8000) != 0 ? "down" : "up")}");

    /// <summary>What the drag offers, made late.</summary>
    /// <returns>The formats.</returns>
    private IReadOnlyList<DragFormat> Formats()
    {
        const string text = "BC-TEST dragged text \u05d0\u05d1";
        DragFormat plain = new(ClipFormatNames.UnicodeText, () => UnicodeTextCodec.Encode(text));
        DragFormat[] files =
        [
            new(ClipFormatNames.HDrop, () => DropFilesCodec.Encode(MakeFiles(cards == "file" ? 1 : 3))),
            new(ClipFormatNames.PreferredDropEffect, () => [1, 0, 0, 0]),
        ];
        return cards switch
        {
            "text" =>
            [
                new(ClipFormatNames.Html, () => Html(text)),
                new(ClipFormatNames.Rtf, () => Encoding.ASCII.GetBytes(@"{\rtf1\ansi BC-TEST {\b dragged} text}" + "\0")),
                plain,
            ],
            "mixed" => [.. files, plain],
            _ => files,
        };
    }

    /// <summary>Text as Windows' HTML format.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The bytes.</returns>
    private static byte[] Html(string text) => Encoding.UTF8.GetBytes(HtmlFormatHelper.CreateHtmlFormat($"<b>{text}</b>") + "\0");

    /// <summary>The same offer through a WinRT data package that makes its data late.</summary>
    /// <param name="package">The package.</param>
    private void OfferLate(DataPackage package)
    {
        if (cards is "text" or "mixed")
        {
            package.SetDataProvider(StandardDataFormats.Text, request =>
            {
                Taken("Text (provider)");
                request.SetData("BC-TEST dragged text");
            });
        }

        if (cards != "text")
        {
            package.SetDataProvider(StandardDataFormats.StorageItems, async request =>
            {
                Taken("StorageItems (provider)");
                var deferral = request.GetDeferral();
                try
                {
                    var items = new List<IStorageItem>();
                    foreach (string path in await Task.Run(() => MakeFiles(cards == "file" ? 1 : 3)))
                    {
                        items.Add(await StorageFile.GetFileFromPathAsync(path));
                    }

                    request.SetData(items);
                }
                catch (Exception ex)
                {
                    Log($"provider failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
                }
                finally
                {
                    deferral.Complete();
                }
            });
        }
    }

    /// <summary>Writes the pictures a drag brings.</summary>
    /// <param name="count">How many.</param>
    /// <returns>Their paths.</returns>
    private string[] MakeFiles(int count)
    {
        string folder = Path.Combine(Path.GetTempPath(), "BC-TEST-drag");
        Directory.CreateDirectory(folder);
        Thread.Sleep(slow);
        string[] paths = [.. Enumerable.Range(1, count).Select(number => Path.Combine(folder, $"BC-TEST {mode} {number}.png"))];
        foreach (string path in paths)
        {
            File.WriteAllBytes(path, OnePixel);
        }

        Log($"wrote {count} file(s)");
        return paths;
    }

    /// <summary>The timer: how long the UI thread was silent, which window is in front, Esc.</summary>
    private void Tick()
    {
        long now = clock.ElapsedMilliseconds;
        if (dragging)
        {
            longestGap = Math.Max(longestGap, now - lastTick);
        }

        lastTick = now;
        nint front = GetForegroundWindow();
        if (front != lastForeground)
        {
            lastForeground = front;
            var name = new char[128];
            int length = GetClassName(front, name, name.Length);
            Log($"in front: {new string(name, 0, length)}");
        }

        if (mode == "W2t" && pressed is not null && !dragging)
        {
            if ((GetAsyncKeyState(1) & 0x8000) == 0)
            {
                pressed = null;
            }
            else if (GetCursorPos(out var at) && (Math.Abs(at.X - pressedAt.X) > 8 || Math.Abs(at.Y - pressedAt.Y) > 8))
            {
                pressed = null;
                StartOwn(pressedPoint!);
            }
        }

        if (hide && dragging && (GetAsyncKeyState(1) & 0x8000) == 0)
        {
            if (upSince == 0)
            {
                upSince = now;
            }
            else if (upSince > 0 && now - upSince > 150)
            {
                // As the panel goes: off the screen, hidden so that Windows hands the front on, shown again out of sight.
                upSince = -1;
                window!.AppWindow.Move(new PointInt32(-32000, -32000));
                window.AppWindow.Hide();
                window.AppWindow.Show(activateWindow: false);
                Log("window gone while the drop is at work");
            }
        }

        if (esc && dragging && (GetAsyncKeyState(0x1B) & 0x8000) != 0)
        {
            Log("Esc seen");
            operation?.Cancel();
        }
    }

    /// <summary>A point in pixels.</summary>
    private struct POINT
    {
        /// <summary>From the left.</summary>
        public int X;

        /// <summary>From the top.</summary>
        public int Y;
    }

    /// <summary>Client to screen coordinates.</summary>
    /// <param name="window">The window.</param>
    /// <param name="point">The point, changed in place.</param>
    /// <returns>Success.</returns>
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref POINT point);

    /// <summary>What Windows calls before it activates a window or moves the focus.</summary>
    /// <param name="code">What is about to happen.</param>
    /// <param name="wide">The window.</param>
    /// <param name="small">More about it.</param>
    /// <returns>0 to allow it.</returns>
    private delegate nint HookProcedure(int code, nint wide, nint small);

    /// <summary>Installs a hook on a thread.</summary>
    /// <param name="kind">5: activation and focus.</param>
    /// <param name="procedure">What Windows calls.</param>
    /// <param name="module">0.</param>
    /// <param name="thread">The thread.</param>
    /// <returns>The hook.</returns>
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern nint SetWindowsHookEx(int kind, HookProcedure procedure, nint module, uint thread);

    /// <summary>Asks the next hook.</summary>
    /// <param name="hook">0.</param>
    /// <param name="code">What is about to happen.</param>
    /// <param name="wide">The window.</param>
    /// <param name="small">More about it.</param>
    /// <returns>Its answer.</returns>
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wide, nint small);

    /// <summary>This thread.</summary>
    /// <returns>Its id.</returns>
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Who called whom.</summary>
    /// <param name="skip">Frames to leave out.</param>
    /// <param name="count">The room.</param>
    /// <param name="frames">Receives the return addresses.</param>
    /// <param name="hash">0.</param>
    /// <returns>How many.</returns>
    [DllImport("kernel32.dll")]
    private static extern ushort RtlCaptureStackBackTrace(int skip, int count, [Out] nint[] frames, nint hash);

    /// <summary>The module an address lies in.</summary>
    /// <param name="flags">6: by address, without holding it.</param>
    /// <param name="address">The address.</param>
    /// <param name="module">Receives the module.</param>
    /// <returns>Whether it lies in one.</returns>
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleExW")]
    private static extern bool GetModuleHandleEx(uint flags, nint address, out nint module);

    /// <summary>A module's file.</summary>
    /// <param name="module">The module.</param>
    /// <param name="path">Receives the path.</param>
    /// <param name="length">The room.</param>
    /// <returns>Its length.</returns>
    [DllImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileName(nint module, [Out] char[] path, int length);

    /// <summary>Where the pointer is.</summary>
    /// <param name="point">Receives it, in pixels of the screen.</param>
    /// <returns>Success.</returns>
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    /// <summary>Reads a window's style.</summary>
    /// <param name="window">The window.</param>
    /// <param name="index">Which.</param>
    /// <returns>The style.</returns>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);

    /// <summary>Changes a window's style.</summary>
    /// <param name="window">The window.</param>
    /// <param name="index">Which.</param>
    /// <param name="value">The style.</param>
    /// <returns>The old one.</returns>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    /// <summary>Whether Windows gives this process the mouse as pointer messages.</summary>
    /// <returns><see langword="true"/> when it does: a loop that waits for mouse messages, such as DoDragDrop's, then sees none.</returns>
    [DllImport("user32.dll")]
    private static extern bool IsMouseInPointerEnabled();

    /// <summary>The window in front.</summary>
    /// <returns>Its handle.</returns>
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    /// <summary>A window's class.</summary>
    /// <param name="window">The window.</param>
    /// <param name="name">Receives it.</param>
    /// <param name="length">The room.</param>
    /// <returns>Its length.</returns>
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, [Out] char[] name, int length);

    /// <summary>A key's or button's state now.</summary>
    /// <param name="key">The virtual key.</param>
    /// <returns>The high bit is set while it is down.</returns>
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
