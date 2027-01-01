using System.Diagnostics;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Imaging;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The hands of a paste of several cards (CLAUDE.md §2.94): writes one payload after the other, sends Ctrl+V into the target
/// after each, and waits until the target has read it. <see cref="PasteSequence"/> says in which order.
/// </summary>
/// <remarks>
/// One object belongs to one paste, off the UI thread, one call after the other. The caller has activated the target and
/// keeps the keys the user types meanwhile back (<see cref="PasteKeyGuard"/>) from before the first call until after the last:
/// released between two cards, they would land between them.
/// </remarks>
public sealed class PasteHands : IPasteHands
{
    /// <summary>
    /// How many more times a target that did not answer while Ctrl was down (a second, <see cref="InputThreadWatch.HoldCap"/>)
    /// is asked for as long: the next payload must not take the place of one that a frozen window has yet to paste.
    /// </summary>
    private const int FrozenRounds = 10;

    /// <summary>Writes the payloads.</summary>
    private readonly ClipboardMonitor monitor;

    /// <summary>The window the paste goes into; 0 for a copy.</summary>
    private readonly nint target;

    /// <summary>The paste's timeline: its first Ctrl+V is measured like that of a paste of one card.</summary>
    private readonly PasteTimeline timeline;

    /// <summary>Reads the stored formats of an entry.</summary>
    private readonly Func<long, Task<IReadOnlyList<ClipFormatData>>> load;

    /// <summary>Keeps the later pastes to the window of the first.</summary>
    private readonly PasteSeries series = new();

    /// <summary>The payload that is only passing through right now, or <see langword="null"/> after an ordinary write.</summary>
    private ClipboardOffer? offer;

    /// <summary>When the last write was done, a <see cref="Stopwatch.GetTimestamp"/> value; 0 before the first.</summary>
    private long writtenAt;

    /// <summary>The timeline of the last Ctrl+V; <see langword="null"/> before the first.</summary>
    private PasteTimeline? last;

