// The places of the drop-paste lab: where a row is let go, how the place is set up before, and how it is read afterwards.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace DropHand;

/// <summary>Opens places by name.</summary>
internal static class Places
{
    /// <summary>Where target windows stand: right of the lab's window.</summary>
    internal const int X = 420, Y = 40, W = 760, H = 560;

    /// <summary>The folder Explorer's places lie in.</summary>
    internal const string Folder = @"C:\lab\BC-TEST-here";

    /// <summary>Opens a place.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The place.</returns>
    /// <exception cref="ArgumentException">There is none of that name.</exception>
    public static Place Open(string name)
    {
        Place place = name switch
        {
            "notepad" => new EditPlace(OpenNotepad),

            // Drawn by XAML inside a plain window, of which Windows names only that one: nobody can see from outside that there is a field.
            "notepad-find" => new XamlPlace(OpenFind, "find"),
            "run" => new EditPlace(OpenRun) { ClosesWindow = true },
            "rename" => new RenamePlace(),
            "folder" => new FolderPlace(),
            "conhost" => new ConsolePlace("conhost.exe", "cmd.exe /k prompt $G", "ConsoleWindowClass"),
            "terminal" => new ConsolePlace("wt.exe", "-w new cmd.exe /k prompt $G", "CASCADIA_HOSTING_WINDOW_CLASS"),

            // What a drag leaves behind there: a terminal that is asked through accessibility works more from then on. So it is not read here either.
            "terminal-busy" => new BusyTerminalPlace(),
            "paint" => new PaintPlace(),
            "address" => new XamlPlace(OpenFolder, "address"),
            "search" => new XamlPlace(OpenFolder, "search"),

            // Explorer searches as soon as words are typed, and is busy with that: once it has shown what it found, and with nothing typed at all.
            "search-settled" => new XamlPlace(OpenFolder, "search") { Settles = 2_000 },
            "search-empty" => new XamlPlace(OpenFolder, "search") { StartsEmpty = true },
            "crumbs" => new CrumbsPlace("lab"),
            "crumbs-free" => new CrumbsPlace(null),
            "settings" => new XamlPlace(OpenSettings, "setting"),

            // Its bare edge: right after a visit to its search box the app shows the text pointer there until the mouse moves.
            "settings-edge" => new PointPlace(() => { OpenSettings(); return (X + 980, Y + 660); }),
            "remote" => new RemotePlace(),
            "start" => new StartPlace(),
            "desktop" => new PointPlace(() => (1400, 700)),

            // The second icon of the panel's own groups column, which is opened for it: where that is, only the open panel tells (Panel.cs).
            "group" => new PointPlace(() => (0, 0)),
            "taskbar" => new PointPlace(() => (1300, 880)),
            "titlebar" => new PointPlace(() => { Win.Place(OpenNotepadWindow(), X, Y, W, H); return (X + 400, Y + 12); }),
            _ when name.StartsWith("wf-", StringComparison.Ordinal) || name.StartsWith("wpf-", StringComparison.Ordinal) => new OwnPlace(name),

            // The same WinForms controls in a program that knows nothing of the screen's scale: Windows stretches its picture.
            _ when name.StartsWith("wu-", StringComparison.Ordinal) => new OwnPlace("wf-" + name.Substring(3), unaware: true),
            _ when name.StartsWith("page-", StringComparison.Ordinal) => new PagePlace(name.Substring(5)),
            _ => throw new ArgumentException($"no place '{name}'"),
        };
        place.Name = name;
        return place;
    }

    /// <summary>Notepad's window, opened when it is not there.</summary>
    /// <returns>The window.</returns>
    private static IntPtr OpenNotepadWindow()
    {
        var there = Win.Find((kind, _) => kind == "Notepad");
        if (there == IntPtr.Zero)
        {
            Process.Start("notepad.exe");
            there = Win.WaitFor((kind, _) => kind == "Notepad");
            Thread.Sleep(400);

            // A new Notepad explains itself in a bubble over its text.
            var tip = AutomationElement.FromHandle(there).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Got it"));
            (tip?.GetCurrentPattern(InvokePattern.Pattern) as InvokePattern)?.Invoke();
        }

        return there;
    }

