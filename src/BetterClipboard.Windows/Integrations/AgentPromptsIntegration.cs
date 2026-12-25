using System.Diagnostics;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Services;
using BetterClipboard.Windows.Interop;
using ZstdSharp;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Keeps one agent's prompts (Claude Code or Codex) in the prompt archive: a first import of what the agent still has,
/// then every new prompt the moment it lands in the agent's files — reading only the new bytes (CLAUDE.md §2.21).
/// </summary>
/// <remarks>
/// <para>
/// <b>Knowing when.</b> Three triggers, because no single one sees everything:
/// <list type="bullet">
/// <item>Folder watchers (<c>ReadDirectoryChangesW</c> through <see cref="FileSystemWatcher"/>) see files created, renamed
/// (archived, compressed), deleted, and appended to by writers that close the file after each write — Claude Code's and
/// Codex's histories.</item>
/// <item>A poll of the files being written (<see cref="HotPollInterval"/>): a file kept open for appending raises no change
/// notification at all and keeps its old size in the folder (measured: 8 appends, 0 events, 0 bytes listed), which is how
/// Codex writes its session files. The poll opens each such file and compares its real length with the checkpoint;
/// nothing is read unless it moved. "Being written" = grew within <see cref="HotFor"/>, or a thread started within it.</item>
/// <item>A reconcile pass (at start, every <see cref="ReconcileInterval"/>, when the tab opens, after a watcher overflow):
/// every file opened once and its fingerprints checked — catches what happened while BetterClipboard was not running, and
/// an old Codex thread resumed without its file ever being "hot".</item>
/// </list>
/// </para>
/// <para>
/// <b>Knowing what.</b> <see cref="JsonlTail"/> proves a file was only appended to and reads the new lines, or reads it again
/// from its start when it was trimmed, pruned, filtered or replaced (the archive then keeps only prompts newer than the old
/// high-water mark). Codex session files of threads that are not the user's are read up to their first line, once.
/// </para>
/// <para>
/// <b>When the history cannot store</b> (a full drive, a repair), the checkpoint stays where it was, and every file is looked at
/// again after a while, longer each time, until all of it is stored (<see cref="HistoryRest"/>). A first import is over only
/// then. Until 2026-12-23 a refusal at its end stopped the reading until BetterClipboard's next start.
/// </para>
/// <para>
/// <b>Cost.</b> All reading happens on one thread in Windows' background mode (lower CPU, I/O and memory priority), one file
/// at a time; writes go through the history worker in slices (<see cref="ClipHistoryService.PromptSliceSize"/>). Nothing
/// is ever written to the agents' folders, and no log line names a file or quotes a prompt (counts only).
/// </para>
/// </remarks>
public sealed class AgentPromptsIntegration : IAsyncDisposable
{
    /// <summary>How often files being written are checked (a few file opens; nothing is read unless one grew).</summary>
    public static readonly TimeSpan HotPollInterval = TimeSpan.FromSeconds(5);

    /// <summary>How often every file is checked.</summary>
    public static readonly TimeSpan ReconcileInterval = TimeSpan.FromMinutes(5);

    /// <summary>How long a file counts as being written after it last grew (or its thread started).</summary>
    public static readonly TimeSpan HotFor = TimeSpan.FromHours(6);

    /// <summary>The quiet time after a change before reading: an agent's write arrives as several notifications.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// How many files in a row may be refused before a pass ends: one may have a reason of its own, and must not cost the
    /// others their turn; so many mean that the history stores nothing, and reading the others would lead nowhere.
    /// </summary>
    private const int MostRefusals = 3;

    private readonly ClipHistoryService history;
    private readonly AgentPromptSource source;
    private readonly TimeProvider time;

    /// <summary>
    /// Guards the request state (<see cref="dirty"/>, the flags, the pass counters, <see cref="waiters"/>). Held for moments
    /// only, never while a file or folder is asked: the panel takes it too, as the tab opens.
    /// </summary>
    private readonly object gate = new();

    /// <summary>Paths a watcher reported since the last pass.</summary>
    private readonly HashSet<string> dirty = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Catch-up callers waiting for a pass (completed when <see cref="completedPass"/> reaches their pass).</summary>
    private readonly List<(long Pass, TaskCompletionSource Done)> waiters = [];

    /// <summary>Tracked files by key. Worker thread only.</summary>
    private readonly Dictionary<string, FileTrack> tracks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Wakes the worker.</summary>
    private readonly AutoResetEvent wake = new(false);

    /// <summary>How long the history is left alone after it could not store. The worker's own, like the five below.</summary>
    private readonly HistoryRest rest;

