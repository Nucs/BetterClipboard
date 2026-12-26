// The real panel in the hand's hand: cards of a test copy of BetterClipboard, dragged to the lab's places (CLAUDE.md §2.95).
//
//   hand panel [--exe C:\bc\BetterClipboard.exe] [--fresh] [--settings "KeepPanelOpen=true,LeaveFocusInApp=false"]
//              --rows text,file,text+two --places notepad,run [--say FILE] [--out FOLDER] [--pictures] [--more]
//              [--esc] [--via X,Y] [--rest MS] [--stay MS] [--steps N] [--on PX] [--shift PX] [--type MS] [--hold ctrl|shift|alt] [--hotkey MS]
//              [--frames] [--cover] [--beside] [--watch] [--trim] [--trace] [--click]
//              [--limit SECONDS] [--before Words_of_the_places] [--words Words_of_the_card]
//
//   --fresh     a new history: the texts, files and the picture of the rows are copied one after the other, and the copy records them
//   --settings  written before the start; the copy is started again for them
//   a row "text+two" selects both cards with Ctrl and drags the first
//   --frames    pictures of the panel getting out of the way, one after the other, with the time and how much of it shows
//   --steps     how fast the hand is: 14 steps of 9 ms are calm, 3 a throw
//   --on        the hand does not stop where it lets go, but goes on for so many pixels, as one that throws does
//   --shift     lets go so many pixels right (or, below zero, left) of the usual spot
//   --type      types an "x" so long after the release, as somebody does who drops a word and writes on
//   --hold      this key is down from before the release until 350 ms after it; an "x" typed then shows whether it is stuck
//   --hotkey    presses the panel's shortcut so long after the release: while a slow program still works on the drop, the panel has to come back
//   --watch     the pointer's shape in the first 200 ms after the release
//   --beside    the panel stands at the left edge and covers no place; for the setting Placement='NearCursor'
//   --click     no drag: the card is clicked, and pasted at the caret as every day
//   --trace     what the field holds, which window has the keyboard, and who has the clipboard open, at every change in the first 600 ms after the release
//   --trim      the program under the cards has no memory in use when they are let go, as after a long rest: it is slow to do what the click asks
//   --cover     a small window lies over the very spot, and the hand comes to it by way of the uncovered part of the field: nothing may be pasted
//
// The copy runs beside nothing else on this desktop, with a data folder of its own and the shortcut Alt+Win+V. A card that has to go to
// a place the panel covers takes the way a person takes: out beside the panel, a rest until it is gone, and back.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using Clipboard = System.Windows.Forms.Clipboard;
using DataFormats = System.Windows.Forms.DataFormats;
using DataObject = System.Windows.Forms.DataObject;

namespace DropHand;

/// <summary>A test copy of BetterClipboard and its panel, as the user's hand and eye have them.</summary>
internal sealed class Panel
{
    /// <summary>The copy's own data folder.</summary>
    private const string Data = @"C:\bcdata";

    /// <summary>The copy's program.</summary>
    private readonly string exe;

    /// <summary>The panel's window, once it was found.</summary>
    private IntPtr window;

    /// <summary>What a row's card is called by, and what is copied for it.</summary>
    private static readonly Dictionary<string, string> Words = new()
    {
        ["text"] = "[text]",
        ["two"] = "[two]",
        ["rich"] = "[rich]",
        ["link"] = "https://example.com/BC-TEST",
        ["path"] = Places.Folder,
        ["file"] = "BC-TEST-1.txt",
        ["files"] = "BC-TEST-2.txt",
    };

    /// <summary>Takes the copy.</summary>
    /// <param name="exe">Its program.</param>
    private Panel(string exe) => this.exe = exe;