    /// <summary>Notepad with its edit box.</summary>
    /// <returns>The box.</returns>
    private static IntPtr OpenNotepad()
    {
        var window = OpenNotepadWindow();
        Win.Place(window, X, Y, W, H);
        return Win.FindBelow(window, child => Win.Class(child) is "Edit" or "RichEditD2DPT");
    }

    /// <summary>The Run box.</summary>
    /// <returns>Its edit box.</returns>
    private static IntPtr OpenRun()
    {
        var there = Win.Find((kind, title) => kind == "#32770" && title == "Run");
        if (there == IntPtr.Zero)
        {
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            shell.GetType().InvokeMember("FileRun", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
            there = Win.WaitFor((kind, title) => kind == "#32770" && title == "Run", 8_000);
            Thread.Sleep(300);
        }

        Win.Place(there, X, Y, 0, 0);
        return Win.FindBelow(there, child => Win.Class(child) == "Edit");
    }

    /// <summary>Explorer on the lab's folder.</summary>
    /// <returns>The window.</returns>
    internal static IntPtr OpenFolder()
    {
        Directory.CreateDirectory(Folder);
        var there = Win.Find((kind, title) => kind == "CabinetWClass" && title.StartsWith("BC-TEST-here", StringComparison.Ordinal));
        if (there == IntPtr.Zero)
        {
            Process.Start("explorer.exe", Folder);
            there = Win.WaitFor((kind, title) => kind == "CabinetWClass" && title.StartsWith("BC-TEST-here", StringComparison.Ordinal));
            Thread.Sleep(1500);
        }

        Win.Place(there, X, Y, W, H);
        return there;
    }

    /// <summary>Windows Terminal with a command, in a window of its own.</summary>
    /// <param name="command">What runs in it.</param>
    /// <returns>The window.</returns>
    internal static IntPtr OpenTerminal(string command)
    {
        const string Kind = "CASCADIA_HOSTING_WINDOW_CLASS";
        var before = Win.Find((kind, _) => kind == Kind);
        Process.Start(new ProcessStartInfo("wt.exe", "-w new " + command) { UseShellExecute = true });
        var window = Win.WaitFor((kind, _) => kind == Kind && Win.Find((again, _) => again == Kind) != before);
        Thread.Sleep(2500);
        Win.Place(window, X, Y, W, H);
        return window;
    }

    /// <summary>Notepad with its search open.</summary>
    /// <returns>The window.</returns>
    private static IntPtr OpenFind()
    {
        var window = OpenNotepadWindow();
        Win.Place(window, X, Y, W, H);
        Hand.Click(X + 300, Y + 300);
        Hand.Tap(0x46, 0x11);
        Thread.Sleep(600);
        return window;
    }

    /// <summary>Windows' Settings.</summary>
    /// <returns>The window.</returns>
    private static IntPtr OpenSettings()
    {
        var there = Win.Find((kind, title) => kind == "ApplicationFrameWindow" && title == "Settings");
        if (there == IntPtr.Zero)
        {
            Process.Start("explorer.exe", "ms-settings:");
            there = Win.WaitFor((kind, title) => kind == "ApplicationFrameWindow" && title == "Settings");
            Thread.Sleep(2500);
        }

        Win.Place(there, X, Y, 1000, 700);
        return there;
    }
}

/// <summary>A point where nothing is read afterwards: the desktop, a title bar.</summary>
internal sealed class PointPlace : Place
{
    /// <summary>Finds the point.</summary>
    private readonly Func<(int X, int Y)> find;

    /// <summary>Creates the place.</summary>
    /// <param name="find">Finds the point.</param>
    public PointPlace(Func<(int X, int Y)> find) => this.find = find;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare() => find();

    /// <inheritdoc/>
    public override string Read() => Win.Describe(Win.GetForegroundWindow());

    /// <inheritdoc/>
    public override string Judge(string row, string after) => "-";
}

/// <summary>A classic edit control.</summary>
internal class EditPlace : Place
{
    /// <summary>Opens the program and finds the control.</summary>
    private readonly Func<IntPtr> open;