    /// <summary>Why the history could not store something in this pass; <see langword="null"/> when it could.</summary>
    private string? refusal;

    /// <summary>How many files it refused in a row (<see cref="MostRefusals"/>).</summary>
    private int refusedInARow;

    /// <summary>Whether it stored anything in this pass.</summary>
    private bool hasStored;

    /// <summary>Whether this pass looked at every file there is.</summary>
    private bool hasSeenAll;

    /// <summary>The files whose unforeseen failure is in the log already (<see cref="ProcessSafely"/>).</summary>
    private readonly HashSet<string> broken = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// One <see cref="SetEnabledAsync"/> at a time. Two can overlap — Settings' <em>Delete stored…</em> stops the reader
    /// for its deletion while "Also turn off" is still stopping it through the setting — and both then saw the worker
    /// running: two stops of one worker, and "reading stopped" logged twice (the test desktop, 2026-11-09). Never
    /// disposed: it holds no wait handle, and a call that waits on it while the integration is disposed must still wake.
    /// </summary>
    private readonly SemaphoreSlim toggling = new(1, 1);

    private bool reconcileRequested;
    private bool hotRequested;
    private long requestedPass;
    private long completedPass;
    private Thread? worker;

    /// <summary>
    /// A worker that was told to stop and did not end in time: it waits for a drive that does not answer (or for the history),
    /// and ends as soon as that does. The next one waits for it (<see cref="Start"/>), and the token it still asks is left to it.
    /// </summary>
    private Thread? leaving;
    private CancellationTokenSource? stop;
    private Timer? hotTimer;
    private Timer? reconcileTimer;
    private volatile bool importing;
    private volatile int trackedFiles;
    private volatile int excludedFiles;
    private volatile int addedThisSession;
    private volatile int importDone;
    private volatile int importTotal;
    private volatile bool disposed;

    /// <summary>
    /// Creates the integration; nothing runs until <see cref="SetEnabledAsync"/>.
    /// </summary>
    /// <param name="history">The history service (the archive's writer and reader).</param>
    /// <param name="source">The agent's files.</param>
    /// <param name="time">Clock (tests); <see langword="null"/> = system.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public AgentPromptsIntegration(ClipHistoryService history, AgentPromptSource source, TimeProvider? time = null)
    {
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.time = time ?? TimeProvider.System;
        rest = new HistoryRest($"{PromptAgents.NameOf(source.Agent)} prompts", this.time);
    }

