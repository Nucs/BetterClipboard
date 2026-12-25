using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Input;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Clipboard;

/// <summary>
/// A payload that is on the clipboard for one paste of several (CLAUDE.md §2.94): BetterClipboard has only promised it and
/// hands it over when somebody reads it, which tells when the target has it and the next payload may follow.
/// </summary>
/// <remarks>
/// <para>
/// Made by <see cref="ClipboardMonitor.OfferAsync"/>. It ends when the next payload is written, or another program copies
/// something. Until then BetterClipboard must live: a promise dies with its process (an orderly end keeps it, a crash does
/// not), so what stays on the clipboard after a paste is written with <see cref="ClipboardMonitor.WriteAsync"/>.
/// </para>
/// <para>
/// The clipboard's thread notes the readings, whoever pastes waits for them on another one; <see cref="gate"/> is held only to
/// look at the list or to add to it.
/// </para>
/// </remarks>
public sealed class ClipboardOffer
{
    /// <summary>Guards everything below.</summary>
    private readonly Lock gate = new();

    /// <summary>The formats nobody has asked for yet. A format leaves with its first reading: the clipboard keeps it from then on.</summary>
    private readonly Dictionary<uint, ClipFormatData> owed = [];

    /// <summary>When and by which process which format was asked for, in order; process 0 when Windows names no window.</summary>
    private readonly List<(long At, uint Process, uint Format)> reads = [];

    /// <summary>Completes with the next reading, or when the offer ends; replaced each time.</summary>
    private TaskCompletionSource news = NewSignal();

    /// <summary>An offer without formats; <see cref="ClipboardMonitor.OfferAsync"/> fills it.</summary>
    /// <param name="isBystander">Whether a process gets nothing of it (<see cref="BystandersOf"/>).</param>
    internal ClipboardOffer(Func<uint, bool> isBystander) => IsBystander = isBystander;

    /// <summary>
    /// Whether a process gets nothing when it asks (<see cref="BystandersOf"/>). Its request goes unanswered, so the promise
    /// stands, and nobody hears of it. Asked on the clipboard's thread, while the process waits.
    /// </summary>
    internal Func<uint, bool> IsBystander { get; }

    /// <summary>How many of its formats somebody asked for so far. Not how often it was read: only the first reading of a format shows.</summary>
    internal int Reads
    {
        get
        {
            lock (gate)
            {
                return reads.Count;
            }
        }
    }

    /// <summary>
    /// Waits until the target has taken what it wants, or shows no interest (<see cref="PasteTakeRule"/>). Call it once the
    /// target's thread took the Ctrl+V: the limits for a target that asks for nothing count from this call.
    /// </summary>
    /// <param name="target">The top-level window that was pasted into.</param>
    /// <param name="sentAt">When the Ctrl+V was sent, a <see cref="Stopwatch.GetTimestamp"/> value.</param>
    /// <param name="patience">How patient the wait is (<see cref="TargetHabits.PatienceFor"/>).</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>What was read of it until then.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<PayloadReadings> WaitUntilTakenAsync(nint target, long sentAt, PastePatience patience, CancellationToken cancellationToken = default)
    {
        var takenAfter = Stopwatch.GetElapsedTime(sentAt);
        return WaitAsync(ProcessesOf(target), sentAt, readings => PasteTakeRule.EndOf(readings, patience, takenAfter), cancellationToken);
    }

    /// <summary>
    /// The wait of <see cref="WaitUntilTakenAsync"/> with the processes that count as the target and the rule given, so that a
    /// test waits for a reading instead of a time.
    /// </summary>
    /// <param name="targets">The processes whose reading is the target's.</param>
    /// <param name="sentAt">When the Ctrl+V was sent.</param>
    /// <param name="endOf">When the wait ends, counted from the Ctrl+V, given the readings so far.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>What was read until then.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    internal async Task<PayloadReadings> WaitAsync(
        IReadOnlySet<uint> targets, long sentAt, Func<PayloadReadings, TimeSpan> endOf, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task next;
            PayloadReadings seen;
            lock (gate)
            {
                // Together with the list: a reading that comes after this look completes this very signal.
                next = news.Task;
                seen = new PayloadReadings(
                    [.. reads.Select(read => new PayloadRead(Since(sentAt, read.At), ReaderOf(read.Process, targets), read.Format == ClipboardFormatRegistry.CF_UNICODETEXT))],
                    AnythingUnread: owed.Count > 0);
            }

            var left = endOf(seen) - Stopwatch.GetElapsedTime(sentAt);
            if (left <= TimeSpan.Zero)
            {
                return seen;
            }