    /// <summary>The control.</summary>
    protected IntPtr Box { get; set; }

    /// <summary>Whether the window goes when the place was used.</summary>
    public bool ClosesWindow { get; set; }

    /// <summary>Creates the place.</summary>
    /// <param name="open">Opens the program and finds the control.</param>
    public EditPlace(Func<IntPtr> open) => this.open = open;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        Box = open();
        if (Box == IntPtr.Zero)
        {
            throw new InvalidOperationException("no edit control");
        }

        Win.SendMessage(Box, 0x000C, IntPtr.Zero, Program.Before);
        Win.SendMessage(Box, 0x00B1, IntPtr.Zero, IntPtr.Zero);
        return PointOf(Box, Program.At);
    }

    /// <summary>Where a character of an edit control stands: its left edge, half a line down.</summary>
    /// <param name="box">The control.</param>
    /// <param name="index">The character.</param>
    /// <returns>The place, in pixels of the screen.</returns>
    internal static (int X, int Y) PointOf(IntPtr box, int index)
    {
        int packed = Win.SendMessage(box, 0x00D6, new IntPtr(index), IntPtr.Zero).ToInt32();
        var at = new Win.POINT { X = (short)(packed & 0xFFFF), Y = (short)(packed >> 16) };
        Win.ClientToScreen(box, ref at);
        return (at.X + 1, at.Y + 8);
    }

    /// <inheritdoc/>
    public override string Read() => Win.TextOf(Box);

    /// <inheritdoc/>
    public override void Close()
    {
        if (ClosesWindow && Box != IntPtr.Zero)
        {
            Win.PostMessage(Win.GetAncestor(Box, 2), 0x0010, IntPtr.Zero, IntPtr.Zero);
        }
    }
}

/// <summary>Explorer's box for a file's new name.</summary>
internal sealed class RenamePlace : EditPlace
{
    /// <summary>Creates the place.</summary>
    public RenamePlace()
        : base(Open)
    {
    }

    /// <summary>Opens a rename in the lab's folder.</summary>
    /// <returns>The box.</returns>
    /// <remarks>
    /// Explorer ends a rename by itself about a second after the file came into its folder (0 of 5 were left in a folder nobody else touched, 16 of
    /// 16 with a file that had lain there), as if a program had taken the keyboard. So the file of the last time is kept, and a change in the folder
    /// gets its time first.
    /// </remarks>
    private static IntPtr Open()
    {
        Directory.CreateDirectory(Places.Folder);
        string name = Path.Combine(Places.Folder, "BC-TEST name");
        bool changed = !File.Exists(name);
        foreach (string file in Directory.GetFiles(Places.Folder).Where(file => file != name))
        {
            File.Delete(file);
            changed = true;
        }

        if (!File.Exists(name))
        {
            File.WriteAllText(name, "BC-TEST");
        }

        var window = Places.OpenFolder();
        Hand.Tap(0x1B);
        Thread.Sleep(changed ? 1_800 : 300);
        AutomationElement? item = null;
        Program.Wait(() => (item = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "BC-TEST name"))) is not null, 4_000);
        IntPtr box = IntPtr.Zero;
        for (int attempt = 0; attempt < 3 && box == IntPtr.Zero; attempt++)
        {
            // After a visit to the address bar the list takes the key only once it was clicked; and the box of an earlier rename stays behind, hidden.
            if (attempt > 0)
            {
                Hand.Click(Places.X + 420, Places.Y + 420);
            }

            ((SelectionItemPattern)item!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            item.SetFocus();
            Hand.Tap(0x71);
            Program.Wait(() => (box = Win.FindBelow(window, child => Win.Class(child) == "Edit" && Win.IsWindowVisible(child) && Win.TextOf(child).StartsWith("BC-TEST", StringComparison.Ordinal))) != IntPtr.Zero, 1_200);
        }

        return box;
    }

    /// <inheritdoc/>
    public override string Read()
    {
        string text = Win.IsWindowVisible(Box) ? Win.TextOf(Box) : "(the rename ended) " + string.Join(", ", Directory.GetFiles(Places.Folder).Select(Path.GetFileName));
        Hand.Tap(0x1B);
        return text;
    }
}