    /// <summary>Takes every row to every place.</summary>
    /// <param name="options">The command line.</param>
    public static void Run(Options options)
    {
        string folder = options.Get("--out", @"C:\lab\out");
        Directory.CreateDirectory(folder);
        string file = options.Get("--say", @"C:\lab\panel.txt");
        void Say(string line) => File.AppendAllText(file, line + Environment.NewLine);

        // As in the scan: a program that does not answer must not hold up everything after it.
        var limit = TimeSpan.FromSeconds(int.Parse(options.Get("--limit", "55"), CultureInfo.InvariantCulture));
        new Thread(() =>
        {
            Thread.Sleep(limit + TimeSpan.FromSeconds(8));
            Hand.Release();
            Say("# done: stopped by the limit, a program did not answer");
            Environment.Exit(3);
        }) { IsBackground = true }.Start();

        if (options.Has("--words"))
        {
            Words["text"] = options.Get("--words", string.Empty).Replace('_', ' ');
        }

        var watch = Stopwatch.StartNew();
        var panel = new Panel(options.Get("--exe", @"C:\bc\BetterClipboard.exe"));
        panel.Start(options, Say);
        Say($"# ready after {watch.ElapsedMilliseconds} ms");
        Win.MinimizeAll();
        foreach (string name in options.Get("--places", "notepad").Split(','))
        {
            Place place;
            try
            {
                place = Places.Open(name);
            }
            catch (Exception ex)
            {
                Say($"{name,-12} | could not be opened: {ex.GetType().Name} {ex.Message}");
                continue;
            }

            foreach (string row in options.Get("--rows", "text").Split(','))
            {
                if (watch.Elapsed > limit)
                {
                    Say($"{name,-12} | {row,-9} | not reached in time");
                    continue;
                }

                try
                {
                    Say(panel.One(place, row, folder, options));
                }
                catch (Exception ex)
                {
                    Hand.Release();
                    Say($"{name,-12} | {row,-9} | FAILED {ex.GetType().Name}: {ex.Message} | {string.Join(" / ", panel.LogSince(0).Skip(Math.Max(0, panel.LogSince(0).Count - 3)))}");
                }

                panel.Close();
            }

            place.Close();
        }

        Say($"# done in {watch.ElapsedMilliseconds / 1000.0:0.0} s");
    }

    /// <summary>Starts the copy, anew when its settings change, and fills a new history.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="say">Writes a line of the result.</param>
    private void Start(Options options, Action<string> say)
    {
        bool fresh = options.Has("--fresh");
        bool runs = Process.GetProcessesByName("BetterClipboard").Length > 0;
        if (fresh || options.Has("--settings") || !runs)
        {
            foreach (var old in Process.GetProcessesByName("BetterClipboard"))
            {
                Command("--exit");
                old.WaitForExit(15_000);
                if (!old.HasExited)
                {
                    old.Kill();
                    old.WaitForExit(3_000);
                }
            }

            if (fresh && Directory.Exists(Data))
            {
                Directory.Delete(Data, recursive: true);
            }

            Directory.CreateDirectory(Data);
            WriteSettings(options.Get("--settings", string.Empty));
            Command("--background");
            Program.Wait(() => LogSince(0).Any(line => line.Contains("Warm-up") || line.Contains("warmed up") || line.Contains("Panel prepared")), 8_000);
            window = IntPtr.Zero;
            Program.Wait(() => Find() != IntPtr.Zero, 20_000);
            Thread.Sleep(1500);
        }

        if (fresh)
        {
            // On a thread that ends: whoever copied last is told when the next one copies, and this program, which hardly ever looks at
            // its messages, would hold up every paste for five seconds.
            var copier = new Thread(Fill);
            copier.SetApartmentState(ApartmentState.STA);
            copier.Start();
            copier.Join();
            say("# history filled");
        }
    }

    /// <summary>Writes the copy's settings: what keeps questions and other programs' tabs away, and what the command line asks for.</summary>
    /// <param name="wanted">"Name=value,Name=value"; values as they stand in JSON.</param>
    private static void WriteSettings(string wanted)
    {
        var settings = new Dictionary<string, string>
        {
            ["LanguageChosen"] = "true",
            ["InterfaceLanguage"] = "\"en\"",
            ["OpenHotkey"] = "\"Alt+Win+V\"",
            ["UseKeyboardHookFallback"] = "false",
            ["ImportWindowsHistoryOnStartup"] = "false",
            ["CheckForUpdates"] = "false",
            ["KeepOpenTipDismissed"] = "true",
            ["RecordRunHistory"] = "false",
            ["ShowPowerShellTab"] = "false",
            ["ShowCmdTab"] = "false",
            ["FlyoutHeight"] = "760",
        };
        foreach (string pair in wanted.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            settings[pair.Substring(0, pair.IndexOf('='))] = pair.Substring(pair.IndexOf('=') + 1).Replace('\'', '"');
        }

        File.WriteAllText(Path.Combine(Data, "settings.json"), "{" + string.Join(",", settings.Select(pair => $"\"{pair.Key}\":{pair.Value}")) + "}");
    }

