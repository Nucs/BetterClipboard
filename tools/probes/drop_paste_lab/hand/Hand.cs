// ─────────────────────────────────────────────────────────────────────────────────────────────────────
// The hand of the drop-paste lab (CLAUDE.md §2.95): a real mouse that takes rows of the lab, or cards of BetterClipboard's panel, to
// exact places in other programs, and tells what arrived there.
//
//   hand scan --from LAB.exe --rows text,file --places notepad,run [--lab "--aside cloak"] [--out FOLDER] [--pictures] [--esc]
//             [--via X,Y]                        by way of this place: out of the window, then back to what lies behind it
//             [--say FILE] [--limit SECONDS]     every line also into FILE at once; ends after 55 s, or as many as asked for
//   hand targets                     the WinForms and WPF windows some places lie in (started by scan itself)
//   hand what --places a,b [--say FILE]  what lies at each place, and what it says of itself (What.cs); no drag
//   hand panel …                     the same places with cards of a real BetterClipboard (Panel.cs)
//   hand clicks …                    where a program's own click lands while the hand moves the mouse (Clicks.cs)
//   hand animate on|off              Windows' own animations, which a test desktop has off
//   hand scale 100|125|150|175       the scale of the main screen, at once
//
// Every text place begins as "alpha beta gamma" with its text cursor at the very start, and the drop goes to the left edge of
// the b of beta: what arrives at the pointer is "alpha [text]beta gamma", what arrives at the text cursor is "[text]alpha beta gamma".
// One line per case: place, row, how the drag ended, what the place holds afterwards, a verdict.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace DropHand;

/// <summary>Entry point and the scan itself.</summary>
internal static class Program
{
    /// <summary>What every text place holds before a drop. Other words, for pictures that people look at, come with <c>--before</c>; the windows started from here hear of them, too.</summary>
    internal static readonly string Before = Environment.GetEnvironmentVariable("BC_LAB_BEFORE") ?? "alpha beta gamma";

    /// <summary>The character the drop goes to.</summary>
    internal const int At = 6;

    /// <summary>Runs one of the modes.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>0, or 2 outside a disposable desktop.</returns>
    [STAThread]
    private static int Main(string[] args)
    {
        if (!Directory.Exists(@"C:\ProgramData\claude-desktop"))
        {
            Console.Error.WriteLine("Not a claude-desktops desktop: this moves the mouse and types.");
            return 2;
        }

        // A failure outside a case goes where the results go: a windowed program has nowhere else to say it.
        AppDomain.CurrentDomain.UnhandledException += (_, failure) =>
        {
            File.AppendAllText(new Options(args).Get("--say", @"C:\lab\hand-failed.txt"), $"# done: FAILED {failure.ExceptionObject}{Environment.NewLine}");
            Environment.Exit(4);
        };
        if (new Options(args).Has("--before"))
        {
            // Before anything reads the words. A space cannot be written in the command line that starts this.
            Environment.SetEnvironmentVariable("BC_LAB_BEFORE", new Options(args).Get("--before", string.Empty).Replace('_', ' '));
        }

        return Go(args);
    }