/// <summary>An empty spot of an Explorer window.</summary>
internal sealed class FolderPlace : Place
{
    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        Directory.CreateDirectory(Places.Folder);
        foreach (string file in Directory.GetFiles(Places.Folder))
        {
            File.Delete(file);
        }

        Places.OpenFolder();
        Thread.Sleep(300);
        return (Places.X + 220, Places.Y + 340);
    }

    /// <inheritdoc/>
    public override string Read()
    {
        Thread.Sleep(500);
        return string.Join(", ", Directory.GetFiles(Places.Folder).Select(Path.GetFileName));
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) => after.Length == 0 ? "nothing" : "files";
}

/// <summary>A console: its prompt has the text cursor, and a paste goes there wherever the pointer is.</summary>
internal sealed class ConsolePlace : Place
{
    /// <summary>What to start, and the class of its window.</summary>
    private readonly string file, arguments, kind;

    /// <summary>The window.</summary>
    private IntPtr window;

    /// <summary>Creates the place.</summary>
    /// <param name="file">The program.</param>
    /// <param name="arguments">Its command line.</param>
    /// <param name="kind">Its window's class.</param>
    public ConsolePlace(string file, string arguments, string kind) => (this.file, this.arguments, this.kind) = (file, arguments, kind);

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        if (window == IntPtr.Zero)
        {
            var before = Win.Find((other, _) => other == kind);
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
            window = Win.WaitFor((other, _) => other == kind && Win.Find((again, _) => again == kind) != before);
            Thread.Sleep(2500);
        }

        Win.Place(window, Places.X, Places.Y, Places.W, Places.H);
        Hand.Tap(0x1B);
        Thread.Sleep(150);
        return (Places.X + 380, Places.Y + 300);
    }

    /// <inheritdoc/>
    public override string Read()
    {
        Thread.Sleep(200);
        var text = AutomationElement.FromHandle(window).FindAll(TreeScope.Subtree, new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true))
            .Cast<AutomationElement>().Select(element => ((TextPattern)element.GetCurrentPattern(TextPattern.Pattern)).DocumentRange.GetText(8000))
            .FirstOrDefault(found => found.Contains(">")) ?? string.Empty;
        return text.TrimEnd().Split('\n').Last().Trim();
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) => after == ">" ? "nothing" : after.Contains($"[{row}]") ? "AT PROMPT" : after.Contains("BC-TEST") ? "PATH" : "other";

    /// <inheritdoc/>
    public override void Close() => Win.PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
}

/// <summary>
/// Windows Terminal while a program draws its screen anew thirty times a second, as the ones that live in a terminal do: what the thread of its window has to do before the cards
/// come, and after they are gone.
/// </summary>
internal sealed class BusyTerminalPlace : Place
{
    /// <summary>What draws, as PowerShell takes it encoded.</summary>
    private const string Draws =
        "$line = 'BC-TEST ' + ('x' * 60); $n = 0; while ($true) { $n++; $all = [char]27 + '[H'; foreach ($i in 1..20) { $all += \"$line $i $n`r`n\" }; [Console]::Out.Write($all); [Threading.Thread]::Sleep(33) }";

    /// <summary>The window.</summary>
    private IntPtr window;

    /// <summary>Millions of cycles a second before.</summary>
    private double before;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        if (window == IntPtr.Zero)
        {
            window = Places.OpenTerminal("powershell -NoProfile -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(Draws)));
            Thread.Sleep(1500);
        }

        Win.Place(window, Places.X, Places.Y, Places.W, Places.H);
        before = Work();
        return (Places.X + 380, Places.Y + 300);
    }

    /// <summary>What the thread of the window does: the middle one of five short stretches.</summary>
    /// <returns>Millions of cycles a second.</returns>
    private double Work()
    {
        var found = new List<double>();
        for (int turn = 0; turn < 5; turn++)
        {
            ulong start = Win.CyclesOf(window);
            var watch = Stopwatch.StartNew();
            Thread.Sleep(900);
            found.Add((Win.CyclesOf(window) - start) / watch.Elapsed.TotalSeconds / 1e6);
        }

        return found.OrderBy(one => one).ElementAt(2);
    }

