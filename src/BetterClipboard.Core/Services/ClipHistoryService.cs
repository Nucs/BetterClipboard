using System.Threading.Channels;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Services;

/// <summary>
/// The capture pipeline and the single writer of the history: captures and user mutations are queued
/// and executed one at a time on a background worker; reads go straight to the store on the thread pool.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a single worker.</b> Serializing writes keeps SQLite free of lock contention, gives captures and
/// user actions a total order (a "delete" queued after a capture always wins), and keeps slow work
/// (image decoding, pruning) off both the clipboard listener thread — which must return to its message
/// loop quickly or other clipboard viewers stall — and the UI thread.
/// </para>
/// <para>
/// <b>Failure policy.</b> A failing work item is logged and reported to its awaiter; it never kills the
/// worker. Live captures are fire-and-forget (<see cref="TryEnqueueCapture"/>) so a broken clipboard
/// producer cannot back-pressure the listener. Damage in the history's file is repaired on the worker, and the item that met
/// it runs again (<c>ClipHistoryService.Repair.cs</c>).
/// </para>
/// </remarks>
public sealed partial class ClipHistoryService : IAsyncDisposable
{
    private readonly ClipStore store;
    private readonly IImageAnalyzer? imageAnalyzer;
    private readonly Func<CaptureRules> rulesProvider;
    private readonly TimeProvider time;
    private readonly Channel<Func<Task>> queue = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
    });
    private readonly CancellationTokenSource shutdown = new();
    private Task? worker;

    /// <summary>Work items queued or under way (<see cref="IsBusy"/>). Any thread, through <see cref="Interlocked"/>.</summary>
    private int pendingWork;

    /// <summary>
    /// Whether the "Forget forever" list has entries; <see langword="null"/> = not known yet (read on first
    /// need). Lets the capture path skip fingerprinting entirely while the list is empty — the usual case —
    /// so the feature costs nothing until it is used. Worker thread only: every reader and writer of the
    /// list runs there, so no lock is needed.
    /// </summary>
    private bool? anyForgotten;

    /// <summary>
    /// Creates the service. Call <see cref="Start"/> before enqueueing work.
    /// </summary>
    /// <param name="store">An initialized store.</param>
    /// <param name="imageAnalyzer">Decoder for image thumbnails; <see langword="null"/> stores images without thumbnails.</param>
    /// <param name="rulesProvider">Returns the current rules; invoked per capture on the worker thread, so it must be thread-safe and cheap.</param>
    /// <param name="time">Clock (inject a fake in tests); defaults to <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="rulesProvider"/> is <see langword="null"/>.</exception>
    public ClipHistoryService(ClipStore store, IImageAnalyzer? imageAnalyzer, Func<CaptureRules> rulesProvider, TimeProvider? time = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.imageAnalyzer = imageAnalyzer;
        this.rulesProvider = rulesProvider ?? throw new ArgumentNullException(nameof(rulesProvider));
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Raised after every change, on the worker thread. Handlers must be quick and must not block on
    /// further service calls (that would deadlock the single worker); marshal to the UI and return.
    /// </summary>
    public event EventHandler<ClipChangedEventArgs>? Changed;

    /// <summary>
    /// Raised on the worker thread after the set of groups or a group's name, icon or item count changed.
    /// Membership changes also raise <see cref="Changed"/> (<see cref="ClipChangeKind.Updated"/>) for each
    /// affected entry, so a card can update its group badges in place.
    /// </summary>
    public event EventHandler? GroupsChanged;

    /// <summary>
    /// Raised on the worker thread after the "Forget forever" list changed: an entry was added, allowed again,
    /// or kept out another copy (its counter moved). Same handler rules as <see cref="Changed"/>.
    /// </summary>
    public event EventHandler? ForgottenChanged;

    /// <summary>The underlying store (for read-only diagnostics such as the database path).</summary>
    public ClipStore Store => store;

    /// <summary>
    /// Whether any write is queued or under way. An exit gives the queue only a few seconds, so whoever may choose the moment
    /// (the silent restart) waits until this is <see langword="false"/>; a lowered limit can delete for half a minute.
    /// </summary>
    public bool IsBusy => Volatile.Read(ref pendingWork) > 0;

    /// <summary>
    /// Starts the background worker. Idempotent.
    /// </summary>
    public void Start() => worker ??= Task.Run(RunAsync);

    /// <summary>
    /// Queues a live capture without waiting (used by the clipboard listener).
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <returns><see langword="false"/> only after shutdown began.</returns>
    public bool TryEnqueueCapture(ClipCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        return TryQueue(async () =>
        {
            try
            {
                await RunRepairingAsync(() => ProcessCapturePatientlyAsync(capture)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                AppLog.Warn("A clipboard capture was not stored: BetterClipboard is closing.");
            }
            catch (Exception ex)
            {
                AppLog.Error("Failed to store a clipboard capture.", ex);
                RaiseTrouble(new HistoryTrouble(HistoryFailure.KindOf(ex), CopyLost: true));
            }
        });
    }

    /// <summary>
    /// Queues a capture (live or imported) and waits until it has been stored or rejected.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <returns>
    /// The stored entry, or <see langword="null"/> when the rules or classification rejected it, or its content
    /// was forgotten forever (<see cref="ForgetAsync"/>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="capture"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">Persisting failed.</exception>
    public Task<ClipEntry?> AddAsync(ClipCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        return EnqueueAsync(() => ProcessCaptureAsync(capture));
    }

    /// <summary>
    /// Imports a batch (e.g. Windows' current history) in one queue slot and raises a single
    /// <see cref="ClipChangeKind.Reset"/> when anything changed, instead of one event per item.
    /// </summary>
    /// <remarks>
    /// A batch with captures of Windows' own history brings each Windows pin over once (<see cref="WindowsPinLedger"/>):
    /// content an earlier import brought over is left as the user keeps it here, pinned, unpinned or deleted. The ledger is
    /// read before the first capture and written after the last one; a batch without Windows captures (Win+R's list)
    /// neither reads nor writes it.
    /// </remarks>
    /// <param name="captures">Captures with an import <see cref="ClipCapture.Origin"/>.</param>
    /// <returns>How many new entries were created.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="captures"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> ImportAsync(IReadOnlyList<ClipCapture> captures)
    {
        ArgumentNullException.ThrowIfNull(captures);
        return EnqueueAsync(async () =>
        {
            // Read on the worker, so no other write can slip between the ledger and the captures it decides about.
            var windowsPins = captures.Any(capture => IsFromWindowsHistory(capture.Origin))
                ? WindowsPinLedger.Parse(store.GetStateValue(WindowsPinLedger.StateName))
                : null;
            int created = 0;
            bool anyChange = false;
            foreach (var capture in captures)
            {
                try
                {
                    var result = await StoreAsync(capture, raiseEvents: false, windowsPins).ConfigureAwait(false);
                    if (result is not null)
                    {
                        created += result.IsNew ? 1 : 0;
                        anyChange |= result.Changed;
                    }
                }
                catch (Exception ex) when (HistoryFailure.KindOf(ex) != HistoryFailureKind.Damaged)
                {
                    // One unreadable Windows item must not abort the rest of the import. Damage in the history itself does: it
                    // is repaired first, and the whole batch comes again (items stored before it are met as duplicates).
                    AppLog.Error("Failed to import one clipboard item.", ex);
                }
            }

            if (windowsPins is not null)
            {
                SaveWindowsPins(windowsPins);
            }

            if (anyChange)
            {
                ApplyRetention(rulesProvider().Retention);
                Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));

                // The batch raised no event per entry: a tab that had nothing may have something now (the first import
                // of Windows' Win+R list fills the Run tab this way).
                FindMissingTabContent();
            }

            return created;
        });
    }

    /// <summary>
    /// Pins or unpins an entry.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="pinned">New pin state.</param>
    /// <returns>A task completing after the change is persisted.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task SetPinnedAsync(long id, bool pinned) => EnqueueAsync(() =>
    {
        if (store.SetPinned(id, pinned, time.GetUtcNow()) && store.GetEntry(id) is { } entry)
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
        }

        return Task.FromResult(true);
    });

    /// <summary>
    /// Pins or unpins several entries in one step (<see cref="ClipStore.SetPinnedEach"/>):
    /// the cards selected in the panel.
    /// </summary>
    /// <param name="ids">Entry ids; ids of entries that are gone are skipped.</param>
    /// <param name="pinned">New pin state.</param>
    /// <returns>How many entries have that state now; each was announced like a single one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The write failed; no entry was changed.</exception>
    public Task<int> SetPinnedEachAsync(IReadOnlyList<long> ids, bool pinned)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return EnqueueAsync(() =>
        {
            var changed = store.SetPinnedEach(ids, pinned, time.GetUtcNow());
            foreach (var entry in changed)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
            }

            return Task.FromResult(changed.Count);
        });
    }

    /// <summary>
    /// Marks an entry as just pasted from history (moves it to the top).
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <returns>A task completing after the change is persisted.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task MarkUsedAsync(long id) => EnqueueAsync(() =>
    {
        if (store.Touch(id, time.GetUtcNow()) && store.GetEntry(id) is { } entry)
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
        }

        return Task.FromResult(true);
    });

    /// <summary>
    /// Marks several entries as used together: they move to the top in one change and keep the order they had among
    /// themselves (<see cref="ClipStore.Touch(IReadOnlyList{long}, DateTimeOffset)"/>). One after the other they would also
    /// end up on top, in the order they were used, and any copy made meanwhile among them.
    /// </summary>
    /// <remarks>
    /// Every entry is announced on its own (<see cref="ClipChangeKind.Updated"/>, the one used longest ago first), never as a
    /// <see cref="ClipChangeKind.Reset"/>: a panel that stays open after a paste updates its cards in place and does not move
    /// under the mouse.
    /// </remarks>
    /// <param name="ids">Entry ids, in any order; one that was deleted meanwhile is passed over.</param>
    /// <returns>A task completing after the change is persisted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task MarkUsedAsync(IReadOnlyList<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return EnqueueAsync(() =>
        {
            foreach (long id in store.Touch(ids, time.GetUtcNow()))
            {
                if (store.GetEntry(id) is { } entry)
                {
                    Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
                }
            }

            return Task.FromResult(true);
        });
    }

    /// <summary>
    /// Deletes an entry (and tombstones it against re-import).
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <returns>A task completing after the deletion is persisted.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task DeleteAsync(long id) => EnqueueAsync(() =>
    {
        if (store.Delete(id, time.GetUtcNow()))
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: id));
        }

        return Task.FromResult(true);
    });

    /// <summary>
    /// Deletes several entries in one step (<see cref="ClipStore.DeleteEach"/>): the cards
    /// selected in the panel.
    /// </summary>
    /// <param name="ids">Entry ids; ids of entries that are gone are skipped.</param>
    /// <returns>How many entries were deleted; each was announced like a single one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The write failed; no entry was deleted.</exception>
    public Task<int> DeleteEachAsync(IReadOnlyList<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return EnqueueAsync(() =>
        {
            var deleted = store.DeleteEach(ids, time.GetUtcNow());
            foreach (long id in deleted)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: id));
            }

            return Task.FromResult(deleted.Count);
        });
    }

    /// <summary>
    /// Forgets an entry forever through the worker: it and its stored look-alikes are deleted, and its content
    /// is never recorded again — from any app, ShareX, <c>bclip put</c> or Windows' history — until the user
    /// allows it again (<see cref="AllowAgainAsync"/>).
    /// </summary>
    /// <remarks>
    /// Queued like every write, so a copy of the same content that arrives right after the click is kept out
    /// (it is processed after this). Raises <see cref="ClipChangeKind.Removed"/> for each deleted entry and
    /// <see cref="ForgottenChanged"/>. Pins and groups do not protect the entry: this is an explicit request.
    /// </remarks>
    /// <param name="id">Entry id.</param>
    /// <returns>What was forgotten and deleted, or <see langword="null"/> when the entry no longer exists.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<ForgetResult?> ForgetAsync(long id) => EnqueueAsync(() =>
    {
        var result = store.Forget(id, time.GetUtcNow());
        if (result is not null)
        {
            anyForgotten = true;
            foreach (var removedId in result.RemovedIds)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: removedId));
            }

            RaiseForgottenChanged();

            // Content-free, like every log line: how many entries went, never what they held.
            AppLog.Info($"Forgot an item forever ({result.RemovedIds.Count} history entr{(result.RemovedIds.Count == 1 ? "y" : "ies")} deleted).");
        }

        return Task.FromResult(result);
    });

    /// <summary>
    /// Forgets a file list forever by its paths, stored or not (the Everything tab's picks): it is kept out of the
    /// history from now on, and a stored copy is deleted (see <see cref="ClipStore.ForgetFiles"/>). Through the
    /// worker, so a copy queued right after this is processed after it and kept out.
    /// </summary>
    /// <param name="paths">The files.</param>
    /// <param name="sourceAppName">Where they were seen (Settings' list shows it), or <see langword="null"/>.</param>
    /// <returns>The list entry and the deleted entry ids.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="paths"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The write failed.</exception>
    public Task<ForgetResult> ForgetFilesAsync(IReadOnlyList<string> paths, string? sourceAppName)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        return EnqueueAsync(() =>
        {
            var result = store.ForgetFiles(paths, sourceAppName, time.GetUtcNow());
            anyForgotten = true;
            foreach (var removedId in result.RemovedIds)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: removedId));
            }

            RaiseForgottenChanged();

            // Content-free: counts only, never the paths.
            AppLog.Info($"Forgot {paths.Count} file{(paths.Count == 1 ? string.Empty : "s")} forever ({result.RemovedIds.Count} history entr{(result.RemovedIds.Count == 1 ? "y" : "ies")} deleted).");
            return Task.FromResult(result);
        });
    }

    /// <summary>
    /// Forgets a text forever, stored or not (the shell tabs' live commands): it is kept out of the history from now
    /// on, and stored copies and their look-alikes are deleted (see <see cref="ClipStore.ForgetText"/>). Through the
    /// worker, so a copy queued right after this is processed after it and kept out.
    /// </summary>
    /// <param name="text">The text, as it would be stored (e.g. <see cref="Shells.ShellCommand.ClipboardText"/>).</param>
    /// <param name="sourceAppName">Where it was seen (Settings' list shows it), or <see langword="null"/>.</param>
    /// <returns>The list entry and the deleted entry ids.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is null, empty or only whitespace.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The write failed.</exception>
    public Task<ForgetResult> ForgetTextAsync(string text, string? sourceAppName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return EnqueueAsync(() =>
        {
            var result = store.ForgetText(text, sourceAppName, time.GetUtcNow());
            anyForgotten = true;
            foreach (var removedId in result.RemovedIds)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Removed, entryId: removedId));
            }

            RaiseForgottenChanged();

            // Content-free: counts only, never the text.
            AppLog.Info($"Forgot a command forever ({result.RemovedIds.Count} history entr{(result.RemovedIds.Count == 1 ? "y" : "ies")} deleted).");
            return Task.FromResult(result);
        });
    }

    /// <summary>
    /// Reads the "Forget forever" list on the thread pool (most recently forgotten first).
    /// </summary>
    /// <returns>The entries.</returns>
    public Task<IReadOnlyList<ForgottenItem>> GetForgottenAsync() => ReadAsync(store.GetForgotten);

    /// <summary>
    /// Which of the given "Forget forever" fingerprints are on the list, read on the thread pool. Used for content
    /// that is shown without being stored (the Everything tab's live picks), so something the user forgot never
    /// comes back through a side door.
    /// </summary>
    /// <param name="fingerprints">
    /// Fingerprints to look up (<see cref="ForgetFingerprint"/>; for a file list its content hash,
    /// <see cref="ContentHasher.ForFiles"/>). Duplicates are fine.
    /// </param>
    /// <returns>The forgotten ones; empty right away (no lookup at all) while the list itself is empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fingerprints"/> is <see langword="null"/>.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">Reading the store failed.</exception>
    /// <remarks>
    /// One query per 500 fingerprints (<see cref="ClipStore.FindForgotten"/>). Until 2026-11-21 each fingerprint opened a
    /// connection of its own, which was fine for the at most 700 commands or 200 picks a tab then asked about; the tabs show
    /// every row since (CLAUDE.md §2.62), thousands for a long PowerShell history.
    /// </remarks>
    public Task<IReadOnlySet<string>> FindForgottenAsync(IReadOnlyCollection<string> fingerprints)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        return ReadAsync<IReadOnlySet<string>>(() =>
            fingerprints.Count == 0 || store.CountForgotten() == 0
                ? new HashSet<string>(StringComparer.Ordinal)
                : store.FindForgotten(fingerprints));
    }

    /// <summary>
    /// "Allow again": takes one entry off the "Forget forever" list, so its content is recorded again from its
    /// next copy (nothing deleted comes back).
    /// </summary>
    /// <param name="forgottenId">The list entry id (<see cref="ForgottenItem.Id"/>).</param>
    /// <returns>Whether the entry existed.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<bool> AllowAgainAsync(long forgottenId) => EnqueueAsync(() =>
    {
        bool removed = store.RemoveForgotten(forgottenId);
        if (removed)
        {
            // Other entries may remain; the next capture recounts.
            anyForgotten = null;
            RaiseForgottenChanged();
        }

        return Task.FromResult(removed);
    });

    /// <summary>"Allow all again": empties the "Forget forever" list.</summary>
    /// <returns>How many entries were removed.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> AllowAllAgainAsync() => EnqueueAsync(() =>
    {
        int removed = store.ClearForgotten();
        anyForgotten = false;
        if (removed > 0)
        {
            RaiseForgottenChanged();
        }

        return Task.FromResult(removed);
    });

    /// <summary>
    /// Clears history.
    /// </summary>
    /// <param name="includePinned"><see langword="false"/> keeps pinned entries (Win+V "Clear all" semantics).</param>
    /// <returns>The number of deleted entries.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> ClearAsync(bool includePinned) => EnqueueAsync(() =>
    {
        var now = time.GetUtcNow();
        int removed = includePinned ? store.ClearAll(now) : store.ClearUnpinned(now);
        Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
        return Task.FromResult(removed);
    });

    /// <summary>
    /// Applies the current retention rules immediately (e.g. after the user lowered a limit).
    /// </summary>
    /// <returns>The number of pruned entries.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> PruneAsync() => EnqueueAsync(() =>
    {
        int removed = ApplyRetention(rulesProvider().Retention);
        if (removed > 0)
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
        }

        return Task.FromResult(removed);
    });

    /// <summary>
    /// Reads a page of history on the thread pool (does not wait behind queued writes).
    /// </summary>
    /// <param name="query">The page request.</param>
    /// <param name="cancellationToken">
    /// Cancels a superseded query (e.g. while the user types): before it runs, and — for a search with
    /// <see cref="ClipQuery.SearchOptions"/>, which may scan every entry — at the next entry it tests.
    /// </param>
    /// <returns>The entries.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled before or during the query.</exception>
    /// <exception cref="SearchPatternException">The query is a regular expression that does not parse.</exception>
    /// <exception cref="SearchTooSlowException">The regular expression ran out of time on an entry (backtracking engine only).</exception>
    public Task<IReadOnlyList<ClipEntry>> QueryAsync(ClipQuery query, CancellationToken cancellationToken = default) =>
        ReadAsync(() => store.Query(query, cancellationToken), cancellationToken);

    /// <summary>
    /// Reads one entry on the thread pool (does not wait behind queued writes).
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <returns>The entry, or <see langword="null"/> when it does not exist.</returns>
    public Task<ClipEntry?> GetEntryAsync(long id) => ReadAsync(() => store.GetEntry(id));

    /// <summary>
    /// Reads several entries on the thread pool, to find out which of them are still there and what they are now, after a change
    /// that named none of them (<see cref="ClipChangeKind.Reset"/>).
    /// </summary>
    /// <param name="ids">Entry ids.</param>
    /// <returns>The entries that exist, in the order asked; the others are left out.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="ids"/> is <see langword="null"/>.</exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The read failed.</exception>
    public Task<IReadOnlyList<ClipEntry>> GetEntriesAsync(IReadOnlyList<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ReadAsync<IReadOnlyList<ClipEntry>>(() => [.. ids.Select(store.GetEntry).OfType<ClipEntry>()]);
    }

    /// <summary>
    /// Reads the search text of the most recent entries on the thread pool, for regular-expression
    /// scans (see <see cref="ClipStore.GetSearchTexts"/> for what the text contains and where it is cut).
    /// </summary>
    /// <param name="filter">The slice to scan.</param>
    /// <param name="limit">Most recent entries to scan.</param>
    /// <returns>(Id, Text) pairs, most recently used first.</returns>
    public Task<IReadOnlyList<(long Id, string Text)>> GetSearchTextsAsync(ClipFilter filter, int limit) =>
        ReadAsync(() => store.GetSearchTexts(filter, limit));

    /// <summary>
    /// Loads an entry's payloads on the thread pool.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <returns>The formats in replay order (empty if the entry is gone).</returns>
    public Task<IReadOnlyList<ClipFormatData>> GetFormatsAsync(long id) => ReadAsync(() => store.GetFormats(id));

    /// <summary>
    /// Loads one payload of an entry on the thread pool: the first of <paramref name="names"/> it stores, in the order given
    /// (see <see cref="ClipStore.GetFirstFormat"/>). Only that payload is read, never the others next to it.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="names">Format names, most wanted first.</param>
    /// <returns>The payload, or <see langword="null"/> when the entry stores none of them or is gone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="names"/> is <see langword="null"/>.</exception>
    public Task<ClipFormatData?> GetFirstFormatAsync(long id, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return ReadAsync(() => store.GetFirstFormat(id, names));
    }

    /// <summary>
    /// Loads an entry's thumbnail on the thread pool.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <returns>PNG bytes or <see langword="null"/>.</returns>
    public Task<byte[]?> GetThumbnailAsync(long id) => ReadAsync(() => store.GetThumbnail(id));

    /// <summary>
    /// Reads aggregate statistics on the thread pool.
    /// </summary>
    /// <returns>The statistics.</returns>
    public Task<StoreStats> GetStatsAsync() => ReadAsync(store.GetStats);

    /// <summary>
    /// Reads aggregate statistics on the thread pool, counting the entries the panel leaves out for the tabs hidden with
    /// their rows (<see cref="StoreStats.HiddenCount"/>, for the footer's "· N hidden"), without the sizes
    /// (<see cref="StoreStats.TotalBytes"/> is 0): those are the one number that takes longer the more there is, and the
    /// panel asks after every copy.
    /// </summary>
    /// <param name="hiddenRows">The tabs hidden with their rows; copied here, so the caller may change its list afterwards.</param>
    /// <returns>The statistics.</returns>
    public Task<StoreStats> GetStatsAsync(IReadOnlyList<ClipFilter>? hiddenRows)
    {
        // Copied on the caller's thread: the pool runs the read later, and the caller's list may change meanwhile.
        var tabs = hiddenRows?.ToArray();
        return ReadAsync(() => store.GetStats(tabs, withBytes: false));
    }

    /// <summary>
    /// Reads integration state kept with this history (see <see cref="ClipStore.GetStateValue"/>) on the
    /// thread pool.
    /// </summary>
    /// <param name="name">State name.</param>
    /// <returns>The value, or <see langword="null"/> when never set.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid state name.</exception>
    public Task<string?> GetStateValueAsync(string name) => ReadAsync(() => store.GetStateValue(name));

    /// <summary>
    /// Writes integration state through the worker, like every other write, so it is serialized with the
    /// captures it describes (a "last handled" marker never overtakes the capture it marks).
    /// </summary>
    /// <param name="name">State name.</param>
    /// <param name="value">The value.</param>
    /// <returns>A task completing once written.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid state name.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task SetStateValueAsync(string name, string value) => EnqueueAsync(() =>
    {
        store.SetStateValue(name, value);
        return Task.FromResult(true);
    });

    /// <summary>
    /// Reads all groups (column order, with item counts) on the thread pool.
    /// </summary>
    /// <returns>The groups.</returns>
    public Task<IReadOnlyList<ClipGroup>> GetGroupsAsync() => ReadAsync(store.GetGroups);

    /// <summary>
    /// Counts the entries in at least one of several groups on the thread pool (see <see cref="ClipStore.CountInGroups"/>):
    /// the footer of a view that merges groups, where an entry in two of them must count once.
    /// </summary>
    /// <param name="groupIds">Group ids (unknown ones count nothing). The list is copied before the pool reads it.</param>
    /// <returns>The number of distinct entries; 0 for no ids.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="groupIds"/> is <see langword="null"/>.</exception>
    public Task<long> CountInGroupsAsync(IReadOnlyCollection<long> groupIds)
    {
        ArgumentNullException.ThrowIfNull(groupIds);

        // Copied on the caller's thread: the caller may hand over a list it keeps changing (the panel's selection).
        long[] ids = [.. groupIds];
        return ReadAsync(() => store.CountInGroups(ids));
    }

    /// <summary>
    /// Creates a group through the worker.
    /// </summary>
    /// <param name="name">Display name (trimmed; 1–<see cref="ClipGroup.MaxNameLength"/> characters).</param>
    /// <param name="glyph">Icon character (see <see cref="ClipGroup.IsValidGlyph"/>).</param>
    /// <returns>The new group.</returns>
    /// <exception cref="ArgumentException">Invalid name or glyph.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<ClipGroup> CreateGroupAsync(string name, string glyph) => EnqueueAsync(() =>
    {
        var group = store.CreateGroup(name, glyph, time.GetUtcNow());
        RaiseGroupsChanged();
        return Task.FromResult(group);
    });

    /// <summary>
    /// Renames a group and/or changes its icon (<see langword="null"/> keeps that part).
    /// </summary>
    /// <param name="id">Group id.</param>
    /// <param name="name">New name, or <see langword="null"/>.</param>
    /// <param name="glyph">New icon, or <see langword="null"/>.</param>
    /// <returns>Whether the group exists.</returns>
    /// <exception cref="ArgumentException">Invalid name or glyph.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<bool> UpdateGroupAsync(long id, string? name, string? glyph) => EnqueueAsync(() =>
    {
        bool exists = store.UpdateGroup(id, name, glyph);
        if (exists)
        {
            RaiseGroupsChanged();
        }

        return Task.FromResult(exists);
    });

    /// <summary>
    /// Deletes a group; its items stay (those in no other group re-enter retention from now).
    /// </summary>
    /// <param name="id">Group id.</param>
    /// <returns>How many items were in it.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> DeleteGroupAsync(long id) => EnqueueAsync(() =>
    {
        var members = store.DeleteGroup(id, time.GetUtcNow());

        // Every former member's badges changed: one reset instead of an event per card.
        Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
        RaiseGroupsChanged();
        return Task.FromResult(members.Count);
    });

    /// <summary>
    /// Adds entries to a group (e.g. cards dropped on its icon). Entries already in it are skipped.
    /// </summary>
    /// <param name="clipIds">Entry ids.</param>
    /// <param name="groupId">Group id.</param>
    /// <returns>How many memberships were added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clipIds"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<int> AddToGroupAsync(IReadOnlyList<long> clipIds, long groupId)
    {
        ArgumentNullException.ThrowIfNull(clipIds);
        return EnqueueAsync(() =>
        {
            var now = time.GetUtcNow();
            int added = 0;
            foreach (var clipId in clipIds.Distinct())
            {
                if (store.AddToGroup(clipId, groupId, now) && store.GetEntry(clipId) is { } entry)
                {
                    added++;
                    Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
                }
            }

            if (added > 0)
            {
                RaiseGroupsChanged();
            }

            return Task.FromResult(added);
        });
    }

    /// <summary>
    /// Takes an entry out of a group; when it was its last group, it re-enters retention with a fresh clock.
    /// </summary>
    /// <param name="clipId">Entry id.</param>
    /// <param name="groupId">Group id.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    public Task<GroupRemoval> RemoveFromGroupAsync(long clipId, long groupId) => EnqueueAsync(() =>
    {
        var removal = store.RemoveFromGroup(clipId, groupId, time.GetUtcNow());
        if (removal.Removed)
        {
            if (store.GetEntry(clipId) is { } entry)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, entry));
            }

            RaiseGroupsChanged();
        }

        return Task.FromResult(removal);
    });

    /// <summary>
    /// Stops accepting work, drains what is already queued (so no capture is lost on exit) and stops the worker.
    /// </summary>
    /// <returns>A task completing when the worker has finished.</returns>
    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        if (worker is not null)
        {
            // Give queued captures a bounded chance to persist; then cancel whatever is still running.
            var finished = await Task.WhenAny(worker, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
            if (finished != worker)
            {
                await shutdown.CancelAsync().ConfigureAwait(false);
            }

            try
            {
                await worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the drain timed out.
            }
        }

        shutdown.Dispose();
    }

    /// <summary>
    /// Worker loop: first looks up which of the tabs that show only with something in them have it
    /// (<see cref="HasRunHistory"/>, <see cref="HasSnippingImages"/>), then executes queued work items strictly in order. Renews
    /// the copy of the database's first page at its start, from time to time and at its end.
    /// </summary>
    /// <returns>A task completing when the queue is completed and drained, or cancelled.</returns>
    private async Task RunAsync()
    {
        // Before the first work item, so every change after it starts from a known answer (logs its own failures).
        FindMissingTabContent();
        KeepFirstPage(force: true);

        await foreach (var work in queue.Reader.ReadAllAsync(shutdown.Token).ConfigureAwait(false))
        {
            // Work items capture their own exceptions (see EnqueueAsync/TryEnqueueCapture); this catch is
            // the last line of defense that keeps the worker alive.
            try
            {
                await work().ConfigureAwait(false);
                KeepFirstPage(force: false);
            }
            catch (Exception ex)
            {
                AppLog.Error("History worker item failed.", ex);
            }
            finally
            {
                Interlocked.Decrement(ref pendingWork);
            }
        }

        // Everything queued is stored: what this run added is on the page now.
        KeepFirstPage(force: true);
    }

    /// <summary>Queues one work item for the worker and counts it as pending until it has run.</summary>
    /// <param name="work">The item; it handles its own failures.</param>
    /// <returns><see langword="false"/> only after shutdown began: the item never runs then.</returns>
    private bool TryQueue(Func<Task> work)
    {
        // Counted first: the worker may have run the item, and taken it off the count, before the write returns.
        Interlocked.Increment(ref pendingWork);
        if (queue.Writer.TryWrite(work))
        {
            return true;
        }

        Interlocked.Decrement(ref pendingWork);
        return false;
    }

    /// <summary>Queues <paramref name="work"/> and returns a task for its result.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="work">The work to run on the worker.</param>
    /// <returns>The result task; faults with the work's exception.</returns>
    /// <exception cref="InvalidOperationException">The service is shutting down.</exception>
    private Task<T> EnqueueAsync<T>(Func<Task<T>> work)
    {
        // RunContinuationsAsynchronously: never resume awaiters inline on the worker thread, or a caller
        // awaiting inside a UI continuation could end up executing on — and blocking — the worker.
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = TryQueue(async () =>
        {
            try
            {
                completion.TrySetResult(await RunRepairingAsync(work).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                AppLog.Error("History operation failed.", ex);
                completion.TrySetException(ex);
            }
        });

        return queued ? completion.Task : Task.FromException<T>(new InvalidOperationException("The history service is shutting down."));
    }

    /// <summary>Runs the full capture path for one capture and raises its event.</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>The stored entry, or <see langword="null"/> when rejected.</returns>
    private async Task<ClipEntry?> ProcessCaptureAsync(ClipCapture capture)
    {
        var result = await StoreAsync(capture, raiseEvents: true).ConfigureAwait(false);
        return result?.Entry;
    }

    /// <summary>
    /// Applies rules, classifies, analyzes, checks the "Forget forever" list, persists and (optionally) prunes
    /// and raises events.
    /// </summary>
    /// <param name="capture">The capture.</param>
    /// <param name="raiseEvents">Whether to raise per-item events (false inside batch imports).</param>
    /// <param name="windowsPins">
    /// The batch's ledger of Windows pins already brought over (<see cref="ImportAsync"/>), or <see langword="null"/> outside
    /// an import of Windows' history.
    /// </param>
    /// <returns>
    /// The upsert result, or <see langword="null"/> when rejected (rules, classification, text that is only whitespace,
    /// forgotten, a suppressed import, or content of a Windows pin that the ledger leaves as the user keeps it).
    /// </returns>
    private async Task<UpsertResult?> StoreAsync(ClipCapture capture, bool raiseEvents, WindowsPinLedger? windowsPins = null)
    {
        var rules = rulesProvider();

        // A ShareX screenshot or a Win+R run is a new event like a live copy, so "pause capturing" covers it too —
        // the user pausing for privacy expects nothing new to be recorded, whatever the channel. The commands
        // Windows already remembered (RunDialogHistory) are an import, like Windows' own clipboard history. A file
        // pasted, copied or kept from the Everything tab is a new event too: pause means nothing new is recorded. So is
        // a command pasted, copied or kept from a shell tab (Pwsh, Cmd), and a prompt from a prompt tab (Claude, Codex). A
        // screenshot Snipping Tool or Win+PrtScn just saved is a new event exactly like a ShareX one. So are a file just opened
        // in Notepad++ and a Notepad++ tab's new text.
        bool isNewEvent = capture.Origin is ClipOrigin.Captured or ClipOrigin.ShareX or ClipOrigin.RunDialog or ClipOrigin.Everything
            or ClipOrigin.PowerShell or ClipOrigin.Cmd or ClipOrigin.ClaudeCode or ClipOrigin.Codex or ClipOrigin.WindowsScreenshot
            or ClipOrigin.NotepadPlusPlusFile or ClipOrigin.NotepadPlusPlusTab;
        if (isNewEvent && rules.IsPaused)
        {
            return null;
        }

        if (rules.IsIgnored(capture.Source))
        {
            AppLog.Info($"Skipped a copy from ignored app '{capture.Source!.ProcessName}'.");
            return null;
        }

        // A picture file comes as its PNG and as the same picture uncompressed: 66 MB for two 4K screens side by side, whose
        // PNG has a few. Counted together they would keep such a screenshot out of the history.
        if (capture.TotalBytes > rules.MaxItemBytes && capture.WithoutBitmapTwin() is { } smaller && smaller.TotalBytes <= rules.MaxItemBytes)
        {
            AppLog.Info($"Kept a {capture.TotalBytes:N0}-byte picture without its uncompressed bitmap ({smaller.TotalBytes:N0} bytes; limit {rules.MaxItemBytes:N0}).");
            capture = smaller;
        }

        if (capture.TotalBytes > rules.MaxItemBytes)
        {
            AppLog.Info($"Skipped a {capture.TotalBytes:N0}-byte copy (limit {rules.MaxItemBytes:N0}).");
            return null;
        }

        var classified = ContentClassifier.Classify(capture);
        if (classified is null ||
            (classified.Kind == ClipKind.Image && !rules.CaptureImages) ||
            (classified.Kind == ClipKind.Files && !rules.CaptureFiles))
        {
            return null;
        }

        // A copy that is only whitespace (a stray space, a tab, an empty line) is not kept, from any channel: shown as
        // "(whitespace · 1 char)" it is easy to miss, and once used it sits right under the newest copy, where ↓ lands
        // (ContentClassifier.IsWhitespaceOnly). It stays on the clipboard. Logged for new events only, content-free:
        // Windows' history offers the same blank item again at every start.
        if (ContentClassifier.IsWhitespaceOnly(classified, capture))
        {
            if (isNewEvent)
            {
                AppLog.Info("Skipped a copy that is only whitespace.");
            }

            return null;
        }

        ImageAnalysis? image = null;
        if (classified.Kind == ClipKind.Image && imageAnalyzer is not null)
        {
            try
            {
                image = await imageAnalyzer.AnalyzeAsync(capture, shutdown.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A corrupt bitmap only costs us the thumbnail; the clip itself is still worth keeping.
                AppLog.Warn($"Image analysis failed: {ex.Message}");
            }

            // Identify images by pixels, not encoding: the same picture as DIB (live copy) and as PNG
            // (Windows-history import, browsers) must collapse into one entry.
            if (image?.PixelHash is { } pixelHash)
            {
                classified = classified with { ContentHash = pixelHash };
            }
        }

        // "Forget forever" applies to every channel, imports included: the user asked never to keep this
        // content, wherever it comes from. It comes after image analysis because an image's fingerprint is its
        // pixel hash (the same picture as DIB or PNG), and before Upsert so nothing is written — not even a
        // bumped duplicate. While the list is empty (almost always), no fingerprint is computed at all.
        anyForgotten ??= store.CountForgotten() > 0;
        if (anyForgotten.Value)
        {
            var fingerprint = ForgetFingerprint.Of(classified);
            if (store.IsForgotten(fingerprint))
            {
                // Only new events count as "kept out" (and are logged, content-free): Windows' history offers
                // the same old item again at every start, which is not a new copy.
                if (isNewEvent && store.RecordForgottenBlock(fingerprint, capture.CapturedAtUtc))
                {
                    AppLog.Info("Skipped a copy that was forgotten forever.");
                    RaiseForgottenChanged();
                }

                return null;
            }
        }

        // Windows keeps its pins for good and offers them at every import: each comes over once, and from then on the
        // user's pin, unpin or delete here stands (WindowsPinLedger). After the forget check on purpose: forgotten content
        // is never recorded as brought over, so "Allow again" lets its Windows pin come over once more.
        string? newWindowsPin = null;
        if (windowsPins is not null && IsFromWindowsHistory(capture.Origin))
        {
            var hash = classified.ContentHash;
            if (capture.Pin)
            {
                if (windowsPins.Decide(hash, store.FindPinnedState(hash)) == WindowsPinDecision.LeaveAsIs)
                {
                    return null;
                }

                newWindowsPin = hash;
            }
            else if (windowsPins.WasBroughtOver(hash))
            {
                // The same content arriving unmarked (a WinRT item whose timestamp missed its pin's) must not bring back
                // an entry the user deleted here either.
                return null;
            }
        }

        // New events (live copies, ShareX screenshots, Win+R runs) move an existing duplicate to the top — ShareX
        // often copied the same screenshot to the clipboard a moment earlier, and the pixel hash merges the two.
        UpsertResult? result;
        try
        {
            result = store.Upsert(capture, classified, image, bumpIfExists: isNewEvent);
        }
        catch when (newWindowsPin is not null)
        {
            // Decide recorded the pin as brought over; storing it failed, so the next import must meet it as new again.
            windowsPins!.Withdraw(newWindowsPin);
            throw;
        }

        if (result is null || !raiseEvents)
        {
            return result;
        }

        if (result.IsNew)
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Added, result.Entry));
            if (ApplyRetention(rules.Retention) > 0)
            {
                Raise(new ClipChangedEventArgs(ClipChangeKind.Reset));
            }
        }
        else if (result.Changed)
        {
            Raise(new ClipChangedEventArgs(ClipChangeKind.Updated, result.Entry));
        }

        return result;
    }

    /// <summary>Raises <see cref="Changed"/>, isolating the worker from subscriber exceptions.</summary>
    /// <param name="args">The event data.</param>
    private void Raise(ClipChangedEventArgs args)
    {
        try
        {
            Changed?.Invoke(this, args);
        }
        catch (Exception ex)
        {
            AppLog.Error("A history change subscriber threw.", ex);
        }

        // Every change passes here, on the worker, after it was stored: whether the Run and Snipping tabs have anything
        // follows it before the work item completes (ClipHistoryService.TabContent.cs).
        TrackTabContent(args);
    }

    /// <summary>Raises <see cref="GroupsChanged"/>, shielding the worker from subscriber exceptions.</summary>
    private void RaiseGroupsChanged()
    {
        try
        {
            GroupsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Error("A groups change subscriber threw.", ex);
        }
    }

    /// <summary>Raises <see cref="ForgottenChanged"/>, shielding the worker from subscriber exceptions.</summary>
    private void RaiseForgottenChanged()
    {
        try
        {
            ForgottenChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Error("A forgotten-list subscriber threw.", ex);
        }
    }
}
