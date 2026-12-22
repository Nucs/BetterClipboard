using System.Runtime.ExceptionServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Services;

/// <summary>Why the history could not keep something, for the message to the user (<see cref="ClipHistoryService.Trouble"/>).</summary>
/// <param name="Kind">What the failure means.</param>
/// <param name="CopyLost">Whether a copy was dropped for it; <see langword="false"/> when a repair itself did not work out.</param>
/// <param name="Unreadable">
/// Whether nothing of the damaged history can be read any more, so that only a new start (which sets it aside) helps.
/// </param>
/// <param name="NeededBytes">The free room a repair needs and the drive does not have; <see langword="null"/> for any other reason.</param>
public sealed record HistoryTrouble(HistoryFailureKind Kind, bool CopyLost, bool Unreadable = false, long? NeededBytes = null);

/// <summary>
/// What the service does when the history's file fails it (CLAUDE.md §2.89): damage is repaired on the worker and the work that
/// met it runs again, a copy is tried again while a file is held for a moment, and the user hears about what could not be
/// helped.
/// </summary>
/// <remarks>
/// <b>Why here.</b> The worker is the only writer, so nothing changes the history while <see cref="ClipStore.Repair"/> copies it;
/// copies made meanwhile wait in the queue and are stored right after. Until 2026-12-22 every copy whose write touched a
/// damaged page was logged and dropped, for as long as the app ran.
/// </remarks>
public sealed partial class ClipHistoryService
{
    /// <summary>
    /// How many times one run repairs its history. A drive that damages the file again and again is not helped by more, and
    /// every repair writes the whole history once.
    /// </summary>
    private const int MaxRepairs = 3;

    /// <summary>The shortest time between two repairs, so that a file that is damaged again at once cannot keep the worker busy for good.</summary>
    private static readonly TimeSpan RepairInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How many times the drive may fail to read or write before the part it cannot read is treated as damaged. A drive that
    /// woke up slowly or a network share that was gone for a moment fails once or twice.
    /// </summary>
    private const int DriveFailuresBeforeRepair = 5;