    /// <inheritdoc/>
    public override string Read()
    {
        // The drop itself is over by then.
        Thread.Sleep(700);
        return FormattableString.Invariant($"{before:0.0} then {Work():0.0} million cycles a second");
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) =>
        double.Parse(Regex.Match(after, "then ([0-9.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > (2 * before) + 3 ? "WORKS MORE" : "as before";

    /// <inheritdoc/>
    public override void Close() => Win.PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
}

/// <summary>Paint's canvas; its title and size tell what arrived.</summary>
internal sealed class PaintPlace : Place
{
    /// <summary>The window.</summary>
    private IntPtr window;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        if (window == IntPtr.Zero)
        {
            Process.Start("mspaint.exe");
            window = Win.WaitFor((kind, _) => kind == "MSPaintApp");
            Thread.Sleep(3000);
        }

        Win.Place(window, Places.X, Places.Y, 1000, 700);
        return (Places.X + 400, Places.Y + 350);
    }

    /// <inheritdoc/>
    public override string Read() => Win.Title(window);

    /// <inheritdoc/>
    public override string Judge(string row, string after) => after;
}

/// <summary>A text box of Windows' newer kind (XAML), found and read through UI Automation.</summary>
internal sealed class XamlPlace : Place
{
    /// <summary>Opens the window.</summary>
    private readonly Func<IntPtr> open;

    /// <summary>A word of the box's name or id.</summary>
    private readonly string word;

    /// <summary>The box.</summary>
    private AutomationElement? box;

    /// <summary>The process that draws it: of the Settings app that is not the one of the window around it.</summary>
    private int process;

    /// <inheritdoc/>
    public override int Owner => process;

    /// <inheritdoc/>
    public override string Holds() => ((ValuePattern)box!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    /// <summary>How long the program gets after words were put into the box, in milliseconds.</summary>
    public int Settles { get; set; } = 200;

    /// <summary>Whether nothing is typed into the box, and it is not even in use.</summary>
    public bool StartsEmpty { get; set; }

    /// <summary>Creates the place.</summary>
    /// <param name="open">Opens the window.</param>
    /// <param name="word">A word of the box's name or id.</param>
    public XamlPlace(Func<IntPtr> open, string word) => (this.open, this.word) = (open, word);

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        var root = AutomationElement.FromHandle(open());
        Program.Wait(() => (box = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>()
            .FirstOrDefault(element => (element.Current.Name + " " + element.Current.AutomationId).IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)) is not null, 6_000);
        if (box is null)
        {
            throw new InvalidOperationException("no such box: " + string.Join("; ", root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))
                .Cast<AutomationElement>().Select(element => element.Current.Name + "/" + element.Current.AutomationId)));
        }

        process = box.Current.ProcessId;
        if (StartsEmpty)
        {
            Hand.Click(Places.X + 420, Places.Y + 420);
            Thread.Sleep(300);
            var all = box.Current.BoundingRectangle;
            return ((int)(all.Left + 60), (int)(all.Top + (all.Height / 2)));
        }

        box.SetFocus();
        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(Program.Before);
        Hand.Tap(0x24);
        Thread.Sleep(Settles);
        return Uia.PointOf(box, Program.At);
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) => StartsEmpty ? (after == $"[{row}]" ? "AT POINTER" : after.Length == 0 ? "nothing" : "other") : base.Judge(row, after);

    /// <inheritdoc/>
    public override string Read()
    {
        string text = ((ValuePattern)box!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
        Hand.Tap(0x1B);
        return text;
    }
}

/// <summary>The search box of the Start menu, with words typed into it: the panel opens beside Start then, which closes as soon as another window is in front.</summary>
internal sealed class StartPlace : Place
{
    /// <summary>The box.</summary>
    private AutomationElement? box;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        Hand.Tap(0x5B);
        Program.Wait(() => Win.Class(Win.GetForegroundWindow()) == "Windows.UI.Core.CoreWindow", 4_000);
        Thread.Sleep(500);
        foreach (char letter in Program.Before)
        {
            Hand.Tap(letter == ' ' ? (byte)0x20 : (byte)char.ToUpperInvariant(letter));
            Thread.Sleep(20);
        }