    /// <summary>Copies what the rows stand for, one after the other.</summary>
    private void Fill()
    {
        Directory.CreateDirectory(Places.Folder);
        string files = @"C:\lab\BC-TEST-files";
        Directory.CreateDirectory(files);
        for (int number = 1; number <= 3; number++)
        {
            File.WriteAllText(Path.Combine(files, $"BC-TEST-{number}.txt"), $"BC-TEST {number}");
        }

        Copy(() => Clipboard.SetFileDropList(new StringCollection { Path.Combine(files, "BC-TEST-2.txt"), Path.Combine(files, "BC-TEST-3.txt") }));
        Copy(() => Clipboard.SetFileDropList(new StringCollection { Path.Combine(files, "BC-TEST-1.txt") }));
        Copy(() => Clipboard.SetText(Words["path"]));
        Copy(() => Clipboard.SetText(Words["link"]));
        Copy(() =>
        {
            var both = new DataObject();
            both.SetData(DataFormats.UnicodeText, "[rich]");
            both.SetData(DataFormats.Rtf, @"{\rtf1\ansi{\b [rich]}}");
            Clipboard.SetDataObject(both, true);
        });
        using (var picture = new System.Drawing.Bitmap(200, 120))
        {
            using (var graphics = System.Drawing.Graphics.FromImage(picture))
            {
                graphics.Clear(System.Drawing.Color.SteelBlue);
                graphics.DrawString("BC-TEST", System.Drawing.SystemFonts.CaptionFont, System.Drawing.Brushes.White, 10, 10);
            }

            Copy(() => Clipboard.SetImage(picture));
        }

        Copy(() => Clipboard.SetText(Words["two"]));
        Copy(() => Clipboard.SetText(Words["text"]));
        Thread.Sleep(600);
    }