    /// <summary>
    /// Raised (any thread) when the reading started or stopped, a first import made progress or finished, or prompts were
    /// added; Settings refreshes its status line, the panel its tab.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// How long turning the reading off waits for the reader to end: it may be storing a slice, or wait for a drive. Tests take
    /// less.
    /// </summary>
    internal TimeSpan StopPatience { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The agent.</summary>
    public PromptAgent Agent => source.Agent;

    /// <summary>The agent's folder.</summary>
    public string Root => source.Root;

    /// <summary>Whether the reading runs.</summary>
    public bool IsRunning => worker is not null;

    /// <summary>Whether the first import of the agent's files is in progress.</summary>
    public bool IsImporting => importing && worker is not null;

    /// <summary>Files read so far in the running first import, and how many it has (0 and 0 when none runs).</summary>
    public (int Done, int Total) ImportProgress => (importDone, importTotal);

    /// <summary>Files tracked (read at least once).</summary>
    public int TrackedFiles => trackedFiles;

    /// <summary>Codex session files left out because their thread is not the user's (agents, <c>codex exec</c>).</summary>
    public int ExcludedFiles => excludedFiles;

    /// <summary>Prompts added to the archive since the app started (the first import included).</summary>
    public int AddedThisSession => addedThisSession;

    /// <summary>Whether the agent's folder holds anything to read (cheap; for the panel's tab).</summary>
    /// <returns><see langword="true"/> when a tracked file exists.</returns>
    public bool HasData() => source.HasData();

    /// <summary>
    /// Starts reading (watchers, polls, a first pass — the first import when the archive has none for this agent) or
    /// stops it. Idempotent. Stopping keeps the archive and the checkpoints: on again catches up from where it stopped.
    /// </summary>
    /// <param name="enabled">Desired state.</param>
    /// <returns>
    /// A task completing when applied (a running pass is stopped first; a call made meanwhile waits for this one, then
    /// finds the state it asks for and changes nothing); failures are logged, never thrown.
    /// </returns>
    public async Task SetEnabledAsync(bool enabled)
    {
        if (disposed)
        {
            return;
        }

        await toggling.WaitAsync();
        try
        {
            if (disposed)
            {
                return; // disposed while this call waited: DisposeAsync stopped everything already
            }

            if (enabled && worker is null)
            {
                Start();
            }
            else if (!enabled && worker is not null)
            {
                await StopAsync(StopPatience);
                AppLog.Info($"{PromptAgents.NameOf(Agent)} prompts: reading stopped (the stored prompts stay).");
            }

            RaiseStatusChanged();
        }
        finally
        {
            toggling.Release();
        }
    }

    /// <summary>
    /// Brings the archive up to date now (the tab is opening): checks the histories and the files being written, and waits
    /// for that pass — at most <paramref name="maxWait"/>, so a slow disk never holds the panel up.
    /// </summary>
    /// <param name="maxWait">How long to wait for the pass.</param>
    /// <returns>A task completing when the pass ended or the wait ran out.</returns>
    public async Task CatchUpAsync(TimeSpan maxWait)
    {
        Task done;
        lock (gate)
        {
            if (worker is null)
            {
                return;
            }

            hotRequested = true;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Add((++requestedPass, completion));
            done = completion.Task;
        }

        wake.Set();
        try
        {
            await done.WaitAsync(maxWait);
        }
        catch (TimeoutException)
        {
            // Still reading (a first import): the tab shows what is stored so far and reloads when prompts are added.
        }
    }

    /// <summary>Asks for a full reconcile pass (Settings opened, a watcher lost events).</summary>
    public void RequestReconcile()
    {
        lock (gate)
        {
            reconcileRequested = true;
            requestedPass++;
        }

        wake.Set();
    }

    /// <summary>
    /// Stops reading and waits a moment for the worker (exit keeps everything, like "off"). One that is storing a slice need
    /// not be waited for: the slice is in the history's queue, prompts and checkpoint together, and the exit works that off.
    /// One that waits for a drive must not be: the history stores its last copies within the same few seconds.
    /// </summary>
    /// <returns>A task completing when stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;

        // After a switch that is under way: one that turns the reading on right now would leave a reader behind this. If it
        // takes so long, it turns it off, and waits for the same reader: it was told to stop already.
        if (!await toggling.WaitAsync(ShareXIntegration.ExitPatience))
        {
            return;
        }

        try
        {
            await StopAsync(ShareXIntegration.ExitPatience);
        }
        finally
        {
            toggling.Release();
        }
    }

    /// <summary>
    /// Creates the timers and the worker thread (the first pass is requested before it runs). The watchers are the worker's own
    /// and its first pass's first step: a folder on a slow drive keeps it waiting, not the thread that turned the reading on.
    /// </summary>
    private void Start()
    {
        stop = new CancellationTokenSource();
        lock (gate)
        {
            // The last stop let everybody go who waited, as if every pass there will ever be were over.
            completedPass = requestedPass;
            reconcileRequested = true;
            requestedPass++;
        }

        hotTimer = new Timer(_ => RequestHot(), null, HotPollInterval, HotPollInterval);
        reconcileTimer = new Timer(_ => RequestReconcile(), null, ReconcileInterval, ReconcileInterval);
        var token = stop.Token;
        var before = leaving;
        leaving = null;
        worker = new Thread(() =>
        {
            // Never two at once: they work on the same notes about the agent's files. Told to stop meanwhile, there is
            // nothing to begin.
            before?.Join();
            if (!token.IsCancellationRequested)
            {
                Run(token);
            }
        })
        {
            IsBackground = true,
            Name = $"{PromptAgents.NameOf(Agent)} prompts",
        };
        worker.Start();

        // The first pass was requested above; without this signal it would wait for the first poll tick.
        wake.Set();
        AppLog.Info($"{PromptAgents.NameOf(Agent)} prompts: reading started.");
    }

    /// <summary>Stops the timers and the worker, which finishes the file it is reading, ends its watchers and exits.</summary>
    /// <param name="patience">How long to wait for the worker; one that takes longer is <see cref="leaving"/> then.</param>
    /// <returns>A task completing when stopped, or when the time is over.</returns>
    private async Task StopAsync(TimeSpan patience)
    {
        var thread = worker;
        if (thread is null)
        {
            return;
        }

        stop?.Cancel();
        wake.Set();
        if (hotTimer is not null)
        {
            await hotTimer.DisposeAsync();
        }

        if (reconcileTimer is not null)
        {
            await reconcileTimer.DisposeAsync();
        }

        hotTimer = reconcileTimer = null;

        // The worker may be waiting on the history worker (a slice being stored): give it time, on the pool.
        if (await Task.Run(() => thread.Join(patience)))
        {
            stop?.Dispose();
        }
        else
        {
            leaving = thread;
            AppLog.Info($"{PromptAgents.NameOf(Agent)} prompts: the reader is still busy (a drive that does not answer, or the history); it ends by itself.");
        }

        worker = null;
        stop = null;
        importing = false;
        ReleaseWaiters(long.MaxValue);
    }

