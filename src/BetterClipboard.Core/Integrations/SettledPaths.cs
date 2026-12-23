using System.Collections.Immutable;
using System.Diagnostics;
using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Integrations;

/// <summary>One path that <see cref="SettledPaths"/> has dealt with, as the function that does it sees it.</summary>
/// <remarks>
/// Lives from the path's first event until it is dealt with. <see cref="Memo"/> and the times belong to the turn that is
/// under way (there is only ever one per path); events may come in at any moment from any thread.
/// </remarks>
public sealed class PathTurn
{
    /// <summary>The <see cref="stamp"/> of a path that is done: an event needs a new one.</summary>
    private const long Closed = -1;

    /// <summary>When the newest event came (<see cref="Stopwatch"/> ticks, a little more when two came in the same tick), or <see cref="Closed"/>.</summary>
    private long stamp;

    /// <summary>Whether it is <see cref="IsOwed"/>; never taken back.</summary>
    private volatile bool owed;

    /// <summary>Ends the present pause between two tries; <see langword="null"/> while there is none.</summary>
    private TaskCompletionSource? bell;

    /// <summary>The event the tries so far were for, and when the first of them began.</summary>
    private long answering, firstTry;

    /// <summary>Creates it with its first event.</summary>
    /// <param name="path">The path.</param>
    /// <param name="hold">Its hold in the ledger.</param>
    /// <param name="now">When the event came.</param>
    /// <param name="owed">Whether a look for missed files found it.</param>
    internal PathTurn(string path, long hold, long now, bool owed)
    {
        Path = path;
        Hold = hold;
        stamp = now;
        this.owed = owed;
    }

    /// <summary>The path, as the first event wrote it.</summary>
    public string Path { get; }

    /// <summary>Its hold in the ledger (<see cref="FileLedger.Hold"/>), released when the path is done.</summary>
    public long Hold { get; }

    /// <summary>
    /// Whether a look for missed files found it, whatever events came besides: it is there since nobody watched, so its age
    /// says nothing about whether it is new.
    /// </summary>
    public bool IsOwed => owed;

    /// <summary>How long ago the event came that the present turn answers: now minus this is when the file last changed.</summary>
    public TimeSpan SinceEvent => Stopwatch.GetElapsedTime(answering);

    /// <summary>How long this has been tried without success; starts over with every new event. Zero at the first try.</summary>
    public TimeSpan Waited => Stopwatch.GetElapsedTime(firstTry);

    /// <summary>What a try wants to remember for the next one; gone with a new event.</summary>
    public object? Memo { get; set; }

    /// <summary>When the newest event came.</summary>
    internal long Stamp => Volatile.Read(ref stamp);

    /// <summary>Notes another event.</summary>
    /// <param name="now">When it came.</param>
    /// <param name="found">Whether a look for missed files is what found the path.</param>
    /// <returns>Whether it counts; <see langword="false"/> when the path was just closed and needs a new object.</returns>
    internal bool TryTouch(long now, bool found)
    {
        if (found)
        {
            // Before the stamp: the turn that answers this event must know.
            owed = true;
        }

        long seen = Volatile.Read(ref stamp);
        while (seen != Closed)
        {
            // Always another number than before, so that a turn under way notices it even within one tick of the clock.
            long was = Interlocked.CompareExchange(ref stamp, Math.Max(now, seen + 1), seen);
            if (was == seen)
            {
                Interlocked.Exchange(ref bell, null)?.TrySetResult();
                return true;
            }

            seen = was;
        }

        return false;
    }

    /// <summary>Closes the path, unless an event came since a turn began.</summary>
    /// <param name="seen">The <see cref="Stamp"/> the turn was for.</param>
    /// <returns>Whether it is closed now.</returns>
    internal bool TryClose(long seen) => Interlocked.CompareExchange(ref stamp, Closed, seen) == seen;

    /// <summary>A turn begins: the first try for an event starts its times, and the memo, over.</summary>
    /// <param name="seen">The <see cref="Stamp"/> the turn is for.</param>
    internal void Begin(long seen)
    {
        if (seen != answering)
        {
            answering = seen;
            firstTry = Stopwatch.GetTimestamp();
            Memo = null;
        }
    }

    /// <summary>Waits before the next try; a new event cuts it short.</summary>
    /// <param name="seen">The <see cref="Stamp"/> the last try was for.</param>
    /// <param name="pause">How long at most.</param>
    /// <param name="stop">Cuts it short too.</param>
    /// <returns>A task that never faults.</returns>
    internal async Task PauseAsync(long seen, TimeSpan pause, CancellationToken stop)
    {
        var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // First the bell, then the look whether an event came before it hung there. An event does these two the other way
        // round, both with a full fence between: at least one of them sees the other, so no event is slept through.
        Interlocked.Exchange(ref bell, mine);
        if (Stamp == seen)
        {
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timer.CancelAfter(pause);
            using (timer.Token.UnsafeRegister(static ring => ((TaskCompletionSource)ring!).TrySetResult(), mine))
            {
                await mine.Task.ConfigureAwait(false);
            }
        }

        Interlocked.CompareExchange(ref bell, null, mine);
    }
}