    /// <summary>
    /// The pauses before a copy is tried again after a failure that may pass (another program opened the file for a moment).
    /// Together about five seconds; the copies behind it wait that long.
    /// </summary>
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)];

    /// <summary>
    /// How often the copy of the database's first page is renewed while copies arrive (<see cref="ClipStore.KeepFirstPage"/>):
    /// what the file gained after the last time is out of reach, should the first page be damaged.
    /// </summary>
    private static readonly TimeSpan FirstPageInterval = TimeSpan.FromMinutes(30);

    /// <summary>When the copy of the first page was renewed last. Worker thread only.</summary>
    private DateTimeOffset? firstPageKept;

    /// <summary>Repairs of this run, whether they worked out or not. Written by the worker thread.</summary>
    private volatile int repairs;

    /// <summary>When the last repair began. Worker thread only.</summary>
    private DateTimeOffset? lastRepair;

    /// <summary>Failures of the drive since the last repair (<see cref="DriveFailuresBeforeRepair"/>). Any thread, through <see cref="Interlocked"/>.</summary>
    private int driveFailures;

    /// <summary>1 while a repair that a reader asked for waits in the queue. Any thread, through <see cref="Interlocked"/>.</summary>
    private int repairQueued;

    /// <summary>
    /// Raised on the worker thread after a damaged history was repaired, with what was saved and lost. <see cref="Changed"/>
    /// (a reset), <see cref="GroupsChanged"/> and <see cref="ForgottenChanged"/> were raised before it. Same handler rules as
    /// <see cref="Changed"/>.
    /// </summary>
    public event EventHandler<HistoryRepairResult>? Repaired;

    /// <summary>
    /// Raised on the worker thread when a copy could not be kept, or a damaged history not be repaired. It may come with
    /// every copy while the reason lasts: whoever tells the user keeps count. Same handler rules as <see cref="Changed"/>.
    /// </summary>
    public event EventHandler<HistoryTrouble>? Trouble;

    /// <summary>
    /// Reads from the store on the thread pool, beside the queue. A read that meets damage fails like before and asks for a
    /// repair, so that the next one works.
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="read">The read.</param>
    /// <param name="cancellationToken">Cancels the read before it starts.</param>
    /// <returns>The read's result; faults with its exception.</returns>
    private Task<T> ReadAsync<T>(Func<T> read, CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (NoteFailure(ex))
            {
                // Never reached: the filter only takes a look, so the exception goes on exactly as it came.
                throw;
            }
        },
        cancellationToken);

    /// <summary>
    /// Runs one work item on the worker. After a failure that means damage, repairs the history and runs the item once more:
    /// every write of the store is one transaction, so the failed attempt left nothing behind.
    /// </summary>
    /// <typeparam name="T">The item's result.</typeparam>
    /// <param name="work">The item.</param>
    /// <returns>The result of the attempt that worked.</returns>
    /// <exception cref="Exception">Whatever the item threw, when it was not damage or could not be repaired.</exception>
    private async Task<T> RunRepairingAsync<T>(Func<Task<T>> work)
    {
        ExceptionDispatchInfo failure;
        try
        {
            return await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (CountsAsDamage(ex))
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }

        // Down here and never in the filter above: a filter runs before the failed statement's connection is closed, and the
        // repair would wait for that very connection to let go of the file.
        if (!TryRepair(failure.SourceException))
        {
            failure.Throw();
        }

        return await work().ConfigureAwait(false);
    }

    /// <summary>
    /// Stores a live capture, trying again a few times while the history's file cannot be used for a moment: unlike a pin or a
    /// delete, nobody is there to do it again.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <returns>The stored entry, or <see langword="null"/> when it was rejected.</returns>
    /// <exception cref="Exception">Whatever the last attempt threw.</exception>
    private async Task<ClipEntry?> ProcessCapturePatientlyAsync(ClipCapture capture)
    {
        foreach (var delay in RetryDelays)
        {
            try
            {
                return await ProcessCaptureAsync(capture).ConfigureAwait(false);
            }
            catch (Exception ex) when (HistoryFailure.KindOf(ex) == HistoryFailureKind.Held && !CountsAsDamage(ex) && !shutdown.IsCancellationRequested)
            {
                AppLog.Warn($"The history's file cannot be used now ({ex.Message}); trying the copy again in {delay.TotalSeconds:0.##} s.");

                // A connection that was opened while the file was held may only be able to read; a new attempt opens a new one.
                store.CloseIdleConnections();
                await Task.Delay(delay, shutdown.Token).ConfigureAwait(false);
            }
        }

        return await ProcessCaptureAsync(capture).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes note of a failure that work items handle themselves (a read, a step of an import) and queues a repair when it
    /// means damage. Safe on any thread.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Always <see langword="false"/>, so it can stand in an exception filter.</returns>
    private bool NoteFailure(Exception exception)
    {
        if (!CountsAsDamage(exception) || repairs >= MaxRepairs || Interlocked.Exchange(ref repairQueued, 1) != 0)
        {
            return false;
        }

        // Whatever is queued before it may meet the damage first and repair it: then there is nothing left to do.
        int before = repairs;
        bool queued = TryQueue(() =>
        {
            Interlocked.Exchange(ref repairQueued, 0);
            if (repairs == before)
            {
                TryRepair(exception);
            }

            return Task.CompletedTask;
        });
        if (!queued)
        {
            // Shutting down: the next start finds the damage where this one did.
            Interlocked.Exchange(ref repairQueued, 0);
        }

        return false;
    }

    /// <summary>
    /// Whether a failure means that a part of the history's file is damaged. A failure of the drive counts itself: one that
    /// keeps coming means a part the drive cannot read any more (<see cref="DriveFailuresBeforeRepair"/>).
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <returns><see langword="true"/> when a repair is the answer.</returns>
    private bool CountsAsDamage(Exception exception) => exception is SqliteException { SqliteErrorCode: HistoryFailure.InputOutput }
        ? Interlocked.Increment(ref driveFailures) > DriveFailuresBeforeRepair
        : HistoryFailure.KindOf(exception) == HistoryFailureKind.Damaged;

    /// <summary>
    /// Repairs the history on the worker thread (<see cref="ClipStore.Repair"/>), unless this run did so too often or a moment
    /// ago, and tells everyone what changed. Never throws.
    /// </summary>
    /// <param name="cause">The failure that showed the damage, for the log.</param>
    /// <returns><see langword="true"/> when the history is sound again and the failed work is worth another try.</returns>
    private bool TryRepair(Exception cause)
    {
        var now = time.GetUtcNow();
        if (shutdown.IsCancellationRequested || repairs >= MaxRepairs || (lastRepair is { } last && now - last < RepairInterval))
        {
            return false;
        }

        repairs++;
        lastRepair = now;
        AppLog.Error($"The history's file is damaged; repairing it (repair {repairs} of at most {MaxRepairs} in this run).", cause);
        HistoryRepairResult result;
        try
        {
            result = store.Repair(now, progress: null, shutdown.Token);
        }
        catch (Exception ex)
        {
            AppLog.Error("The history could not be repaired; its file is as it was.", ex);
            if (ex is not OperationCanceledException)
            {
                RaiseTrouble(new HistoryTrouble(HistoryFailureKind.Damaged, CopyLost: false, ex is HistoryUnreadableException, (ex as HistoryRepairNeedsRoomException)?.NeededBytes));
            }

            return false;
        }

        AppLog.Warn($"The history was repaired: {result.Describe()}. The damaged file is kept as '{Path.GetFileName(result.DamagedPath)}'.");
        Interlocked.Exchange(ref driveFailures, 0);

        // What this service remembers of the history is read again, and so is everything on screen.
        anyForgotten = null;
        budgetMarkRead = false;
        Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
        FindMissingTabContent();
        RaiseGroupsChanged();
        RaiseForgottenChanged();
        KeepFirstPage(force: true);
        try
        {
            Repaired?.Invoke(this, result);
        }
        catch (Exception ex)
        {
            AppLog.Error("A subscriber of the repair threw.", ex);
        }

        return true;
    }

    /// <summary>
    /// Renews the copy of the database's first page when it is time to (<see cref="FirstPageInterval"/>). Worker thread only.
    /// </summary>
    /// <param name="force">Whether to renew it whatever the time: at the start, after a repair and at the end.</param>
    private void KeepFirstPage(bool force)
    {
        var now = time.GetUtcNow();
        if (force || firstPageKept is not { } last || now - last >= FirstPageInterval)
        {
            // Also when it did not work out: a reader in the way at every copy must not make every copy try again.
            firstPageKept = now;
            store.KeepFirstPage();
        }
    }

    /// <summary>Raises <see cref="Trouble"/>, shielding the worker from subscriber exceptions.</summary>
    /// <param name="trouble">What went wrong.</param>
    private void RaiseTrouble(HistoryTrouble trouble)
    {
        try
        {
            Trouble?.Invoke(this, trouble);
        }
        catch (Exception ex)
        {
            AppLog.Error("A subscriber of the history's trouble threw.", ex);
        }
    }
}