        // The search takes over from Start with the first letter: a window of its own, with the box in it.
        Program.Wait(() =>
        {
            var front = AutomationElement.FromHandle(Win.GetForegroundWindow());
            box = front.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>()
                .FirstOrDefault(found => found.TryGetCurrentPattern(ValuePattern.Pattern, out object value) && ((ValuePattern)value).Current.Value == Program.Before);
            return box is not null;
        }, 5_000);
        if (box is null)
        {
            throw new InvalidOperationException($"no search box in {Win.Describe(Win.GetForegroundWindow())}");
        }

        Hand.Tap(0x24);
        Thread.Sleep(700);
        return Uia.PointOf(box, Program.At);
    }

    /// <inheritdoc/>
    public override string Read()
    {
        string text;
        try
        {
            text = ((ValuePattern)box!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
        }
        catch (ElementNotAvailableException)
        {
            text = "(Start is closed)";
        }

        if (Win.Class(Win.GetForegroundWindow()) == "Windows.UI.Core.CoreWindow")
        {
            Hand.Tap(0x1B);
            Thread.Sleep(200);
            Hand.Tap(0x1B);
        }

        return text;
    }
}

/// <summary>
/// Explorer's address bar while nobody types into it: the parts of the path lie on the field, each a button that would leave the folder.
/// </summary>
internal sealed class CrumbsPlace : Place
{
    /// <summary>The part of the path the drop goes to, or <see langword="null"/> for the free end of the bar.</summary>
    private readonly string? part;

    /// <summary>The window and the field.</summary>
    private AutomationElement? root, field;

    /// <inheritdoc/>
    public override int Owner => root?.Current.ProcessId ?? 0;

    /// <inheritdoc/>
    public override string Holds() => ((ValuePattern)field!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    /// <summary>Creates the place.</summary>
    /// <param name="part">The part of the path, or <see langword="null"/>.</param>
    public CrumbsPlace(string? part) => this.part = part;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        root = AutomationElement.FromHandle(Places.OpenFolder());
        Hand.Click(Places.X + 400, Places.Y + 350);
        Thread.Sleep(400);
        field = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>()
            .First(element => element.Current.Name == "Address Bar");
        var bar = field.Current.BoundingRectangle;
        if (part is null)
        {
            return ((int)bar.Right - 12, (int)(bar.Top + (bar.Height / 2)));
        }

        var crumb = root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton), new PropertyCondition(AutomationElement.NameProperty, part)))
            ?? throw new InvalidOperationException("no such part of the path");
        var at = crumb.Current.BoundingRectangle;
        return ((int)(at.Left + 15), (int)(at.Top + (at.Height / 2)));
    }

    /// <inheritdoc/>
    public override string Read()
    {
        string text = ((ValuePattern)field!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value + " in " + root!.Current.Name;
        Hand.Tap(0x1B);
        Thread.Sleep(100);
        Hand.Tap(0x1B);
        return text;
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) =>
        after.StartsWith($"[{row}] in BC-TEST-here", StringComparison.Ordinal) ? "REPLACED" : after.Contains(" in BC-TEST-here") ? "other" : "LEFT FOLDER";
}

/// <summary>
/// The screen of another computer in Windows' Remote Desktop, connected beforehand to FreeRDP's sample server on this desktop, which writes every event that
/// arrives into <c>C:\rdp\events.log</c>. What counts is what arrives there: a click at the pointer's place, then Ctrl+V.
/// </summary>
internal sealed class RemotePlace : Place
{
    /// <summary>The server's log.</summary>
    private const string Log = @"C:\rdp\events.log";

    /// <summary>How many lines it had before the drop, and the place the click must arrive at.</summary>
    private int seen, x, y;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        var window = Win.Find((kind, _) => kind == "TscShellContainerClass");
        if (window == IntPtr.Zero)
        {
            throw new InvalidOperationException("Remote Desktop is not connected");
        }

