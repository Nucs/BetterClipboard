using System.Collections.Immutable;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Windows.Integrations;

/// <summary>What a look at one screenshot file found (<see cref="ScreenshotLook"/>).</summary>
internal enum ScreenshotOutcome
{
    /// <summary>Complete and converted: <see cref="ScreenshotLook.Capture"/> is to be stored.</summary>
    Ready,

    /// <summary>A screenshot that is left out on purpose: too large, an animation, or in a format nobody can decode.</summary>
    LeftOut,

    /// <summary>Copied or moved in: no screenshot taken now. Remembered, so that it is not read again.</summary>
    NotNew,

    /// <summary>One that was dealt with already, under another name.</summary>
    Known,

    /// <summary>Nothing to read here (a cloud file whose content is elsewhere). Not remembered: it may be, later.</summary>
    NotOurs,

    /// <summary>Another program holds the file. It may do so for long, and nothing tells when it lets go.</summary>
    Locked,

    /// <summary>Not all of it is there yet, or it does not decode yet.</summary>
    Incomplete,
}

/// <summary>One look at a screenshot file. Never waits for the file: what is not ready is looked at again later.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="Stamp">The version of the file that was read, or that was there.</param>
/// <param name="Capture">What to store (only for <see cref="ScreenshotOutcome.Ready"/>).</param>
/// <param name="Why">Why it could not be read, for the log: an exception's type or a few words, never a name or a path.</param>
internal readonly record struct ScreenshotLook(ScreenshotOutcome Outcome, FileStamp Stamp, ClipCapture? Capture = null, string? Why = null);

/// <summary>What the looks at one file remember from one try to the next (<see cref="PathTurn.Memo"/>).</summary>
internal sealed class ScreenshotNotes
{
    /// <summary>For formats without an end marker: the size and write time seen last, and since when they are the same.</summary>
    public (FileStamp Stamp, TimeSpan Since)? Shape { get; set; }

    /// <summary>Whether it became (or refreshed) a history item.</summary>
    public bool IsStored { get; set; }

    /// <summary>Whether it was tried at all since its last event.</summary>
    public bool WasTried { get; set; }

    /// <summary>Whether its trouble is in the log already: one line, not one per try.</summary>
    public bool IsLogged { get; set; }

    /// <summary>The notes of a turn; new ones after an event.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns>The notes.</returns>
    public static ScreenshotNotes Of(PathTurn turn) => (ScreenshotNotes)(turn.Memo ??= new ScreenshotNotes());
}

/// <summary>What tells one watcher's screenshots from the other's; the way they take is the same.</summary>
internal sealed record ScreenshotSource
{
    /// <summary>What the log calls one ("ShareX screenshot").</summary>
    public required string Label { get; init; }

    /// <summary>
    /// Lists the screenshot files written after a time, in any order, on a pool thread. Says too whether that is all: not when
    /// a folder that is there could not be listed, which is then tried again. A folder that is not there has none.
    /// </summary>
    public required Func<DateTimeOffset, (List<FileInfo> Files, bool IsAll)> Find { get; init; }

    /// <summary>
    /// Looks at a file that exists: reads and converts it, or says why not. Asks the function it is given with the stamp of
    /// what it read (<see cref="FileStamp.WithContent"/>) before it goes on to convert it: whether that is
    /// <see cref="ScreenshotOutcome.Known"/>. Whatever it throws means "again later".
    /// </summary>
    public required Func<FileInfo, PathTurn, Func<FileStamp, bool>, CancellationToken, Task<ScreenshotLook>> Look { get; init; }

    /// <summary>Stores a capture; returns whether it became (or refreshed) a history item. A failure means "again later".</summary>
    public required Func<ClipCapture, Task<bool>> Deliver { get; init; }

    /// <summary>Told after a screenshot was dealt with, with its write time.</summary>
    public required Action<DateTimeOffset> Handled { get; init; }