    /// <summary>Makes the hands of one paste.</summary>
    /// <param name="monitor">Writes the payloads.</param>
    /// <param name="target">The window to paste into, or 0 when nothing is pasted, only copied.</param>
    /// <param name="timeline">The paste's timeline.</param>
    /// <param name="load">Reads the stored formats of an entry by its id; none for one that is gone.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public PasteHands(ClipboardMonitor monitor, nint target, PasteTimeline timeline, Func<long, Task<IReadOnlyList<ClipFormatData>>> load)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(load);
        this.monitor = monitor;
        this.target = target;
        this.timeline = timeline;
        this.load = load;
    }

    /// <summary>
    /// The beginnings of the window classes browsers have: Edge, Chrome and everything built on them (Slack, Discord, VS Code, a
    /// web view inside another program), and Firefox.
    /// </summary>
    private static readonly string[] BrowserClasses = ["Chrome_", "Mozilla"];

    /// <summary>
    /// The window classes of terminals that paste text and make little or nothing of a list of files, each as the source of its program
    /// names it (read on 2026-12-26). A new one belongs here only when its class is known for certain and no other program has it.
    /// </summary>
    /// <remarks>
    /// Left out on purpose: mintty (Git Bash), which writes a list of files itself, with the paths its shells understand; Alacritty,
    /// whose "Window Class" any program made with winit has; PuTTY, where Ctrl+V cannot be made to paste; and editors with a terminal
    /// inside (VS Code), where nobody can tell from outside which part has the keyboard.
    /// </remarks>
    private static readonly string[] TerminalClasses =
    [
        "CASCADIA_HOSTING_WINDOW_CLASS", // Windows Terminal and what is built from its source: IslandWindow.cpp
        "ConsoleWindowClass", // the classic console: conhost's window.cpp
        "VirtualConsoleClass", // ConEmu, and Cmder, which is made of it: Common.h
        "org.wezfurlong.wezterm", // WezTerm: DEFAULT_WINDOW_CLASS
    ];

    /// <inheritdoc/>
    /// <remarks>
    /// By the window that has the keyboard, not only by the top-level one: a web view inside another program is a browser's
    /// window in that program's.
    /// </remarks>
    public bool IntoABrowser => IsBrowserWindow(target) || IsBrowserWindow(InputThreadWatch.KeyboardWindow(target));

    /// <summary>
    /// Whether the cards go into a field its program draws itself, one that accessibility told of (<see cref="DropPlace.IsDrawn"/>): it is asked then whether each Ctrl+V did anything, and
    /// gets it again if not (<see cref="PasteInjector"/>). <see langword="false"/> asks no program anything.
    /// </summary>
    public bool IntoDrawnField { get; init; }

    /// <summary>What became of the last Ctrl+V; <see langword="null"/> when none was asked for (a copy).</summary>
    public PasteOutcome? Outcome { get; private set; }

    /// <summary>When the last Ctrl+V went in, counted from the key that asked for the paste; zero when none did.</summary>
    public TimeSpan LastSent { get; private set; }

    /// <summary>
    /// Reads an entry for its paste and makes the bitmap of a picture kept without one now, while the target takes the payload
    /// before it, instead of inside the write.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Its formats, prepared for a paste; none when it is gone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    /// <exception cref="Exception">The history could not be read (what the reader throws).</exception>
    public async Task<IReadOnlyList<ClipFormatData>> LoadAsync(ClipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return await ImageCodec.WithBitmapAsync(ReplayFormats.Prepare(await load(entry.Id).ConfigureAwait(false), plainTextOnly: false)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The clipboard monitor is not running.</exception>
    /// <exception cref="OutOfMemoryException">A global memory block could not be allocated.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">Emptying the clipboard failed.</exception>
    public async Task WriteAsync(IReadOnlyList<ClipFormatData> formats, PayloadStay stay)
    {
        if (stay == PayloadStay.Passing)
        {
            offer = await monitor.OfferAsync(formats, target).ConfigureAwait(false);
        }
        else
        {
            offer = null;
            await (stay == PayloadStay.AsACopy ? monitor.WriteAsync(formats) : monitor.WriteOutOfHistoriesAsync(formats)).ConfigureAwait(false);
        }

        if (writtenAt == 0)
        {
            timeline.Mark("clipboard");
        }

        writtenAt = Stopwatch.GetTimestamp();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Every Ctrl+V keeps the distance to its write that the only one of a paste of one card has to its activation
    /// (<see cref="PasteInjector.SettleTime"/>): programs that look at every change of the clipboard have it open right after
    /// the write, and a target that meets them there gets nothing.
    /// </remarks>
    public async Task<bool> PasteAsync()
    {
        bool first = last is null;
        last = first ? timeline : PasteTimeline.StartNow();
        Outcome = await PasteInjector.PasteIntoWithOutcomeAsync(target, writtenAt, last, series, IntoDrawnField).ConfigureAwait(false);
        if (!first)
        {
            timeline.KeysHeldBack += last.KeysHeldBack;
        }

        if (Outcome != PasteOutcome.Pasted)
        {
            return false;
        }

        if (last.MomentOf("sent") is { } sentAt)
        {
            LastSent = Stopwatch.GetElapsedTime(timeline.StartedAt, sentAt);
        }

        return true;
    }

    /// <inheritdoc/>
    public async Task<PayloadReadings> WaitUntilTakenAsync(PastePatience patience)
    {
        if (offer is not { } passing || last?.MomentOf("sent") is not { } sentAt)
        {
            // An ordinary copy: nobody sees who reads it.
            return new PayloadReadings([], AnythingUnread: false);
        }

        // Ctrl went up after a second at most (CLAUDE.md §2.54), but the V still waits in front of a target that was busy all
        // that time: what it does not read now it may read later.
        bool taken = last.ControlHeldUntilTaken;
        for (int round = 0; !taken && round < FrozenRounds; round++)
        {
            taken = await Task.Run(() => InputThreadWatch.WaitUntilTaken(InputThreadWatch.KeyboardWindow(target)).Done).ConfigureAwait(false);
        }

        return await passing.WaitUntilTakenAsync(target, sentAt, patience).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void KeepHoldingKeys() => PasteKeyGuard.TryGetShared()?.KeepEngaged();

    /// <summary>
    /// Whether a paste into a window goes into a terminal, which gets pictures and files as their paths (<see cref="PasteManner.AsCommandLine"/>).
    /// Asked before the cards are read: whether a picture needs a file depends on it.
    /// </summary>
    /// <remarks>
    /// By the class of the window alone, which costs nothing. A terminal that is not known by it gets its cards like any other window: of
    /// several pictures the first path, or nothing. A known one gets the paths wherever in its window the keyboard is, in a search box too.
    /// </remarks>
    /// <param name="window">The top-level window the paste goes into; 0 is none.</param>
    /// <returns><see langword="true"/> for one of <see cref="TerminalClasses"/>; <see langword="false"/> also for a window that is gone.</returns>
    public static bool IntoATerminal(nint window) => window != 0 && IsTerminalClass(MonitorLookup.ClassNameOf(window));

    /// <summary>Whether a window class is a terminal's.</summary>
    /// <param name="name">The class name; empty when it could not be read.</param>
    /// <returns><see langword="true"/> for one of <see cref="TerminalClasses"/>, ignoring case as Windows does for class names.</returns>
    internal static bool IsTerminalClass(string name) => TerminalClasses.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a window is a browser's, by its class.</summary>
    /// <param name="window">The window; 0 is none.</param>
    /// <returns><see langword="true"/> for one of <see cref="BrowserClasses"/>.</returns>
    private static bool IsBrowserWindow(nint window) =>
        window != 0 && IsBrowserClass(MonitorLookup.ClassNameOf(window));

    /// <summary>Whether a window class is a browser's.</summary>
    /// <param name="name">The class name; empty when it could not be read.</param>
    /// <returns><see langword="true"/> for one of <see cref="BrowserClasses"/>.</returns>
    internal static bool IsBrowserClass(string name) => BrowserClasses.Any(start => name.StartsWith(start, StringComparison.Ordinal));
}