/// <summary>
/// Has every changed file dealt with once its events stop, by one turn at a time per file, as often as it takes: saving one
/// screenshot raises several events, and the file is only worth reading after the last one; and one that cannot be read or
/// stored yet is tried again until it can.
/// </summary>
/// <remarks>
/// <para>
/// <b>Without a lock.</b> A path has one object while it waits or is dealt with, and one flow of turns on it. An event only
/// writes its time into that object (<see cref="PathTurn"/>), in one step; the flow closes the object in one step too, and
/// only if no event came since its last turn began. So every event is followed by a turn that began after it, and no path is
/// ever dealt with twice at the same time. Events never wait, whatever a turn is doing.
/// </para>
/// <para>
/// <b>What it was before.</b> Until 2026-12-22 a new event cancelled the earlier one's wait through its
/// <see cref="CancellationTokenSource"/>, which that wait disposed as it ended; an event in that very instant threw out of the
/// folder watch's callback, on a pool thread, and ended BetterClipboard. Nothing here is cancelled or disposed by an event.
/// </para>
/// <para>
/// <b>Nothing is forgotten.</b> From its first event until it is done a path holds the ledger's mark back
/// (<see cref="FileLedger.Hold"/>), also when BetterClipboard ends meanwhile: the next start finds it.
/// </para>
/// </remarks>
public sealed class SettledPaths : IDisposable
{
    /// <summary>The first pause after a try without success.</summary>
    public static readonly TimeSpan ShortestPause = TimeSpan.FromMilliseconds(100);

    /// <summary>The longest pause between two tries.</summary>
    public static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    private readonly TimeSpan quiet;
    private readonly FileLedger ledger;
    private readonly Func<PathTurn, Task<bool>> turn;

    /// <summary>Never disposed: a wait that begins as this ends still asks it, and it holds nothing that must be given back.</summary>
    private readonly CancellationTokenSource stop = new();