    /// <summary>The most screenshots one look for missed files imports, as Settings has it (<see cref="ListLimit"/>).</summary>
    public required Func<int> CatchUpLimit { get; init; }

    /// <summary>
    /// Whether a file that is renamed under the watch is imported again, which gives its card the new path; if not, it is the
    /// screenshot that was dealt with already. Either way a look for missed files never takes it for a new one.
    /// </summary>
    public bool RenamedIsNew { get; init; }

    /// <summary>Quiet time after the last event of a file before it is read.</summary>
    public required TimeSpan SettleDelay { get; init; }

    /// <summary>How long an incomplete file is tried.</summary>
    public required TimeSpan ReadTimeout { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }
}

/// <summary>
/// The way of a screenshot file into the history, from the first event to the item, and the looks for the files nobody saw:
/// what ShareX's watcher and that of Windows' own tools have in common (CLAUDE.md §2.10, §2.22).
/// </summary>
/// <remarks>
/// <para>
/// <b>Every file once, whatever happens.</b> From its first event a file holds the ledger's mark back until it is stored or
/// left out on purpose (<see cref="FileLedger"/>). What cannot be read or stored is tried again for as long as it takes
/// (<see cref="SettledPaths"/>); if BetterClipboard ends before that, the next start finds it. A look for missed files is
/// owed in the same way from the moment somebody asks for it until it saw everything there is.
/// </para>
/// <para>
/// <b>One file at a time, and nobody waits for a file.</b> Reading and decoding a large screenshot takes a lot of memory, so
/// the files take turns. A turn never waits for its file: one that another program holds is put back and costs the others
/// nothing. Until 2026-12-23 it held up all others for ten seconds, and was then forgotten.
/// </para>
/// <para>
/// <b>When the history cannot store</b> (a full drive, a repair), the file's bytes are read again with every try. So the tries
/// of all files together pause, longer each time; only a file that just changed is tried at once, and its success ends the
/// pause.
/// </para>
/// <para>
/// <b>Threads.</b> Any thread may ask for anything at any time and never waits. No lock: the ledger and the queue of paths
/// change in single steps, the looks are one at a time (<see cref="CoalescedWork"/>), and what the turns share is only
/// touched by the one that has its go.
/// </para>
/// </remarks>
internal sealed class ScreenshotIntake : IDisposable
{
    /// <summary>
    /// How long a file that another program holds is tried at least. After that it is given up only if it is old
    /// (<see cref="OldAfter"/>): nobody waits for it any more, and it must not hold the mark back forever.
    /// </summary>
    internal static readonly TimeSpan LockedPatience = TimeSpan.FromMinutes(10);

    /// <summary>The age from which on a file is given up after <see cref="LockedPatience"/>; also the longest any is tried.</summary>
    internal static readonly TimeSpan OldAfter = TimeSpan.FromDays(1);

    /// <summary>The first pause of all files after the history could not store one; doubled every time.</summary>
    private static readonly TimeSpan FirstRest = TimeSpan.FromMilliseconds(100);

    private readonly ScreenshotSource source;
    private readonly FileLedger ledger;
    private readonly SettledPaths paths;
    private readonly CoalescedWork looks;

    /// <summary>The files take turns here. Nobody blocks a thread for it: who waits is a task in a queue.</summary>
    private readonly SemaphoreSlim serial = new(1, 1);

    /// <summary>Never disposed: a turn that begins as this ends still asks it, and it holds nothing that must be given back.</summary>
    private readonly CancellationTokenSource shutdown = new();

    /// <summary>The looks for missed files that nobody finished yet, each with its hold in the ledger.</summary>
    private ImmutableStack<(long Hold, DateTimeOffset Since)> owed = [];

    /// <summary>
    /// The version of each file that was dealt with in this run, by path: whoever finds the same one there again need not read
    /// it. Written by the turn that has its go, read by the looks too; replaced as a whole.
    /// </summary>
    private ImmutableDictionary<string, FileStamp> byPath = ImmutableDictionary.Create<string, FileStamp>(StringComparer.OrdinalIgnoreCase);