    /// <summary>Marks the files being written for a check (the poll timer).</summary>
    private void RequestHot()
    {
        lock (gate)
        {
            hotRequested = true;
            requestedPass++;
        }

        wake.Set();
    }

    /// <summary>
    /// The worker thread: background mode, the tracked files from the store, then passes until stopped. Synchronous on
    /// purpose — waiting for the history worker blocks this dedicated thread, never the pool or the UI.
    /// </summary>
    /// <param name="token">Stops the loop (and a read between chunks).</param>
    private void Run(CancellationToken token)
    {
        bool background = NativeMethods.SetThreadPriority(NativeMethods.GetCurrentThread(), NativeMethods.THREAD_MODE_BACKGROUND_BEGIN);

        // Nobody else's: made here, looked at here and ended here, so they need no protection.
        var watchers = new List<FolderWatch>();
        try
        {
            bool isLoaded = false;
            while (!token.IsCancellationRequested)
            {
                WaitHandle.WaitAny([wake, token.WaitHandle]);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                // Let an agent's burst of notifications settle into one pass.
                if (token.WaitHandle.WaitOne(Debounce))
                {
                    break;
                }

                bool reconcile, hot, isAwaited;
                long pass;
                List<string> paths;
                bool isRested = rest.IsOwed && rest.Left == TimeSpan.Zero;
                lock (gate)
                {
                    // After the rest, which the next poll finds over, every file is looked at: which of them is missing
                    // something, only its checkpoint knows.
                    (reconcile, hot, pass) = (reconcileRequested || isRested, hotRequested, requestedPass);
                    reconcileRequested = hotRequested = false;
                    paths = [.. dirty];
                    dirty.Clear();
                    isAwaited = waiters.Count > 0;
                }

                // During the rest a mere poll would read the same lines again for nothing. A new prompt is worth a try, and so
                // is somebody who opens the tab.
                if (!rest.IsOwed || reconcile || paths.Count > 0 || isAwaited)
                {
                    isLoaded = RunGuarded(watchers, isLoaded, reconcile, hot, paths, token);
                }

                ReleaseWaiters(pass);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            // Never seen; logged so a broken archive shows in the log instead of silently stopping.
            AppLog.Error($"{PromptAgents.NameOf(Agent)} prompts: the reader stopped.", ex);
        }
        finally
        {
            foreach (var watcher in watchers)
            {
                watcher.Dispose();
            }

            if (background)
            {
                NativeMethods.SetThreadPriority(NativeMethods.GetCurrentThread(), NativeMethods.THREAD_MODE_BACKGROUND_END);
            }
        }
    }

    /// <summary>
    /// One pass, from which nothing but the end comes out: whatever goes wrong, the reader goes on, and what is missing comes
    /// again after a rest.
    /// </summary>
    /// <param name="watchers">The worker's watches.</param>
    /// <param name="isLoaded">Whether the notes about the agent's files were loaded; the first pass that can does it.</param>
    /// <param name="reconcile">Check every file.</param>
    /// <param name="hot">Check the files being written.</param>
    /// <param name="paths">Paths from watcher events.</param>
    /// <param name="token">Stops between files.</param>
    /// <returns>Whether the notes are loaded now.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    private bool RunGuarded(List<FolderWatch> watchers, bool isLoaded, bool reconcile, bool hot, List<string> paths, CancellationToken token)
    {
        refusal = null;
        refusedInARow = 0;
        hasStored = hasSeenAll = false;
        try
        {
            if (!isLoaded)
            {
                LoadTracks();
                isLoaded = true;
            }

            RunPass(watchers, reconcile, hot, paths, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            refusal = ex.GetType().Name;
            if (ex is not (Microsoft.Data.Sqlite.SqliteException or InvalidOperationException) && !rest.IsOwed)
            {
                // Nothing the history does: shown once with where it came from, or nobody could ever find it.
                AppLog.Error($"{PromptAgents.NameOf(Agent)} prompts: a look at the files failed.", ex);
            }
        }

        if (token.IsCancellationRequested)
        {
            return isLoaded; // the history may be closed by now, which is no trouble
        }

        if (refusal is not null)
        {
            rest.Refused(refusal);
        }
        else if (hasSeenAll)
        {
            rest.Settled(); // and nothing is missing
        }
        else if (hasStored)
        {
            rest.End(); // it stores again: the look at every file need not wait any longer
        }

        return isLoaded;
    }

    /// <summary>One pass: a full reconcile, or the hot files and the paths the watchers reported.</summary>
    /// <param name="watchers">The worker's watches.</param>
    /// <param name="reconcile">Check every file.</param>
    /// <param name="hot">Check the files being written.</param>
    /// <param name="paths">Paths from watcher events.</param>
    /// <param name="token">Stops between files.</param>
    private void RunPass(List<FolderWatch> watchers, bool reconcile, bool hot, List<string> paths, CancellationToken token)
    {
        int added = addedThisSession;
        if (reconcile)
        {
            Reconcile(watchers, token);
        }
        else
        {
            // Watcher paths are verified (a rename can be anything); a polled file only needs the cheap length check.
            var files = new Dictionary<string, (AgentFile File, bool Verify)>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                if (source.Classify(path) is { } file)
                {
                    files[file.Key] = (file, true);
                }
            }

            if (hot)
            {
                foreach (var file in HotFiles())
                {
                    files.TryAdd(file.Key, (file, false));
                }
            }

            foreach (var (file, verify) in files.Values.TakeWhile(_ => refusedInARow < MostRefusals))
            {
                token.ThrowIfCancellationRequested();
                ProcessSafely(file, verify, token);
            }
        }

        if (addedThisSession != added)
        {
            RaiseStatusChanged();
        }
    }

    /// <summary>
    /// Checks every file of the agent (and re-creates watchers for folders that appeared). The pass of a first import marks
    /// the agent imported when it completes and all of it is stored, so later prompts follow the pause rule.
    /// </summary>
    /// <param name="watchers">The worker's watches.</param>
    /// <param name="token">Stops between files.</param>
    private void Reconcile(List<FolderWatch> watchers, CancellationToken token)
    {
        // Watch before looking: what is written in between is then told, and read in the next pass.
        EnsureWatchers(watchers);
        List<AgentFile> files;
        try
        {
            files = [.. source.EnumerateFiles()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"{PromptAgents.NameOf(Agent)} prompts: listing the agent's folder failed ({ex.GetType().Name}).");
            return;
        }

        var watch = Stopwatch.StartNew();
        bool firstImport = importing;
        if (firstImport)
        {
            importDone = 0;
            importTotal = files.Count;
            RaiseStatusChanged();
        }

        int added = addedThisSession;
        foreach (var file in files.TakeWhile(_ => refusedInARow < MostRefusals))
        {
            token.ThrowIfCancellationRequested();
            ProcessSafely(file, verify: true, token);
            if (firstImport)
            {
                importDone++;

                // A few updates for a long import (Codex: hundreds of session files), not one per file.
                if (importDone % 50 == 0)
                {
                    RaiseStatusChanged();
                }
            }
        }

        hasSeenAll = true;

        // Not while something of it is missing: what comes after the import follows the pause, which would throw it away.
        if (firstImport && refusal is null)
        {
            history.SetStateValueAsync(PromptArchiveState.ImportedStateName(Agent), PromptArchiveState.FormatImported(time.GetUtcNow())).GetAwaiter().GetResult();
            importing = false;
            importDone = importTotal = 0;

            // Counts only, never a prompt or a file name.
            AppLog.Info($"{PromptAgents.NameOf(Agent)} prompts: first import done in {watch.Elapsed.TotalSeconds:0.0} s: {addedThisSession - added:N0} prompt(s) from {files.Count:N0} file(s) ({excludedFiles:N0} left out: not typed by you).");
            RaiseStatusChanged();
        }
    }

    /// <summary>The files to check on a poll: the histories, and session files of the user's threads written recently.</summary>
    /// <returns>The files at their last known paths.</returns>
    private IEnumerable<AgentFile> HotFiles()
    {
        var since = time.GetUtcNow() - HotFor;
        foreach (var track in tracks.Values)
        {
            if (track.Thread is { IsUserThread: false })
            {
                continue;
            }

            if (track.Kind != PromptSourceKind.CodexRollout || track.LastGrowthUtc >= since || track.Checkpoint.LastWriteUtc >= since || track.Thread?.StartedUtc >= since)
            {
                yield return new AgentFile(track.Path, track.Kind, track.Key, track.Path.EndsWith(CodexSessions.CompressedSuffix, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    /// <summary>Processes one file, logging (content-free) instead of throwing: one unreadable file must not stop a pass.</summary>
    /// <param name="file">The file.</param>
    /// <param name="verify">Check fingerprints even when the length did not change (reconcile, watcher events).</param>
    /// <param name="token">Stops the read.</param>
    private void ProcessSafely(AgentFile file, bool verify, CancellationToken token)
    {
        try
        {
            ProcessFile(file, verify, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Moved (archived, compressed) or deleted meanwhile: its new name arrives as its own event or in the next pass.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ZstdException)
        {
            AppLog.Warn($"{PromptAgents.NameOf(Agent)} prompts: reading a {file.Kind} file failed ({ex.GetType().Name}: {ex.Message}); it is read again at its next change.");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            // Storing failed (or the history is shutting down): the checkpoint did not move, so the file is read again after
            // the rest. One line in the log for all of them (HistoryRest).
            refusal = ex.GetType().Name;
            refusedInARow++;
        }
        catch (Exception ex)
        {
            // Something nobody thought of, about this one file: it must not cost the others their turn, every time again. In
            // the log once, with where it came from.
            if (broken.Add(file.Key))
            {
                AppLog.Error($"{PromptAgents.NameOf(Agent)} prompts: a {file.Kind} file could not be read, and is left out.", ex);
            }
        }
    }

    /// <summary>
    /// Reads what is new in one file and stores it (see the class remarks).
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="verify">Check fingerprints even when length and id did not change.</param>
    /// <param name="token">Stops the read between chunks.</param>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied.</exception>
    /// <exception cref="ZstdException">A compressed session file is corrupt.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    private void ProcessFile(AgentFile file, bool verify, CancellationToken token)
    {
        // First read, then close, then store: the history may take its time (an import, a repair), and all of it the agent
        // could not rename a new file over this one (PromptFileAccess).
        Action? store;
        using (var stream = PromptFileAccess.WithLockRetries(() => PromptFileAccess.OpenShared(file.Path), token))
        {
            store = ReadFile(file, stream, verify, token);
        }

        if (store is not null)
        {
            store();
            hasStored = true;
            refusedInARow = 0;
        }
    }

    /// <summary>Reads what is new in an open file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="stream">The file, open.</param>
    /// <param name="verify">Check fingerprints even when length and id did not change.</param>
    /// <param name="token">Stops the read between chunks.</param>
    /// <returns>What stores it, for when the file is closed; <see langword="null"/> when there is nothing to store.</returns>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="ZstdException">A compressed session file is corrupt.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    private Action? ReadFile(AgentFile file, FileStream stream, bool verify, CancellationToken token)
    {
        tracks.TryGetValue(file.Key, out var track);
        var state = PromptFileAccess.StateOf(stream);
        bool samePath = track is not null && string.Equals(track.Path, file.Path, StringComparison.OrdinalIgnoreCase);

        // A thread that is not the user's: its first line was read once; only its size is followed, never its lines.
        if (track?.Thread is { IsUserThread: false } excluded)
        {
            return samePath && track.Checkpoint.Length == state.Length && track.Checkpoint.FileId == state.FileId
                ? null
                : () => StoreExcluded(file, state, excluded);
        }

        // A poll: same length, same file, same place — nothing was appended (a rewrite to the same length and the same id
        // is something no agent does; the reconcile pass verifies the fingerprints anyway).
        if (!verify && track is not null && samePath && track.Checkpoint.Length == state.Length && track.Checkpoint.FileId == state.FileId)
        {
            return null;
        }

        var content = PromptFileAccess.ContentOf(stream, file.Compressed);
        try
        {
            var thread = track?.Thread;
            if (file.Kind == PromptSourceKind.CodexRollout && thread is null)
            {
                thread = CodexSessions.ReadThread(PromptFileAccess.ReadFirstLine(content), Path.GetFileName(file.Path));
                if (!thread.IsUserThread)
                {
                    return () => StoreExcluded(file, state, thread);
                }

                // Back to the start for the read below: a plain file is seeked by the reader itself, a decompressing
                // stream has to start over.
                if (file.Compressed)
                {
                    content.Dispose();
                    stream.Seek(0, SeekOrigin.Begin);
                    content = PromptFileAccess.ContentOf(stream, compressed: true);
                }
            }

            return ReadPrompts(file, state, track, thread, content, token);
        }
        finally
        {
            if (!ReferenceEquals(content, stream))
            {
                content.Dispose();
            }
        }
    }

    /// <summary>Reads the new lines of a file, or all of it after a rewrite.</summary>
    /// <param name="file">The file.</param>
    /// <param name="state">Its state from the open handle.</param>
    /// <param name="track">What was known about it, or <see langword="null"/>.</param>
    /// <param name="thread">Its Codex thread, or <see langword="null"/>.</param>
    /// <param name="content">The content stream.</param>
    /// <param name="token">Stops the read between chunks.</param>
    /// <returns>What stores the prompts with the new checkpoint; <see langword="null"/> when nothing is new.</returns>
    /// <exception cref="IOException">Reading failed.</exception>
    private Action? ReadPrompts(AgentFile file, TailFileState state, FileTrack? track, CodexThread? thread, Stream content, CancellationToken token)
    {
        var prompts = new List<AgentPrompt>();
        int unreadable = 0;
        string? why = null;
        var result = JsonlTail.Read(content, state, track?.Checkpoint, line =>
        {
            try
            {
                if (source.ParseLine(file, line, thread) is { } prompt)
                {
                    prompts.Add(prompt);
                }
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or IOException or UnauthorizedAccessException))
            {
                // The parsers throw for no line, but if one ever does, that line is left out. Out of here, the exception would
                // end the read before its checkpoint moves: the same line would stop every later read, and every prompt after
                // it would be missing for good. A failure to read a file is another matter: it is tried again.
                unreadable++;
                why = ex.GetType().Name;
            }
        }, token);
        if (unreadable > 0)
        {
            AppLog.Warn($"{PromptAgents.NameOf(Agent)} prompts: {unreadable:N0} line(s) of a {file.Kind} file could not be read ({why}) and were left out.");
        }

        bool samePath = track is not null && string.Equals(track.Path, file.Path, StringComparison.OrdinalIgnoreCase);
        return result.Change == TailChange.Unchanged && track is not null && samePath && result.Checkpoint.Length == track.Checkpoint.Length
            ? null
            : () => StorePrompts(file, track, thread, prompts, result);
    }

    /// <summary>Stores the prompts read from a file with the checkpoint up to which it was read, in one step.</summary>
    /// <param name="file">The file.</param>
    /// <param name="track">What was known about it, or <see langword="null"/>.</param>
    /// <param name="thread">Its Codex thread, or <see langword="null"/>.</param>
    /// <param name="prompts">The prompts.</param>
    /// <param name="result">How the reading went.</param>
    /// <exception cref="InvalidOperationException">The history is shutting down: the checkpoint did not move, so the read is repeated.</exception>
    private void StorePrompts(AgentFile file, FileTrack? track, CodexThread? thread, List<AgentPrompt> prompts, TailReadResult result)
    {
        var batch = new PromptBatch
        {
            Agent = Agent,
            Kind = file.Kind,
            FileKey = file.Key,
            Path = file.Path,
            Checkpoint = result.Checkpoint,
            Prompts = prompts,
            IsImport = importing,
            RewrittenAfterUtc = result.IsReset ? track?.Checkpoint.HighWaterUtc : null,
            Thread = thread,
        };
        var stored = history.IngestPromptsAsync(batch).GetAwaiter().GetResult();

        // Mirror the store's high-water mark (the newest prompt read from the file, stored or not).
        var high = result.Checkpoint.HighWaterUtc;
        foreach (var prompt in prompts)
        {
            if (high is null || prompt.SentUtc > high)
            {
                high = prompt.SentUtc;
            }
        }

        var now = time.GetUtcNow();
        tracks[file.Key] = new FileTrack(file.Key, file.Kind, file.Path, result.Checkpoint with { HighWaterUtc = high }, thread,
            result.BytesRead > 0 ? now : track?.LastGrowthUtc);
        trackedFiles = tracks.Count;
        if (stored.Added > 0)
        {
            addedThisSession += stored.Added;
        }

        if (result.IsReset)
        {
            // Content-free: what happened and how many, never the file or a prompt.
            AppLog.Info($"{PromptAgents.NameOf(Agent)} prompts: a {file.Kind} file was {result.Change.ToString().ToLowerInvariant()} and read again from its start ({stored.Added:N0} new, {stored.Merged + stored.Skipped:N0} known).");
        }
    }

    /// <summary>
    /// Stores the checkpoint of a session file whose thread is not the user's: its whole length counts as read, its thread
    /// is remembered (so its lines are never read), and no prompt is stored.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <param name="state">Its state.</param>
    /// <param name="thread">Its thread (<see cref="CodexThread.IsUserThread"/> is <see langword="false"/>).</param>
    private void StoreExcluded(AgentFile file, TailFileState state, CodexThread thread)
    {
        var checkpoint = new TailCheckpoint { Offset = state.Length, Length = state.Length, LastWriteUtc = state.LastWriteUtc, FileId = state.FileId };
        history.IngestPromptsAsync(new PromptBatch
        {
            Agent = Agent,
            Kind = file.Kind,
            FileKey = file.Key,
            Path = file.Path,
            Checkpoint = checkpoint,
            SkipPrompts = true,
            Thread = thread,
        }).GetAwaiter().GetResult();
        tracks[file.Key] = new FileTrack(file.Key, file.Kind, file.Path, checkpoint, thread, null);
        trackedFiles = tracks.Count;
        excludedFiles = tracks.Values.Count(t => t.Thread is { IsUserThread: false });
    }

    /// <summary>Loads the tracked files and the first-import state from the store (worker thread, at start).</summary>
    private void LoadTracks()
    {
        tracks.Clear();
        foreach (var file in history.GetPromptFilesAsync(Agent).GetAwaiter().GetResult())
        {
            tracks[file.FileKey] = new FileTrack(file.FileKey, file.Kind, file.Path, file.Checkpoint, file.Thread, null);
        }

        trackedFiles = tracks.Count;
        excludedFiles = tracks.Values.Count(t => t.Thread is { IsUserThread: false });
        importing = history.GetStateValueAsync(PromptArchiveState.ImportedStateName(Agent)).GetAwaiter().GetResult() is null;
        if (importing)
        {
            RaiseStatusChanged();
        }
    }

    /// <summary>
    /// Watches every folder of the agent, also one that is not there yet (Codex's archive folder), and has the watches that
    /// run look whether their paths still lead to the folders they watch (<see cref="FolderWatch.Check"/>). Setting a watch up
    /// may wait for a drive.
    /// </summary>
    /// <param name="watchers">The worker's watches; missing ones are added.</param>
    private void EnsureWatchers(List<FolderWatch> watchers)
    {
        foreach (var running in watchers)
        {
            running.Check();
        }

        foreach (var watch in source.Watches)
        {
            if (watchers.Any(w => string.Equals(w.Folder, watch.Folder, StringComparison.OrdinalIgnoreCase) && w.Recursive == watch.Recursive))
            {
                continue;
            }

            try
            {
                // A file created, changed or renamed (moved into an archive folder, compressed, renamed over): its name now
                // is queued for the next pass. Lost events are answered with a look at every file.
                var watcher = new FolderWatch(
                    watch.Folder,
                    new FolderWatchOptions($"A folder of {PromptAgents.NameOf(Agent)}'s prompts")
                    {
                        Filter = watch.Filter,
                        Recursive = watch.Recursive,
                        Notify = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                    },
                    e => QueuePath(e.FullPath),
                    _ => RequestReconcile());
                watchers.Add(watcher);
                watcher.Start();
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                // A path nobody can watch: the polls still cover it.
                AppLog.Warn($"{PromptAgents.NameOf(Agent)} prompts: watching a folder failed ({ex.GetType().Name}).");
            }
        }
    }

    /// <summary>Queues a path for the next pass and wakes the worker.</summary>
    /// <param name="path">The path.</param>
    private void QueuePath(string path)
    {
        lock (gate)
        {
            dirty.Add(path);
            requestedPass++;
        }

        wake.Set();
    }

    /// <summary>Completes the catch-up waiters whose pass is done.</summary>
    /// <param name="pass">The pass that just completed (<see cref="long.MaxValue"/> to release everyone, when stopping).</param>
    private void ReleaseWaiters(long pass)
    {
        List<TaskCompletionSource> done;
        lock (gate)
        {
            completedPass = Math.Max(completedPass, pass);
            done = [.. waiters.Where(w => w.Pass <= completedPass).Select(w => w.Done)];
            waiters.RemoveAll(w => w.Pass <= completedPass);
        }

        foreach (var completion in done)
        {
            completion.TrySetResult();
        }
    }

    /// <summary>Raises <see cref="StatusChanged"/>, shielding the worker from subscriber exceptions.</summary>
    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Error("A prompt archive status subscriber threw.", ex);
        }
    }

    /// <summary>What is known about one tracked file.</summary>
    /// <param name="Key">Its tracking key.</param>
    /// <param name="Kind">Its kind.</param>
    /// <param name="Path">Where it was last seen.</param>
    /// <param name="Checkpoint">How far it was read.</param>
    /// <param name="Thread">Its Codex thread, or <see langword="null"/>.</param>
    /// <param name="LastGrowthUtc">When new bytes were last read from it in this session, or <see langword="null"/>.</param>
    private sealed record FileTrack(string Key, PromptSourceKind Kind, string Path, TailCheckpoint Checkpoint, CodexThread? Thread, DateTimeOffset? LastGrowthUtc);
}