    /// <summary>Runs the mode; apart, so that the words are read only after <c>--before</c> has set them.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>As <see cref="Main"/>.</returns>
    private static int Go(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "targets":
                Targets.Run(args.Contains("--unaware"));
                return 0;
            case "what":
                Ask(new Options(args));
                return 0;
            case "scan":
                Scan(new Options(args));
                return 0;
            case "panel":
                Panel.Run(new Options(args));
                return 0;
            case "scale":
                // SPI_SETLOGICALDPIOVERRIDE, which Windows' own Settings use: steps from the recommended scale, here 100 %, 125 %, 150 %, 175 %.
                Win.SystemParametersInfo(0x009F, (uint)((int.Parse(args[1], CultureInfo.InvariantCulture) - 100) / 25), IntPtr.Zero, 1);
                return 0;
            case "clicks":
                Clicks.Run(new Options(args));
                return 0;
            case "move":
                Clicks.Move(args[1], int.Parse(args[2], CultureInfo.InvariantCulture));
                return 0;
            case "animate":
                // SPI_SETCLIENTAREAANIMATION, for this user and at once.
                Win.SystemParametersInfo(0x1043, 0, new IntPtr(args.Contains("on") ? 1 : 0), 3);
                return 0;
            default:
                Console.Error.WriteLine("scan | panel | what | targets | clicks");
                return 2;
        }
    }

    /// <summary>Asks every place what it is.</summary>
    /// <param name="options">The command line.</param>
    private static void Ask(Options options)
    {
        string file = options.Get("--say", @"C:\lab\what.txt");
        Win.MinimizeAll();
        foreach (string name in options.Get("--places", "notepad").Split(','))
        {
            string line;
            try
            {
                var place = Places.Open(name);
                var at = place.Prepare();
                Hand.Move(at.X, at.Y);
                Thread.Sleep(120);
                line = $"{What.Is(at)} | pointer {Picture.Pointer()}";
            }
            catch (Exception ex)
            {
                line = $"FAILED {ex.GetType().Name}: {ex.Message}";
            }

            File.AppendAllText(file, $"{name,-14} | {line}{Environment.NewLine}");
        }

        File.AppendAllText(file, "# done" + Environment.NewLine);
    }

    /// <summary>Takes every row to every place.</summary>
    /// <param name="options">The command line.</param>
    private static void Scan(Options options)
    {
        string folder = options.Get("--out", @"C:\lab\out");
        Directory.CreateDirectory(folder);
        string? file = options.Has("--say") ? options.Get("--say", string.Empty) : null;
        void Say(string line)
        {
            Console.WriteLine(line);
            if (file is not null)
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }

        // One program that does not answer must not hold up everything after it: the scan ends in time and names what it left out.
        var limit = TimeSpan.FromSeconds(int.Parse(options.Get("--limit", "55"), CultureInfo.InvariantCulture));
        var guard = new Thread(() =>
        {
            Thread.Sleep(limit + TimeSpan.FromSeconds(8));
            Hand.Release();
            Say("# done: stopped by the limit, a program did not answer");
            Environment.Exit(3);
        }) { IsBackground = true };
        guard.Start();

        // Everything else out of the way: a maximized window would take what is meant for another.
        Win.MinimizeAll();
        var watch = Stopwatch.StartNew();
        foreach (string way in options.Get("--lab", string.Empty).Split(';'))
        {
            With(way.Trim(), folder, options, watch, limit, Say);
        }

        Say($"# done in {watch.ElapsedMilliseconds / 1000.0:0.0} s");
    }

    /// <summary>Starts the lab in one way and takes every row to every place.</summary>
    /// <param name="way">The lab's options.</param>
    /// <param name="folder">Where the log and pictures go.</param>
    /// <param name="options">The hand's command line.</param>
    /// <param name="watch">The time since the scan began.</param>
    /// <param name="limit">When it has to end.</param>
    /// <param name="say">Writes a line of the result.</param>
    private static void With(string way, string folder, Options options, Stopwatch watch, TimeSpan limit, Action<string> say)
    {
        string log = Path.Combine(folder, "lab.log");
        File.Delete(log);
        foreach (var old in Process.GetProcessesByName("DropPasteLab"))
        {
            old.Kill();
            old.WaitForExit(3000);
        }

        using var lab = Process.Start(new ProcessStartInfo(options.Get("--from", @"C:\lab\DropPasteLab.exe"), $"--log \"{log}\" {way}") { UseShellExecute = false })!;
        var rows = new Dictionary<string, (int X, int Y)>();
        Wait(() => ReadLog(log).Any(line => line.EndsWith(" ready", StringComparison.Ordinal)), 30_000);
        foreach (string line in ReadLog(log))
        {
            if (Regex.Match(line, @" place (\w+) (-?\d+),(-?\d+)$") is { Success: true } hit)
            {
                rows[hit.Groups[1].Value] = (int.Parse(hit.Groups[2].Value), int.Parse(hit.Groups[3].Value));
            }
        }

        say($"# lab {way} rows {string.Join(",", rows.Keys)} after {watch.ElapsedMilliseconds} ms");
        foreach (string name in options.Get("--places", "notepad").Split(','))
        {
            if (watch.Elapsed > limit)
            {
                say($"{name,-14} | not reached in time");
                continue;
            }

            Place place;
            try
            {
                place = Places.Open(name);
            }
            catch (Exception ex)
            {
                say($"{name,-14} | could not be opened: {ex.GetType().Name} {ex.Message}");
                continue;
            }

            foreach (string row in options.Get("--rows", "text").Split(','))
            {
                try
                {
                    say(One(place, row, rows[row], log, folder, options));
                }
                catch (Exception ex)
                {
                    Hand.Release();
                    say($"{name,-14} | {row,-7} | FAILED {ex.GetType().Name}: {ex.Message}");
                }
            }

            place.Close();
        }

        lab.Kill();
        lab.WaitForExit(5000);
    }

    /// <summary>One row to one place.</summary>
    /// <param name="place">The place.</param>
    /// <param name="row">The row's name.</param>
    /// <param name="from">Where the row is.</param>
    /// <param name="log">The lab's log.</param>
    /// <param name="folder">Where pictures go.</param>
    /// <param name="options">The command line.</param>
    /// <returns>The line about it.</returns>
    private static string One(Place place, string row, (int X, int Y) from, string log, string folder, Options options)
    {
        var to = place.Prepare();
        int seen = ReadLog(log).Count;
        string keyboardBefore = Win.Describe(Win.GetForegroundWindow());
        Hand.Drag(from, to, () =>
        {
            if (options.Has("--pictures"))
            {
                Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-during.png"));
            }

            if (options.Has("--esc"))
            {
                Hand.Tap(0x1B);
                Thread.Sleep(150);
            }
        }, options.Has("--via") ? Point(options.Get("--via", "0,0")) : null);
        bool began = Wait(() => ReadLog(log).Skip(seen).Any(line => line.Contains(" ms begin ")), 400);
        bool ended = Wait(() => ReadLog(log).Skip(seen).Any(line => line.Contains(" ms back")), began ? 5_000 : 0);
        Thread.Sleep(150);
        var lines = ReadLog(log).Skip(seen).ToList();
        string end = lines.Select(line => Regex.Match(line, @"ms END \w+ (.*)$")).FirstOrDefault(match => match.Success)?.Groups[1].Value ?? (ended ? "no line" : began ? "NO END" : "never began");
        string after = place.Read();
        string verdict = place.Judge(row, after);
        if (options.Has("--pictures"))
        {
            Picture.Save(Path.Combine(folder, $"{place.Name}-{row}-after.png"));
        }

        string under = lines.Where(line => line.Contains(" ms under: ")).Select(line => line.Substring(line.IndexOf("under: ", StringComparison.Ordinal) + 7)).LastOrDefault(line => !line.Contains("DropPasteLab")) ?? "-";
        string pointer = string.Join(">", lines.Where(line => line.Contains(" ms pointer: ")).Select(line => line.Substring(line.IndexOf("pointer: ", StringComparison.Ordinal) + 9)));
        string more = options.Has("--more") ? Environment.NewLine + string.Join(Environment.NewLine, lines.Select(line => "      " + line)) : string.Empty;
        return $"{place.Name,-14} | {row,-7} | {end,-52} | {verdict,-10} | {Short(after),-46} | {under} | {pointer} | keyboard before: {keyboardBefore}{more}";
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
        return text.Length > 90 ? text.Substring(0, 90) + "…" : text;
    }

    /// <summary>The lab's log so far, read while the lab writes it.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its lines.</returns>
    internal static List<string> ReadLog(string path)
    {
        if (!File.Exists(path))
        {
            return new List<string>();
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>Waits for something to become true.</summary>
    /// <param name="condition">It.</param>
    /// <param name="milliseconds">The longest wait.</param>
    /// <returns>Whether it did.</returns>
    internal static bool Wait(Func<bool> condition, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds)
        {
            try
            {
                if (condition())
                {
                    return true;
                }
            }
            catch (ElementNotAvailableException)
            {
                // The window is still being built, or was replaced meanwhile: look again.
            }

            Thread.Sleep(25);
        }

        return false;
    }
}