    /// <summary>How often in a row the history could not store. Only touched by the turn that has its go.</summary>
    private int refusals;

    /// <summary>Until when it is not asked again (<see cref="Environment.TickCount64"/>).</summary>
    private long restUntil;

    /// <summary>Looks in a row that could not see everything. Only touched by the look.</summary>
    private int partialLooks;

    /// <summary>Creates it; nothing happens until <see cref="Touch"/> or <see cref="LookFrom"/>.</summary>
    /// <param name="source">What tells these screenshots from others.</param>
    /// <param name="ledger">What is dealt with.</param>
    public ScreenshotIntake(ScreenshotSource source, FileLedger ledger)
    {
        this.source = source;
        this.ledger = ledger;
        paths = new SettledPaths(source.SettleDelay, ledger, TakeTurnAsync);
        looks = new CoalescedWork($"Catching up on {source.Label}s", LookForMissedAsync);
    }

    /// <summary>A file changed: it is dealt with once its events stop. Quick, and never throws.</summary>
    /// <param name="path">The file.</param>
    public void Touch(string path) => paths.Touch(path);

    /// <summary>
    /// Has the folders looked through for files that nobody saw. Returns at once; many calls in a row are one or two looks.
    /// From now on the mark waits for that look, also across an end of BetterClipboard.
    /// </summary>
    /// <param name="since">Files written after this time that were not dealt with were missed.</param>
    public void LookFrom(DateTimeOffset since)
    {
        long hold = ledger.Hold();
        ledger.Place(hold, since.AddTicks(1));
        ImmutableInterlocked.Push(ref owed, (hold, since));
        looks.Ask();
    }

    /// <summary>
    /// Stops: files that wait are left, and stay owed. The one that has its go comes to its end, which nobody waits for here
    /// (<see cref="StopAsync"/> does).
    /// </summary>
    public void Dispose()
    {
        shutdown.Cancel();
        paths.Dispose();
    }

    /// <summary>Stops, and waits for the file that has its go: what is stored now must be known as stored at the next start.</summary>
    /// <param name="patience">How long at most: an exit does not wait for a drive.</param>
    /// <returns>A task.</returns>
    public async Task StopAsync(TimeSpan patience)
    {
        Dispose();

        // Its place in the queue is kept for good: nobody gets another go.
        await serial.WaitAsync(patience).ConfigureAwait(false);
    }

    /// <summary>How long all files pause after the history could not store.</summary>
    /// <param name="count">How often in a row, from 1.</param>
    /// <returns>The pause, at most <see cref="SettledPaths.LongestPause"/>.</returns>
    internal static TimeSpan RestAfter(int count)
    {
        var rest = FirstRest * Math.Pow(2, Math.Clamp(count - 1, 0, 20));
        return rest < SettledPaths.LongestPause ? rest : SettledPaths.LongestPause;
    }

    /// <summary>Whether the history could not store a moment ago.</summary>
    private bool IsHistoryResting => Environment.TickCount64 < Volatile.Read(ref restUntil);