        Win.Place(window, Places.X, Places.Y, 0, 0);
        Thread.Sleep(300);
        var screen = Win.FindBelow(window, child => Win.Class(child).StartsWith("OPWindowClass", StringComparison.Ordinal));
        var origin = default(Win.POINT);
        Win.ClientToScreen(screen, ref origin);
        (x, y) = (300, 240);
        seen = Program.ReadLog(Log).Count;
        return (origin.X + x, origin.Y + y);
    }

    /// <inheritdoc/>
    public override string Read()
    {
        Thread.Sleep(500);
        var events = new List<string>();
        foreach (string line in Program.ReadLog(Log).Skip(seen))
        {
            if (Regex.Match(line, @"mouse event \(flags:0x(\w+) pos:(\d+),(\d+)\)") is { Success: true } mouse && mouse.Groups[1].Value is "9000" or "1000")
            {
                events.Add($"{(mouse.Groups[1].Value == "9000" ? "press" : "release")} {mouse.Groups[2].Value},{mouse.Groups[3].Value}");
            }
            else if (Regex.Match(line, @"keyboard event \(flags:0x(\w+) code:0x00(1D|2F)\)") is { Success: true } key)
            {
                events.Add($"{(key.Groups[2].Value == "1D" ? "Ctrl" : "V")} {(key.Groups[1].Value[0] == '8' ? "up" : "down")}");
            }
        }

        return string.Join("; ", events);
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) =>
        after.EndsWith($"press {x},{y}; release {x},{y}; Ctrl down; V down; V up; Ctrl up", StringComparison.Ordinal) ? "AT POINTER" : after.Length == 0 ? "nothing" : "other";
}

/// <summary>What the hand asks UI Automation.</summary>
internal static class Uia
{
    /// <summary>The left edge of a character, half a line down; the element's middle where it cannot say.</summary>
    /// <param name="element">A text element.</param>
    /// <param name="index">The character.</param>
    /// <returns>The place, in pixels of the screen.</returns>
    public static (int X, int Y) PointOf(AutomationElement element, int index)
    {
        if (element.TryGetCurrentPattern(TextPattern.Pattern, out object found))
        {
            var range = ((TextPattern)found).DocumentRange.Clone();
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, index);
            range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1);
            if (range.GetBoundingRectangles().FirstOrDefault() is { Width: > 0 } place)
            {
                return ((int)place.Left + 1, (int)(place.Top + (place.Height / 2)));
            }
        }

        var all = element.Current.BoundingRectangle;
        return ((int)(all.Left + (all.Width / 2)), (int)(all.Top + (all.Height / 2)));
    }
}

/// <summary>A control of the hand's own windows (<see cref="Targets"/>).</summary>
internal sealed class OwnPlace : Place
{
    /// <summary>The control's name.</summary>
    private readonly string id;

    /// <summary>The control.</summary>
    private AutomationElement? box;

    /// <summary>Whether it is in the program that knows nothing of the screen's scale.</summary>
    private readonly bool unaware;

    /// <summary>Creates the place.</summary>
    /// <param name="id">The control's name.</param>
    /// <param name="unaware">Whether it is in the program that knows nothing of the screen's scale.</param>
    public OwnPlace(string id, bool unaware = false) => (this.id, this.unaware) = (id, unaware);

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        string title = unaware ? "BC-TEST WinForms unaware" : id.StartsWith("wf-", StringComparison.Ordinal) ? "BC-TEST WinForms" : "BC-TEST WPF";
        var window = Win.Find((_, name) => name == title);
        if (window == IntPtr.Zero)
        {
            var start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule!.FileName, unaware ? "targets --unaware" : "targets") { UseShellExecute = false };
            if (unaware)
            {
                start.EnvironmentVariables["__COMPAT_LAYER"] = "DpiUnaware";
            }

            Process.Start(start);
            window = Win.WaitFor((_, name) => name == title);

            // Both windows, or the later one comes to the front in the middle of a case.
            if (!unaware)
            {
                Win.WaitFor((_, name) => name == "BC-TEST WPF");
                Win.WaitFor((_, name) => name == "BC-TEST WinForms");
            }