    /// <summary>The paths that wait or are dealt with. Replaced as a whole.</summary>
    private ImmutableDictionary<string, PathTurn> waiting = ImmutableDictionary.Create<string, PathTurn>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates the queue; nothing runs until <see cref="Touch"/> or <see cref="TakeAsync"/>.</summary>
    /// <param name="quiet">How long a path must be quiet.</param>
    /// <param name="ledger">Whose mark the paths hold back.</param>
    /// <param name="turn">
    /// Deals with a path that has been quiet long enough, on a pool thread; several paths may run at the same time, never
    /// one path twice. Returns whether it is done with: if not, it is asked again after a pause that grows with the waiting
    /// (<see cref="PauseAfter"/>), or at the next event. A failure is logged, never leaves this class, and counts as done.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="ledger"/> or <paramref name="turn"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quiet"/> is negative.</exception>
    public SettledPaths(TimeSpan quiet, FileLedger ledger, Func<PathTurn, Task<bool>> turn)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentOutOfRangeException.ThrowIfLessThan(quiet, TimeSpan.Zero);
        this.quiet = quiet;
        this.ledger = ledger;
        this.turn = turn;
    }

    /// <summary>How long to wait after a try without success, by how long it has been tried: <see cref="PauseAfter"/>. Tests take their own.</summary>
    public Func<TimeSpan, TimeSpan> Pause { get; init; } = PauseAfter;

    /// <summary>How many paths wait or are being dealt with (for tests and the log).</summary>
    public int Count => Volatile.Read(ref waiting).Count;

    /// <summary>
    /// How long to wait before the next try: an eighth of the waiting so far, so a file that needs a second is found within
    /// a tenth of one, and one that somebody holds for hours costs one look every five minutes.
    /// </summary>
    /// <param name="waited">How long it has been tried.</param>
    /// <returns>The pause, between <see cref="ShortestPause"/> and <see cref="LongestPause"/>.</returns>
    public static TimeSpan PauseAfter(TimeSpan waited)
    {
        var pause = waited / 8;
        return pause < ShortestPause ? ShortestPause : pause > LongestPause ? LongestPause : pause;
    }

    /// <summary>
    /// Notes an event for a path: it is dealt with once it has been quiet from now on. Returns at once and never throws, so a
    /// folder watch's callback may call it as it is.
    /// </summary>
    /// <param name="path">The changed file (compared as Windows does, ignoring case).</param>
    public void Touch(string path)
    {
        if (Enter(path, found: false) is { } fresh)
        {
            // On the pool: with no quiet time the first turn would run right here, on the watch's thread.
            _ = Task.Run(() => RunAsync(fresh));
        }
    }

    /// <summary>
    /// Has a path that a look for missed files found dealt with right now, without waiting for quiet, and goes on trying in
    /// the background when that does not do it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>
    /// What the first try left (<see cref="PathTurn.Memo"/>), once it is over; <see langword="null"/> when somebody is at this
    /// path already, who knows now that it is owed.
    /// </returns>
    public async Task<PathTurn?> TakeAsync(string path)
    {
        if (Enter(path, found: true) is not { } fresh)
        {
            return null;
        }

        long seen = fresh.Stamp;
        if (!await TryAsync(fresh, seen).ConfigureAwait(false) || !Leave(fresh, seen))
        {
            _ = RunAsync(fresh, tried: seen);
        }

        return fresh;
    }

    /// <summary>Ends every wait; a turn under way runs to its end. The holds of what is not done stay in the ledger.</summary>
    public void Dispose() => stop.Cancel();

    /// <summary>Notes an event at the path's object, or makes one.</summary>
    /// <param name="path">The path.</param>
    /// <param name="found">Whether a look for missed files found it.</param>
    /// <returns>The new object, whose turns are the caller's to start; <see langword="null"/> when somebody has them already.</returns>
    private PathTurn? Enter(string path, bool found)
    {
        if (stop.IsCancellationRequested || string.IsNullOrEmpty(path))
        {
            return null;
        }

        long now = Stopwatch.GetTimestamp();
        PathTurn? fresh = null;
        while (true)
        {
            var seen = Volatile.Read(ref waiting);
            if (seen.TryGetValue(path, out var running))
            {
                if (running.TryTouch(now, found))
                {
                    if (fresh is not null)
                    {
                        ledger.Release(fresh.Hold); // another thread's object for the same path was first
                    }

                    return null;
                }

                // It was closed in this moment and is about to leave: take it out for it, rather than wait until it does.
                Remove(running);
                continue;
            }

            // Its hold before it can be seen: from here on the mark waits for this file.
            fresh ??= new PathTurn(path, ledger.Hold(), now, found);
            if (ReferenceEquals(Interlocked.CompareExchange(ref waiting, seen.Add(path, fresh), seen), seen))
            {
                return fresh;
            }
        }
    }

    /// <summary>All turns of a path, until one is done and no event came since it began.</summary>
    /// <param name="path">The path's object.</param>
    /// <param name="tried">The event a try was made for already, without success; 0 for none.</param>
    /// <returns>A task that never faults.</returns>
    private async Task RunAsync(PathTurn path, long tried = 0)
    {
        while (!stop.IsCancellationRequested)
        {
            long seen = path.Stamp;
            if (seen == tried)
            {
                await path.PauseAsync(seen, Pause(path.Waited), stop.Token).ConfigureAwait(false);
                tried = 0;
                continue;
            }

            var rest = quiet - Stopwatch.GetElapsedTime(seen);
            if (rest > TimeSpan.Zero)
            {
                // Rounded up: the timer counts whole milliseconds, and would come back a moment too early again and again.
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(rest.TotalMilliseconds)), stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }

            if (!await TryAsync(path, seen).ConfigureAwait(false))
            {
                tried = seen;
            }
            else if (Leave(path, seen))
            {
                return;
            }
        }
    }

    /// <summary>One turn, guarded: an exception that got away here would end the flow, and with it every later event of the path.</summary>
    /// <param name="path">The path's object.</param>
    /// <param name="seen">The event it is for.</param>
    /// <returns>Whether the path is done with.</returns>
    private async Task<bool> TryAsync(PathTurn path, long seen)
    {
        path.Begin(seen);
        try
        {
            return await turn(path).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Content-free: a file's name can hold a window's title.
            AppLog.Error("A changed file could not be dealt with.", ex);
            return true;
        }
    }

    /// <summary>Takes a path that is done with out of the queue, unless an event came since its last turn began.</summary>
    /// <param name="path">The path's object.</param>
    /// <param name="seen">The event the turn was for.</param>
    /// <returns>Whether it is out; if not, it needs another turn.</returns>
    private bool Leave(PathTurn path, long seen)
    {
        if (!path.TryClose(seen))
        {
            return false;
        }

        Remove(path);
        ledger.Release(path.Hold);
        return true;
    }

    /// <summary>Takes a closed object out of the queue; a new one for the same path stays.</summary>
    /// <param name="closed">The object.</param>
    private void Remove(PathTurn closed)
    {
        var seen = Volatile.Read(ref waiting);
        while (seen.TryGetValue(closed.Path, out var there) && ReferenceEquals(there, closed))
        {
            var was = Interlocked.CompareExchange(ref waiting, seen.Remove(closed.Path), seen);
            if (ReferenceEquals(was, seen))
            {
                return;
            }

            seen = was;
        }
    }
}