/// <summary>The command line as options with or without a value.</summary>
internal sealed class Options
{
    /// <summary>The words.</summary>
    private readonly string[] words;

    /// <summary>Takes the command line.</summary>
    /// <param name="words">Its words.</param>
    public Options(string[] words) => this.words = words;

    /// <summary>Whether an option is there.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>Whether it is.</returns>
    public bool Has(string name) => Array.IndexOf(words, name) >= 0;

    /// <summary>An option's value.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="fallback">The value without it.</param>
    /// <returns>The value.</returns>
    public string Get(string name, string fallback) => Array.IndexOf(words, name) is >= 0 and var at && at + 1 < words.Length ? words[at + 1] : fallback;
}

/// <summary>Somewhere to drop a row, and how to read what arrived.</summary>
internal abstract class Place
{
    /// <summary>Its name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Puts the place into its first state.</summary>
    /// <returns>Where the drop goes, in pixels of the screen.</returns>
    public abstract (int X, int Y) Prepare();

    /// <summary>The process that has the place, or 0 where nobody asks for it.</summary>
    public virtual int Owner => 0;

    /// <summary>What the field holds this very moment, without touching anything; nothing where nobody asks.</summary>
    /// <returns>Its text.</returns>
    public virtual string Holds() => string.Empty;

    /// <summary>What the place holds now.</summary>
    /// <returns>Its text, or what stands for it.</returns>
    public abstract string Read();

    /// <summary>Closes what was opened for this place alone.</summary>
    public virtual void Close()
    {
    }

    /// <summary>What became of a drop.</summary>
    /// <param name="row">The row.</param>
    /// <param name="after">What the place holds.</param>
    /// <returns>"at pointer", "at cursor", "elsewhere", "nothing" or "other".</returns>
    public virtual string Judge(string row, string after)
    {
        string flat = after.TrimEnd('\r', '\n');
        string words = $"[{row}]";
        return flat == Program.Before ? "nothing"
            : flat == Program.Before.Insert(Program.At, words) ? "AT POINTER"
            : flat == words + Program.Before ? "at cursor"
            : flat.Contains(words) ? "elsewhere"
            : "other";
    }
}