            Thread.Sleep(900);
        }

        Win.Place(window, Places.X, Places.Y, 0, 0);
        box = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id))
            ?? throw new InvalidOperationException("no such control");

        // The window puts its controls back by itself when it is asked to (a click on its button), whatever a drop did to them.
        var reset = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "reset"));
        ((InvokePattern)reset.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(150);
        if (id is "wf-own")
        {
            // Every character has a cell of twelve pixels, and accessibility knows nothing of them.
            var field = box.Current.BoundingRectangle;
            return ((int)field.Left + (Program.At * 12) + 1, (int)(field.Top + (field.Height / 2)));
        }

        if (!box.Current.IsKeyboardFocusable)
        {
            // A label: it has no text cursor to put at the start, and asking it to take the keyboard throws.
            return Uia.PointOf(box, Program.At);
        }

        box.SetFocus();
        Hand.Tap(0x24, 0x11);
        Thread.Sleep(80);

        // Accessibility tells no character's place in these two. With the middle of the box instead, right of the text, every card went to the end of
        // it, and rightly so: the middle of the text was never tried.
        return id is "wf-combo" or "wf-password" ? EditPlace.PointOf(Classic, Program.At) : Uia.PointOf(box, Program.At);
    }

    /// <summary>The classic edit control of this place: the control itself, or the one that Windows puts into a combo box.</summary>
    private IntPtr Classic
    {
        get
        {
            var own = new IntPtr(box!.Current.NativeWindowHandle);
            return id is "wf-combo" ? Win.FindBelow(own, child => Win.Class(child) == "Edit") : own;
        }
    }

    /// <inheritdoc/>
    public override string Read() =>
        id is "wf-own" ? box!.Current.Name
        : id is "wf-combo" or "wf-password" ? Win.TextOf(Classic)
        : id is "wf-button" ? box!.Current.Name
        : box!.TryGetCurrentPattern(TextPattern.Pattern, out object text) ? ((TextPattern)text).DocumentRange.GetText(4000)
        : box.TryGetCurrentPattern(ValuePattern.Pattern, out object value) ? ((ValuePattern)value).Current.Value
        : "?";
}

/// <summary>A part of a web page in Edge; the page tells in its title where its parts are and what they hold.</summary>
internal sealed class PagePlace : Place
{
    /// <summary>The part.</summary>
    private readonly string id;

    /// <summary>The window.</summary>
    private IntPtr window;

    /// <summary>Creates the place.</summary>
    /// <param name="id">The part.</param>
    public PagePlace(string id) => this.id = id;

    /// <inheritdoc/>
    public override (int X, int Y) Prepare()
    {
        window = Win.Find((kind, title) => kind == "Chrome_WidgetWin_1" && title.Contains("BC-TEST page"));
        if (window == IntPtr.Zero)
        {
            string edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.First(File.Exists);
            string page = new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "targets.html")).AbsoluteUri;
            Process.Start(edge, $"--app={page} --user-data-dir=C:\\lab\\edge --no-first-run --no-default-browser-check --disable-sync --window-position={Places.X},{Places.Y} --window-size=900,700");
            window = Win.WaitFor((kind, title) => kind == "Chrome_WidgetWin_1" && title.Contains("BC-TEST page"), 40_000);
            Thread.Sleep(1200);
        }

        Win.Place(window, Places.X, Places.Y, 900, 700);
        Hand.Tap(0x74);
        Thread.Sleep(700);
        Program.Wait(() => Win.Title(window).Contains($" {id}="), 5_000);
        var hit = Regex.Match(Win.Title(window), $@" {id}=(-?\d+),(-?\d+)");
        return (int.Parse(hit.Groups[1].Value), int.Parse(hit.Groups[2].Value));
    }

    /// <inheritdoc/>
    public override string Read()
    {
        Thread.Sleep(250);
        var hit = Regex.Match(Win.Title(window), $@"\u00ab{id}:(.*?)\u00bb");
        return hit.Success ? hit.Groups[1].Value : Win.Title(window);
    }

    /// <inheritdoc/>
    public override string Judge(string row, string after) => id is "text" or "line" or "rich" ? base.Judge(row, after) : after;
}