            await Task.WhenAny(next, Task.Delay(left, cancellationToken)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The processes that get nothing of a payload in passing: those of the shell's program, Explorer, except the one that is
    /// pasted into.
    /// </summary>
    /// <remarks>
    /// Once a folder window has been open, Explorer reads every list of files the moment it is on the clipboard (which files to
    /// draw as cut, whether to offer Paste), before the target has the Ctrl+V. A format that was read once is no promise any
    /// more, so the target's own reading would not show, for the very payload that several pictures go in. Explorer asks a few
    /// times, gets nothing and leaves it at that; it reads what stays on the clipboard after the paste like any other copy. All
    /// its processes count: a folder that another program opened has one of its own, beside the one that draws the desktop.
    /// </remarks>
    /// <param name="target">The top-level window that is pasted into: a folder's or the desktop's own process gets its paste.</param>
    /// <param name="shell">The shell's window (<see cref="GetShellWindow"/>), or 0 when no shell runs: then nobody is refused.</param>
    /// <param name="pathOf">The path of a process's program, <see langword="null"/> when Windows does not tell.</param>
    /// <returns>Tells whether a process is one of them.</returns>
    internal static Func<uint, bool> BystandersOf(nint target, nint shell, Func<uint, string?> pathOf)
    {
        if (shell == 0 || GetWindowThreadProcessId(shell, out uint shellProcess) == 0)
        {
            return static _ => false;
        }

        var targets = ProcessesOf(target);
        string? explorer = pathOf(shellProcess);
        return reader => !targets.Contains(reader)
            && (reader == shellProcess || (explorer is not null && string.Equals(pathOf(reader), explorer, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Takes a format into the offer; before Windows is told of it, since a reader may follow at once.</summary>
    /// <param name="format">Its id in this session.</param>
    /// <param name="data">Its data.</param>
    internal void Owe(uint format, ClipFormatData data)
    {
        lock (gate)
        {
            owed[format] = data;
        }
    }

    /// <summary>Drops a format Windows did not take.</summary>
    /// <param name="format">The format's id.</param>
    internal void Withdraw(uint format)
    {
        lock (gate)
        {
            owed.Remove(format);
        }
    }

    /// <summary>The data of a format that is still only promised.</summary>
    /// <param name="format">The format's id.</param>
    /// <param name="data">Its data.</param>
    /// <returns><see langword="false"/> for a format that was handed over already, or never belonged to the offer.</returns>
    internal bool TryGetOwed(uint format, [NotNullWhen(true)] out ClipFormatData? data)
    {
        lock (gate)
        {
            return owed.TryGetValue(format, out data);
        }
    }

    /// <summary>Everything that is still only promised, for a window that goes away.</summary>
    /// <returns>The formats' ids with their data.</returns>
    internal IReadOnlyList<KeyValuePair<uint, ClipFormatData>> Owed()
    {
        lock (gate)
        {
            return [.. owed];
        }
    }

    /// <summary>
    /// Notes that a format was handed over, lets go of its data (the clipboard has its own copy: a big picture is not held
    /// twice) and wakes the wait.
    /// </summary>
    /// <param name="format">The format's id.</param>
    /// <param name="process">The process that asked for it, or 0 when Windows does not tell.</param>
    internal void NoteRead(uint format, uint process)
    {
        TaskCompletionSource signal;
        lock (gate)
        {
            owed.Remove(format);
            reads.Add((Stopwatch.GetTimestamp(), process, format));
            signal = Renew();
        }

        signal.TrySetResult();
    }

    /// <summary>
    /// Ends the offer: the clipboard was emptied, by the next payload or by another program's copy. Nothing of it can be read
    /// any more, so a wait that is still on does not go on for a reading that cannot come.
    /// </summary>
    internal void End()
    {
        TaskCompletionSource signal;
        lock (gate)
        {
            owed.Clear();
            signal = Renew();
        }

        signal.TrySetResult();
    }

    /// <summary>
    /// The processes whose reading counts as the target's: that of the window itself, that of the window that has its keyboard
    /// (a web view inside another program is a browser's, which does the reading), and that of a Store app inside the frame
    /// Windows draws around it.
    /// </summary>
    /// <param name="target">The top-level window.</param>
    /// <returns>The process ids; none for a window that is gone.</returns>
    private static HashSet<uint> ProcessesOf(nint target)
    {
        var processes = new HashSet<uint>();
        if (target == 0)
        {
            // FindWindowEx would take 0 for the desktop and name some app's window.
            return processes;
        }

        foreach (nint window in (ReadOnlySpan<nint>)[target, InputThreadWatch.KeyboardWindow(target), FindWindowEx(target, 0, "Windows.UI.Core.CoreWindow", null)])
        {
            if (window != 0 && GetWindowThreadProcessId(window, out uint process) != 0 && process != 0)
            {
                processes.Add(process);
            }
        }

        return processes;
    }

    /// <summary>Who a reading process is to the paste.</summary>
    /// <param name="process">The process id, or 0.</param>
    /// <param name="targets">The target's processes.</param>
    /// <returns>The reader.</returns>
    private static PayloadReader ReaderOf(uint process, IReadOnlySet<uint> targets) =>
        process == 0 ? PayloadReader.Unknown : targets.Contains(process) ? PayloadReader.Target : PayloadReader.Other;

    /// <summary>The time from the Ctrl+V to a reading, negative for one before it.</summary>
    /// <param name="sentAt">When the Ctrl+V was sent.</param>
    /// <param name="at">When the format was asked for.</param>
    /// <returns>The time.</returns>
    private static TimeSpan Since(long sentAt, long at) => Stopwatch.GetElapsedTime(sentAt, at);

    /// <summary>A signal whose waiters run on the pool, never on the clipboard's thread.</summary>
    /// <returns>The signal.</returns>
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Replaces the signal (under <see cref="gate"/>).</summary>
    /// <returns>The one before, to complete outside the lock.</returns>
    private TaskCompletionSource Renew()
    {
        var signal = news;
        news = NewSignal();
        return signal;
    }
}