    /// <summary>One copy, and the time the copy of BetterClipboard needs to record it.</summary>
    /// <param name="copy">Puts it on the clipboard.</param>
    private static void Copy(Action copy)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                copy();
                break;
            }
            catch (ExternalException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }

        Thread.Sleep(450);
    }

    /// <summary>One row to one place.</summary>
    /// <param name="place">The place.</param>
    /// <param name="row">The row's name, or several joined with "+".</param>
    /// <param name="folder">Where pictures go.</param>
    /// <param name="options">The command line.</param>
    /// <returns>The line about it.</returns>
    private string One(Place place, string row, string folder, Options options)
    {
        var to = place.Prepare();
        to.X += int.Parse(options.Get("--shift", "0"), CultureInfo.InvariantCulture);
        if (options.Has("--beside"))
        {
            // With the panel next to the mouse, it stands at the left edge, and nothing on the right is covered.
            Hand.Move(4, 300);
            Thread.Sleep(60);
        }

        Open();
        if (place.Name == "group")
        {
            // Closed at every opening of the panel.
            Hand.Tap(0x47, 0x11);
            Thread.Sleep(600);
        }

        string[] names = row.Split('+');
        if (names.Length > 1)
        {
            foreach (string name in names)
            {
                var card = Card(name);
                Win.keybd_event(0x11, 0, 0, IntPtr.Zero);
                Hand.Click(card.X, card.Y);
                Win.keybd_event(0x11, 0, 2, IntPtr.Zero);
                Thread.Sleep(120);
            }
        }

        var from = Card(names[0]);
        Win.GetWindowRect(window, out var stands);
        if (place.Name == "group")
        {
            to = (stands.Left + 30, stands.Top + 107);
        }

        bool covered = place.Name != "group" && to.X > stands.Left - 40 && to.X < stands.Right + 40 && to.Y > stands.Top - 40 && to.Y < stands.Bottom + 40;
        (int X, int Y)? via = options.Has("--via") ? Point(options.Get("--via", "0,0"))
            : covered ? (stands.Left > 90 ? stands.Left - 70 : stands.Right + 70, from.Y) : null;
        using var cover = options.Has("--cover") ? new Cover(to) : null;
        if (cover is not null)
        {
            via = (to.X + 160, to.Y);
        }

        byte key = options.Get("--hold", string.Empty) switch { "ctrl" => 0x11, "shift" => 0x10, "alt" => 0x12, _ => 0 };
        int seen = LogSince(0).Count;
        int rest = int.Parse(options.Get("--rest", "650"), CultureInfo.InvariantCulture);
        string during = string.Empty;
        List<(long At, string State, System.Drawing.Bitmap Picture)>? frames = null;
        if (options.Has("--click"))
        {
            Hand.Click(from.X, from.Y);
            var clicked = Stopwatch.StartNew();
            string story = options.Has("--trace") ? Trace(clicked, place) : string.Empty;
            Program.Wait(() => LogSince(seen).Any(line => line.Contains("Pasted into") || line.Contains("Pasted ")), 3_000);
            Thread.Sleep(400);
            string held = place.Read();
            return $"{place.Name,-12} | {row,-9} | {"click",-8} | {place.Judge(row, held),-10} | {Short(held),-44} | {Regex.Match(string.Join(" ", LogSince(seen)), @"(\d+) ms after").Groups[1].Value,4} ms |{story}";
        }

        Hand.Drag(from, to, () =>
        {
            during = State();
            if (options.Has("--pictures"))
            {
                Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-during.png"));
            }

            if (options.Has("--esc"))
            {
                Hand.Tap(0x1B);
                Thread.Sleep(250);
            }

            if (key != 0)
            {
                Win.keybd_event(key, 0, 0, IntPtr.Zero);
                Thread.Sleep(60);
            }

            if (options.Has("--trim"))
            {
                Win.Trim(place.Owner);
            }
        }, via, rest, int.Parse(options.Get("--stay", "220"), CultureInfo.InvariantCulture),
            options.Has("--frames") ? () => frames = Frames() : null, int.Parse(options.Get("--steps", "14"), CultureInfo.InvariantCulture));
        var released = Stopwatch.StartNew();
        if (options.Has("--on"))
        {
            int way = int.Parse(options.Get("--on", "120"), CultureInfo.InvariantCulture);
            for (int step = 1; step <= 4; step++)
            {
                Hand.Move(to.X + (way * step / 4), to.Y + (way * step / 8));
                Thread.Sleep(5);
            }
        }

        if (key != 0)
        {
            Thread.Sleep(Math.Max(0, 350 - (int)released.ElapsedMilliseconds));
            Win.keybd_event(key, 0, 2, IntPtr.Zero);
            Thread.Sleep(80);
            Hand.Tap(0x58);
        }

        if (options.Has("--type"))
        {
            int wait = int.Parse(options.Get("--type", "100"), CultureInfo.InvariantCulture) - (int)released.ElapsedMilliseconds;
            Thread.Sleep(Math.Max(0, wait));
            Hand.Tap(0x58);
        }

        string summoned = string.Empty;
        if (options.Has("--hotkey"))
        {
            Thread.Sleep(Math.Max(0, int.Parse(options.Get("--hotkey", "300"), CultureInfo.InvariantCulture) - (int)released.ElapsedMilliseconds));
            string before = State();
            Shortcut();
            Thread.Sleep(250);
            summoned = $"{Environment.NewLine}      the shortcut: before {before}, 250 ms later {State()}";
        }

        string shapes = options.Has("--watch") ? Shapes(released) : options.Has("--trace") ? Trace(released, place) : string.Empty;
        bool over = Program.Wait(() => LogSince(seen).Any(line => line.Contains("Card drag over: ")), 5_000);
        string end = Regex.Match(LogSince(seen).LastOrDefault(line => line.Contains("Card drag over: ")) ?? string.Empty, @"Card drag over: (\w+)").Groups[1].Value;
        if (end == "Paste")
        {
            Program.Wait(() => LogSince(seen).Any(line => Regex.IsMatch(line, "Pasted \\d|No card was|Copied \\d|failed|Not pasted")), 5_000);
        }

        long took = released.ElapsedMilliseconds;
        Thread.Sleep(300);
        if (options.Has("--pictures"))
        {
            // Before it is read: some places are put back by that.
            Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-pasted.png"));
        }

        string after = place.Read();
        if (options.Has("--pictures"))
        {
            Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-after.png"));
        }

        string leaving = string.Empty;
        for (int index = 0; index < (frames?.Count ?? 0); index++)
        {
            leaving += $"{Environment.NewLine}      frame {index:00} at {frames![index].At} ms: {frames[index].State}";
            frames[index].Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-frame{index:00}.png"), System.Drawing.Imaging.ImageFormat.Png);
            frames[index].Picture.Dispose();
        }

        var lines = LogSince(seen);
        string sent = Regex.Match(string.Join("\n", lines), @"sent (\d+) ms after the drop").Groups[1].Value;
        string more = options.Has("--more") ? Environment.NewLine + string.Join(Environment.NewLine, lines.Select(line => "      " + line)) : string.Empty;
        return $"{place.Name,-12} | {row,-9} | {(over ? end : "NO END"),-8} | {place.Judge(row, after),-10} | {Short(after),-44} | {(sent.Length > 0 ? sent + " ms" : "-"),-7} | {(covered ? "covered" : "free"),-7} | during {during} | after {State()} | front {Win.Class(Win.GetForegroundWindow())}{summoned}{leaving}{(shapes.Length > 0 ? Environment.NewLine + "      pointer:" + shapes : string.Empty)}{more}";
    }

    /// <summary>What a field, the keyboard and the clipboard do, at every change in the first 600 ms after the release.</summary>
    /// <param name="released">Runs since the release.</param>
    /// <param name="place">The place, one whose field can be read.</param>
    /// <returns>The changes.</returns>
    private static string Trace(Stopwatch released, Place place)
    {
        var seen = new List<string>();
        var turn = new object();
        void Follow(string name, Func<string> read, int pause)
        {
            string last = "?";
            while (released.ElapsedMilliseconds < 600)
            {
                string now;
                try
                {
                    now = read();
                }
                catch (Exception ex)
                {
                    now = ex.GetType().Name;
                }

                if (now != last)
                {
                    lock (turn)
                    {
                        seen.Add($"[{released.ElapsedMilliseconds,3} {name} {now}]");
                    }

                    last = now;
                }

                Thread.Sleep(pause);
            }
        }

        // The window that has the clipboard open is gone again within a millisecond or two, so that look never rests.
        var watchers = new[]
        {
            new Thread(() => Follow("field", () => $"\"{place.Holds()}\"", 1)),
            new Thread(() => Follow("keys", Win.KeyboardClass, 1)),
            new Thread(() => Follow("clipboard", Win.ClipboardHolder, 0)) { Priority = ThreadPriority.AboveNormal },
        };
        foreach (var watcher in watchers)
        {
            watcher.IsBackground = true;
            watcher.Start();
        }

        foreach (var watcher in watchers)
        {
            watcher.Join();
        }

        return $"{Environment.NewLine}      {string.Join(" ", seen)}";
    }

    /// <summary>Watches the pointer's shape right after the release, and what lies under it: every change with its time.</summary>
    /// <param name="released">The time since the release.</param>
    /// <returns>The changes.</returns>
    private static string Shapes(Stopwatch released)
    {
        string all = string.Empty, last = string.Empty;
        while (released.ElapsedMilliseconds < 200)
        {
            Win.GetCursorPos(out var at);
            string now = $"{Picture.Pointer()} over {Win.Class(Win.WindowFromPoint(at))} at {at.X},{at.Y}";
            if (now != last)
            {
                all += $" [{released.Elapsed.TotalMilliseconds:0} ms {now}]";
                last = now;
            }

            Thread.Sleep(1);
        }

        return all;
    }

    /// <summary>A small window in front of everything, over a place, that never takes the keyboard.</summary>
    private sealed class Cover : IDisposable
    {
        /// <summary>The window; it lives on a thread of its own, so that it is drawn while the hand moves.</summary>
        private Quiet? form;

        /// <summary>A window that is shown without taking the keyboard: the panel would go if it did.</summary>
        private sealed class Quiet : System.Windows.Forms.Form
        {
            /// <inheritdoc/>
            protected override bool ShowWithoutActivation => true;

            /// <inheritdoc/>
            protected override System.Windows.Forms.CreateParams CreateParams
            {
                get
                {
                    // WS_EX_TOPMOST, WS_EX_TOOLWINDOW and WS_EX_NOACTIVATE.
                    var made = base.CreateParams;
                    made.ExStyle |= 0x08000088;
                    return made;
                }
            }
        }

        /// <summary>Shows it.</summary>
        /// <param name="at">The middle of what it covers.</param>
        public Cover((int X, int Y) at)
        {
            using var shown = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                form = new Quiet
                {
                    Text = "BC-TEST cover", FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, BackColor = System.Drawing.Color.Orange, ShowInTaskbar = false,
                    StartPosition = System.Windows.Forms.FormStartPosition.Manual, Bounds = new System.Drawing.Rectangle(at.X - 40, at.Y - 20, 80, 40),
                };
                form.Shown += (_, _) => shown.Set();
                form.HandleCreated += (_, _) => Win.SetWindowPos(form.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
                System.Windows.Forms.Application.Run(form);
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            shown.Wait(3_000);
            Win.SetWindowPos(form!.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        }

        /// <summary>Closes it.</summary>
        public void Dispose() => form?.BeginInvoke(new Action(form.Close));
    }

    /// <summary>Watches the panel getting out of the way: pictures as fast as they can be taken, saved once the drag is over.</summary>
    /// <returns>When each was taken, what the panel's window was right before, and the picture.</returns>
    private List<(long At, string State, System.Drawing.Bitmap Picture)> Frames()
    {
        var frames = new List<(long, string, System.Drawing.Bitmap)>();
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 750 && frames.Count < 30)
        {
            long at = watch.ElapsedMilliseconds;
            string state = State();
            var picture = new System.Drawing.Bitmap(Win.GetSystemMetrics(0), Win.GetSystemMetrics(1), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var graphics = System.Drawing.Graphics.FromImage(picture))
            {
                graphics.CopyFromScreen(0, 0, 0, 0, picture.Size);
            }

            frames.Add((at, state, picture));
        }

        return frames;
    }

    /// <summary>What the panel's window is right now: on the screen or not, how much of it shows, whether it lets the mouse through; and whether the sign stands.</summary>
    /// <returns>A few words.</returns>
    private string State()
    {
        long style = Win.GetWindowLongPtr(window, -20).ToInt64();
        bool through = (style & 0x20) != 0 && (style & 0x80000) != 0;
        string alpha = (style & 0x80000) != 0 && GetLayeredWindowAttributes(window, out _, out byte shows, out _) ? shows.ToString(CultureInfo.InvariantCulture) : "whole";
        bool sign = Win.Find((kind, _) => kind == "BetterClipboard.DropSign") != IntPtr.Zero;
        return $"{(IsCloaked() ? "away" : "shown")}/{alpha}/{(through ? "through" : "solid")}{(sign ? "/SIGN" : string.Empty)}";
    }

    /// <summary>Opens the panel with its shortcut and waits until it is on the screen.</summary>
    /// <exception cref="TimeoutException">It did not come.</exception>
    private void Open()
    {
        if (Find() == IntPtr.Zero)
        {
            throw new TimeoutException("no panel window");
        }

        Shortcut();
        if (!Program.Wait(() => !IsCloaked(), 4_000))
        {
            throw new TimeoutException("the panel did not open");
        }

        Thread.Sleep(250);
    }

    /// <summary>Takes the panel off the screen when a case left it there.</summary>
    private void Close()
    {
        for (int attempt = 0; attempt < 3 && !IsCloaked(); attempt++)
        {
            // The shortcut closes also a pinned one, once it is in front: the first press brings it there.
            Shortcut();
            Program.Wait(IsCloaked, 700);
        }
    }

    /// <summary>Presses the panel's shortcut, Alt+Win+V.</summary>
    private static void Shortcut()
    {
        Win.keybd_event(0x5B, 0, 0, IntPtr.Zero);
        Win.keybd_event(0x12, 0, 0, IntPtr.Zero);
        Hand.Tap(0x56);
        Win.keybd_event(0x12, 0, 2, IntPtr.Zero);
        Win.keybd_event(0x5B, 0, 2, IntPtr.Zero);
    }

    /// <summary>Where a row's card is in the panel: a third from its left, where words are and no button.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The place, in pixels of the screen.</returns>
    /// <exception cref="InvalidOperationException">The panel has no such card.</exception>
    private (int X, int Y) Card(string row)
    {
        System.Windows.Rect found = System.Windows.Rect.Empty;
        string seen = string.Empty;
        Program.Wait(() =>
        {
            var items = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()
                .Where(item => !item.Current.IsOffscreen && item.Current.BoundingRectangle.Width > 150).ToList();
            seen = string.Join("; ", items.Select(item => item.Current.Name));
            foreach (var item in items)
            {
                string name = item.Current.Name + " " + string.Join(" ", item.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(part => part.Current.Name));
                if (Words.TryGetValue(row, out string word) ? name.Contains(word) : Regex.IsMatch(name, @"200 ?[×x] ?120"))
                {
                    found = item.Current.BoundingRectangle;
                    return true;
                }
            }

            return false;
        }, 3_000);
        return found.IsEmpty ? throw new InvalidOperationException($"no card '{row}' among: {seen}") : ((int)(found.Left + (found.Width / 3)), (int)(found.Top + (found.Height / 2)));
    }

    /// <summary>The panel's window, found by its program and its size: the copy's other windows are small or never shown.</summary>
    /// <returns>It, or zero.</returns>
    private IntPtr Find()
    {
        if (window == IntPtr.Zero)
        {
            var ids = new HashSet<uint>(Process.GetProcessesByName("BetterClipboard").Select(process => (uint)process.Id));
            Win.EnumWindows((next, _) =>
            {
                Win.GetWindowThreadProcessId(next, out uint id);
                if (ids.Contains(id) && Win.Class(next) == "WinUIDesktopWin32WindowClass" && Win.IsWindowVisible(next) && Win.GetWindowRect(next, out var area) && area.Right - area.Left > 250)
                {
                    window = next;
                    return false;
                }

                return true;
            }, IntPtr.Zero);
        }

        return window;
    }

    /// <summary>Whether the panel is kept off the screen.</summary>
    /// <returns>Whether it is.</returns>
    private bool IsCloaked() => DwmGetWindowAttribute(window, 14, out int cloaked, 4) != 0 || cloaked != 0;

    /// <summary>Starts the copy's program with an order, in its own data folder.</summary>
    /// <param name="order">The order.</param>
    private void Command(string order)
    {
        var start = new ProcessStartInfo(exe, order) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        start.EnvironmentVariables["BETTERCLIPBOARD_DATA_DIR"] = Data;
        Process.Start(start)?.Dispose();
    }

    /// <summary>The copy's log from a line on.</summary>
    /// <param name="line">How many lines to leave out.</param>
    /// <returns>The rest.</returns>
    private List<string> LogSince(int line)
    {
        string? newest = Directory.Exists(Path.Combine(Data, "logs")) ? Directory.GetFiles(Path.Combine(Data, "logs"), "betterclipboard-*.log").OrderBy(name => name).LastOrDefault() : null;
        return newest is null ? new List<string>() : Program.ReadLog(newest).Skip(line).ToList();
    }

    /// <summary>Reads a place on the screen.</summary>
    /// <param name="text">"X,Y".</param>
    /// <returns>It.</returns>
    private static (int X, int Y) Point(string text) => (int.Parse(text.Split(',')[0]), int.Parse(text.Split(',')[1]));

    /// <summary>A text on one line, not too long.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Its beginning.</returns>
    private static string Short(string text)
    {
        text = text.Replace("\r", "\\r").Replace("\n", "\\n");
        return text.Length > 70 ? text.Substring(0, 70) + "…" : text;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);
}