    /// <summary>One turn of a file: looks at it, stores it, and says whether it is done with.</summary>
    /// <param name="turn">The file's turn.</param>
    /// <returns>Whether it is; if not, it comes again.</returns>
    private async Task<bool> TakeTurnAsync(PathTurn turn)
    {
        var notes = ScreenshotNotes.Of(turn);
        if (notes.WasTried && IsHistoryResting)
        {
            return false; // reading it again would lead nowhere
        }

        try
        {
            await serial.WaitAsync(shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        DateTimeOffset? handled = null;
        FileStamp? version = null;
        try
        {
            if (notes.WasTried && IsHistoryResting)
            {
                return false; // it could not store another one while this one waited
            }

            notes.WasTried = true;
            var info = new FileInfo(turn.Path);
            if (!info.Exists)
            {
                return true; // deleted, or renamed: then its new name has an event of its own
            }

            var stamp = FileStamp.Of(info);
            if (IsAsLeft(turn.Path, stamp) || IsKnown(turn, stamp))
            {
                return true; // another event of a save that was dealt with, or a look that met it
            }

            // From here on the mark knows where this file stands, and waits for nothing else on its account.
            version = stamp;
            ledger.Place(turn.Hold, stamp.WrittenUtc);
            var look = await source.Look(info, turn, read => IsKnown(turn, read), shutdown.Token).ConfigureAwait(false);
            string? trouble = null;
            bool hopeless = false;
            switch (look.Outcome)
            {
                case ScreenshotOutcome.NotOurs:
                    return true;

                case ScreenshotOutcome.Known:
                    ImmutableInterlocked.AddOrUpdate(ref byPath, turn.Path, look.Stamp, (_, _) => look.Stamp);
                    return true;

                case ScreenshotOutcome.Locked:
                    trouble = $"is held by another program ({look.Why})";
                    hopeless = IsHopeless(turn, stamp);
                    LogOnce(notes, !hopeless && turn.Waited >= source.ReadTimeout, $"A {source.Label} {trouble}; it is tried again until it can be read.");
                    break;

                case ScreenshotOutcome.Incomplete:
                    // Given up soon: when more of it is written, that is an event, and another version.
                    trouble = $"stayed unreadable ({look.Why})";
                    hopeless = turn.Waited >= source.ReadTimeout;
                    break;

                case ScreenshotOutcome.Ready:
                    trouble = await StoreAsync(look.Capture!, notes).ConfigureAwait(false);

                    // The history takes others and never this one: then it is this one's fault. As long as it takes none, a
                    // full drive has all the time it needs.
                    hopeless = trouble is not null && refusals == 1 && IsHopeless(turn, stamp);
                    LogOnce(notes, trouble is not null && !hopeless && !shutdown.IsCancellationRequested, $"A {source.Label} {trouble}; it is tried again.");
                    break;
            }

            if (trouble is not null)
            {
                handled = hopeless ? GiveUp(turn, stamp, trouble) : null;
                return hopeless;
            }

            Settle(turn, look.Stamp);
            if (look.Outcome != ScreenshotOutcome.NotNew)
            {
                handled = look.Stamp.WrittenUtc;
            }

            return true;
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            return false; // it stays owed: the next start finds it
        }
        catch (Exception ex)
        {
            // Never let one bad file stop the others; the log names no path (a file's name can hold a window's title).
            string trouble = $"could not be read ({ex.GetType().Name})";
            if (version is { } tried && IsHopeless(turn, tried))
            {
                handled = GiveUp(turn, tried, trouble);
                return true;
            }

            LogOnce(notes, true, $"A {source.Label} {trouble}; it is tried again.");
            return false;
        }
        finally
        {
            serial.Release();
            if (handled is { } written)
            {
                source.Handled(written);
            }
        }
    }

    /// <summary>Stores a capture. The caller has its go.</summary>
    /// <param name="capture">The capture.</param>
    /// <param name="notes">The file's notes.</param>
    /// <returns>
    /// <see langword="null"/> when that is over with, stored or refused by the rules; else what went wrong, for the log: the
    /// history could not, and is left alone for a while.
    /// </returns>
    private async Task<string?> StoreAsync(ClipCapture capture, ScreenshotNotes notes)
    {
        try
        {
            notes.IsStored = await source.Deliver(capture).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref restUntil, Environment.TickCount64 + (long)RestAfter(++refusals).TotalMilliseconds);
            return $"could not be imported ({ex.GetType().Name})";
        }

        refusals = 0;
        Volatile.Write(ref restUntil, 0);
        if (notes.IsLogged)
        {
            AppLog.Info($"A {source.Label} that had to be tried again is in now.");
        }

        return null;
    }

    /// <summary>Whether a file is as it was when it was dealt with in this run, under the same name.</summary>
    /// <param name="path">The file.</param>
    /// <param name="stamp">Its version now.</param>
    /// <returns>Whether it is.</returns>
    private bool IsAsLeft(string path, FileStamp stamp) => Volatile.Read(ref byPath).TryGetValue(path, out var last) && last.HasTimeAndSizeOf(stamp);

    /// <summary>
    /// Whether this version of the file was dealt with under any name, also in an earlier run. Not asked for an event of a
    /// file whose new name matters (<see cref="ScreenshotSource.RenamedIsNew"/>).
    /// </summary>
    /// <param name="turn">The turn.</param>
    /// <param name="stamp">The version; without its content, only what was left out unread is known for sure.</param>
    /// <returns>Whether it was.</returns>
    private bool IsKnown(PathTurn turn, FileStamp stamp) =>
        (turn.IsOwed || !source.RenamedIsNew) && ledger.Ask(stamp) == LedgerAnswer.DealtWith;

    /// <summary>Remembers a file as dealt with. The caller has its go.</summary>
    /// <param name="turn">The turn.</param>
    /// <param name="stamp">The version that was read.</param>
    private void Settle(PathTurn turn, FileStamp stamp)
    {
        ImmutableInterlocked.AddOrUpdate(ref byPath, turn.Path, stamp, (_, _) => stamp);
        ledger.DealtWith(turn.Hold, stamp);
    }

    /// <summary>Gives a file up: it counts as dealt with, or it would hold the mark back for good. The caller has its go.</summary>
    /// <param name="turn">The turn.</param>
    /// <param name="stamp">The file's version.</param>
    /// <param name="trouble">What was wrong with it, for the log.</param>
    /// <returns>The file's write time.</returns>
    private DateTimeOffset GiveUp(PathTurn turn, FileStamp stamp, string trouble)
    {
        AppLog.Warn($"Gave up on a {source.Label}: it {trouble}.");
        Settle(turn, stamp);
        return stamp.WrittenUtc;
    }

    /// <summary>Whether a file that cannot be read or stored has had its chances.</summary>
    /// <param name="turn">The turn.</param>
    /// <param name="stamp">The file's version.</param>
    /// <returns>Whether nobody tries it again.</returns>
    private bool IsHopeless(PathTurn turn, FileStamp stamp) => IsHopeless(turn.Waited, source.Time.GetUtcNow() - stamp.WrittenUtc);

    /// <summary>
    /// The rule for giving up: nothing tells when another program lets go of a file, so one of today is tried all day; an old
    /// one, which an earlier start found in the same state, only for a while.
    /// </summary>
    /// <param name="waited">How long it has been tried.</param>
    /// <param name="age">How long ago it was written.</param>
    /// <returns>Whether it is given up.</returns>
    internal static bool IsHopeless(TimeSpan waited, TimeSpan age) => waited >= OldAfter || (waited >= LockedPatience && age >= OldAfter);

    /// <summary>Logs a file's trouble, once per event of it.</summary>
    /// <param name="notes">The file's notes.</param>
    /// <param name="worth">Whether it is worth a line yet.</param>
    /// <param name="message">The line.</param>
    private static void LogOnce(ScreenshotNotes notes, bool worth, string message)
    {
        if (worth && !notes.IsLogged)
        {
            notes.IsLogged = true;
            AppLog.Warn(message);
        }
    }

    /// <summary>Looks through the folders for files that nobody saw, for all who asked until now, and has them imported, the oldest first.</summary>
    /// <returns>A task.</returns>
    private async Task LookForMissedAsync()
    {
        int limit = ListLimit.Effective(source.CatchUpLimit());
        var asked = Interlocked.Exchange(ref owed, []);
        if (asked.IsEmpty || shutdown.IsCancellationRequested)
        {
            return; // at the end the holds stay, and with them what the next start has to do
        }

        // The look's own hold before the others go: at no moment is the mark free to pass what this look has yet to find.
        long hold = ledger.Hold();
        var since = asked.Min(look => look.Since);
        ledger.Place(hold, since.AddTicks(1));
        var (missing, isAll) = Find(since, limit);
        if (missing.Count > 0)
        {
            ledger.Place(hold, missing[0].Stamp.WrittenUtc);
        }

        if (isAll)
        {
            partialLooks = 0;
            foreach (var look in asked)
            {
                ledger.Release(look.Hold);
            }
        }
        else
        {
            // What was seen is imported, and the look stays owed: those who asked are put back, and somebody comes for them.
            foreach (var look in asked)
            {
                ImmutableInterlocked.Push(ref owed, look);
            }

            _ = LookAgainAsync(FolderWatch.PauseAfter(++partialLooks));
        }

        int imported = 0;
        foreach (var (file, stamp) in missing)
        {
            if (shutdown.IsCancellationRequested)
            {
                return; // the hold stays before this file
            }

            ledger.Place(hold, stamp.WrittenUtc);
            await RestAsync().ConfigureAwait(false);

            // One that is not ready goes on by itself, under a hold of its own; nobody else waits for it.
            var turn = await paths.TakeAsync(file.FullName).ConfigureAwait(false);
            imported += turn?.Memo is ScreenshotNotes { IsStored: true } ? 1 : 0;
        }

        if (!shutdown.IsCancellationRequested)
        {
            ledger.Release(hold);
        }

        if (imported > 0)
        {
            AppLog.Info($"Imported {imported} {source.Label}{(imported == 1 ? string.Empty : "s")} saved while BetterClipboard was not watching.");
        }
    }

    /// <summary>Finds what is missing.</summary>
    /// <param name="since">Files written after this time.</param>
    /// <param name="limit">The most to import: the older ones beyond it are left out for good, as if they had been imported.</param>
    /// <returns>The files, the oldest first, and whether every folder could be seen.</returns>
    private (List<(FileInfo File, FileStamp Stamp)> Missing, bool IsAll) Find(DateTimeOffset since, int limit)
    {
        List<FileInfo> files;
        bool isAll;
        try
        {
            (files, isAll) = source.Find(since);
        }
        catch (Exception ex)
        {
            // Out of here it would end the look for good, with its holds left behind.
            AppLog.Warn($"Looking for missed {source.Label}s failed ({ex.GetType().Name}); it is tried again.");
            return ([], false);
        }

        var missing = files.Select(file => (File: file, Stamp: FileStamp.Of(file)))
            .Where(found => !IsAsLeft(found.File.FullName, found.Stamp))
            .Select(found => (found.File, found.Stamp, Answer: ledger.Ask(found.Stamp)))
            .Where(found => found.Answer != LedgerAnswer.DealtWith)
            .OrderBy(found => found.Stamp)
            .ToList();
        int over = missing.Count(found => found.Answer == LedgerAnswer.New) - limit;
        if (over > 0)
        {
            // Those that may be known are not counted: they are only read, to find out.
            var older = missing.Where(found => found.Answer == LedgerAnswer.New).Take(over).ToList();
            ledger.LeaveOut([.. older.Select(found => found.Stamp)]);
            missing = [.. missing.Except(older)];
        }

        return ([.. missing.Select(found => (found.File, found.Stamp))], isAll);
    }

    /// <summary>Asks for the look again after a pause.</summary>
    /// <param name="pause">The pause.</param>
    /// <returns>A task that never faults.</returns>
    private async Task LookAgainAsync(TimeSpan pause)
    {
        await Task.Delay(pause, shutdown.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        looks.Ask();
    }

    /// <summary>Waits until the history may be asked again.</summary>
    /// <returns>A task that never faults.</returns>
    private async Task RestAsync()
    {
        while (!shutdown.IsCancellationRequested && Volatile.Read(ref restUntil) - Environment.TickCount64 is > 0 and var left)
        {
            // In steps: a screenshot that was taken just now and could be stored ends the rest for all.
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(left, 1_000)), shutdown.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
