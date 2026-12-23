using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Runs the Windows screenshots integration for the app (the panel's Snipping tab; CLAUDE.md §2.18): watches the
/// Screenshots folder while the setting is on, catches up on screenshots saved while BetterClipboard was not running, and
/// follows the folder and Snipping Tool when they change.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is dealt with</b> is a <see cref="FileLedger"/>, kept in the encrypted store (<see cref="LedgerKeeper"/>):
/// <see cref="LastSeenStateName"/> says up to which write time every screenshot was dealt with, and
/// <see cref="DealtWithStateName"/> which later ones were too. At startup, whatever else was written after that time is
/// imported: every one by default, or the newest <see cref="CatchUpLimit"/> when Settings sets one. The first activation sets
/// it to "now", so turning the feature on never backfills the folder's archive.
/// Turning it off clears it, and turning it back on starts fresh: screenshots taken while it was off are not imported
/// afterwards. Exiting the app does not count as off. The same life cycle as <see cref="ShareXIntegration"/>, whose
/// structure this follows (kept separate: the ShareX one also follows ShareX's own settings files).
/// </para>
/// <para>
/// <b>Re-location.</b> The locator runs again when Settings opens or the panel opens while nothing is watched
/// (<see cref="RefreshAsync"/>), and every <see cref="RefreshInterval"/>. That notices a redirected Pictures folder, and
/// Snipping Tool being installed or reconfigured. The folder itself is followed by the watcher, also one that the first
/// screenshot creates; it looks for whatever was saved while nobody watched
/// (<see cref="WindowsScreenshotWatcher.EventsLost"/>).
/// </para>
/// <para>
/// <b>Threads.</b> Every public member may be called from any thread. Turning it on or off and following the folder's place
/// happen one after the other (a queue of tasks, no thread waits); the screenshots need none of that and take their way
/// without a lock (<see cref="ScreenshotIntake"/>). <see cref="StatusChanged"/> is raised on a pool thread.
/// </para>
/// </remarks>
public sealed class WindowsScreenshotsIntegration : IAsyncDisposable
{
    /// <summary>
    /// Store state name of the catch-up marker: every screenshot written up to then is dealt with (ISO 8601 round-trip UTC
    /// time; empty = none). An older BetterClipboard goes on from it too.
    /// </summary>
    public const string LastSeenStateName = "screenshots.last_seen_utc";

    /// <summary>Store state name of the screenshots after the marker that are dealt with (<see cref="LedgerPage.FormatBeyond"/>; empty nearly always).</summary>
    public const string DealtWithStateName = "screenshots.dealt_with";

    /// <summary>
    /// Store state name that marks the one-time search for the files of Snipping Tool and Win+PrtScn screenshots stored before
    /// BetterClipboard kept a picture's file as done (<see cref="ScreenshotFileFinder"/>; ISO 8601 UTC time; empty = not yet).
    /// </summary>
    public const string FilesSearchedStateName = "screenshots.files_searched";

    /// <summary>How often the folder and Snipping Tool are located again in the background.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    private readonly ClipHistoryService history;
    private readonly Func<long> maxItemBytes;
    private readonly Func<WindowsScreenshotsLocation> locate;
    private readonly TimeProvider time;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly LedgerKeeper keeper;
    private readonly CancellationTokenSource shutdown = new();
    private volatile WindowsScreenshotsLocation location = WindowsScreenshotsLocation.None;
    private WindowsScreenshotWatcher? watcher;
    private Timer? periodicRefresh;
    private bool enabled;
    private bool started;
    private volatile bool disposed;
    private int importedThisSession;

    /// <summary>1 once this process started the one-time file search (<see cref="StartFileSearch"/>); it never starts twice.</summary>
    private int fileSearchStarted;

    /// <summary>Creates the integration; nothing happens until <see cref="StartAsync"/>.</summary>
    /// <param name="history">Where screenshots are stored and the marker is kept.</param>
    /// <param name="maxItemBytes">Current largest-item limit in bytes (files above it are skipped unread).</param>
    /// <param name="locate">Finds the folder and Snipping Tool; defaults to <see cref="WindowsScreenshotsLocator.Locate"/> (tests pass fakes).</param>
    /// <param name="time">Clock for the first-activation marker and the fresh-write rule; defaults to the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="history"/> or <paramref name="maxItemBytes"/> is <see langword="null"/>.</exception>
    public WindowsScreenshotsIntegration(ClipHistoryService history, Func<long> maxItemBytes, Func<WindowsScreenshotsLocation>? locate = null, TimeProvider? time = null)
    {
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.maxItemBytes = maxItemBytes ?? throw new ArgumentNullException(nameof(maxItemBytes));
        this.locate = locate ?? WindowsScreenshotsLocator.Locate;
        this.time = time ?? TimeProvider.System;
        keeper = new LedgerKeeper(history, "screenshots catch-up marker", LastSeenStateName, DealtWithStateName, this.time);
    }

    /// <summary>
    /// The most screenshots one catch-up imports, asked at each catch-up — the newest of those saved meanwhile
    /// (<see cref="Core.Settings.ListLimit"/>: 0 = every one, the default). The app passes Settings'
    /// <see cref="Core.Settings.AppSettings.MaxScreenshotsCatchUp"/>; until 2026-11-21 it was a constant 100
    /// (<c>MaxCatchUpFiles</c>), so a long absence could not flood the history.
    /// </summary>
    public Func<int> CatchUpLimit { get; init; } = static () => 0;

    /// <summary>Raised on a pool thread whenever <see cref="Location"/>, <see cref="IsWatching"/> or the import count changed.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>The last snapshot of the facts (<see cref="WindowsScreenshotsLocation.None"/> until located).</summary>
    public WindowsScreenshotsLocation Location => location;

    /// <summary>
    /// How long after the watch starts the one-time search for earlier screenshots' files begins (<see cref="StartFileSearch"/>):
    /// half a minute by default, so the start's own work (imports, the panel's warm-up) goes first. Tests set zero.
    /// </summary>
    public TimeSpan FileSearchDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Whether the Screenshots folder is being watched right now.</summary>
    public bool IsWatching => Volatile.Read(ref watcher)?.WatchedFolder is not null;

    /// <summary>The folder being watched, or <see langword="null"/>.</summary>
    public string? WatchedFolder => Volatile.Read(ref watcher)?.WatchedFolder;

    /// <summary>Screenshots stored since the app started (new items or refreshed duplicates).</summary>
    public int ImportedThisSession => Volatile.Read(ref importedThisSession);

    /// <summary>Locates the folder and applies <paramref name="enable"/> (watch + catch-up when on). Call once.</summary>
    /// <param name="enable">The <c>ImportWindowsScreenshots</c> setting.</param>
    /// <returns>A task completing once located and applied (the catch-up itself continues in the background).</returns>
    /// <exception cref="InvalidOperationException">Already started.</exception>
    /// <exception cref="ObjectDisposedException">Disposed.</exception>
    public async Task StartAsync(bool enable)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started)
            {
                throw new InvalidOperationException("The Windows screenshots integration was already started.");
            }

            started = true;
            enabled = enable;
            periodicRefresh = new Timer(_ => _ = RefreshAsync(), null, RefreshInterval, RefreshInterval);
            await ApplyAsync(relocate: true).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Turns the import on or off (the setting changed). Off stops watching and clears the catch-up marker.</summary>
    /// <param name="enable">New setting value.</param>
    /// <returns>A task completing once applied; a no-op when the value did not change or before <see cref="StartAsync"/>.</returns>
    public async Task SetEnabledAsync(bool enable)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed || !started || enable == enabled)
            {
                return;
            }

            enabled = enable;
            await ApplyAsync(relocate: enable).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Locates the folder and Snipping Tool again and follows any change. Failures are logged, never thrown.</summary>
    /// <returns>A task completing once refreshed.</returns>
    public async Task RefreshAsync()
    {
        try
        {
            await gate.WaitAsync(shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            if (!disposed && started)
            {
                await ApplyAsync(relocate: true).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Refreshing the Windows screenshots integration failed ({ex.GetType().Name}: {ex.Message}).");
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Stops watching and the timer; the catch-up marker is kept (exit is not "off"). Waits a moment for the screenshot that
    /// is being stored and for the marker, never for a drive (<see cref="ShareXIntegration.ExitPatience"/>).
    /// </summary>
    /// <returns>A task completing once stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel();

        // Whoever has the gate may wait for a network drive that is away, for a minute. Without it everything below is safe
        // too: each part is taken in one step, and whoever makes a new one meanwhile looks at the flag afterwards.
        bool mine = await gate.WaitAsync(ShareXIntegration.ExitPatience).ConfigureAwait(false);
        try
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (periodicRefresh is not null)
            {
                await periodicRefresh.DisposeAsync().ConfigureAwait(false);
            }

            if (Interlocked.Exchange(ref watcher, null) is { } running)
            {
                await running.StopAsync(ShareXIntegration.ExitPatience).ConfigureAwait(false);
                AppLog.Info("Stopped watching the Screenshots folder.");
            }

            // The last word on what is stored, while the history still takes it.
            await keeper.SaveAsync().WaitAsync(ShareXIntegration.ExitPatience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            if (mine)
            {
                gate.Release();
            }
        }
    }

    /// <summary>Brings the running state in line with the setting and the latest facts (under the gate).</summary>
    /// <param name="relocate">Run the locator first (off the calling thread: registry, a known-folder lookup, a small file copy).</param>
    /// <returns>A task completing once applied.</returns>
    private async Task ApplyAsync(bool relocate)
    {
        var previous = location;
        if (relocate)
        {
            try
            {
                location = await Task.Run(locate).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The locator never throws by design; an exception here is unexpected — keep the last facts.
                AppLog.Warn($"Locating the Screenshots folder failed ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        var current = location;
        bool changed = !current.WatchesSameAs(previous) || current.SnippingToolPath != previous.SnippingToolPath || current.SnippingTool != previous.SnippingTool;
        if (!current.WatchesSameAs(previous) || current.SnippingToolPath != previous.SnippingToolPath)
        {
            AppLog.Info($"Screenshots folder: {current.Folder ?? "not resolvable"} ({current.DetectedBy}); Snipping Tool " +
                        (current.SnippingToolVersion is { } version ? $"{version} installed" : "not installed") + ".");
        }

        if (enabled && current.Folder is not null)
        {
            if (watcher is null)
            {
                await StartWatchingAsync(current).ConfigureAwait(false);
                changed = true;
            }
            else if (watcher.Update(current))
            {
                // Another folder: whatever was saved there meanwhile is still unseen; the watcher looks for it.
                AppLog.Info(watcher.WatchedFolder is null ? "The Screenshots folder is another one now and does not exist yet; waiting for it." : "The Screenshots folder is another one now; watching it.");
                changed = true;
            }
        }
        else
        {
            changed |= StopWatching();
            if (!enabled)
            {
                await keeper.ClearAsync().ConfigureAwait(false);
            }
        }

        if (changed)
        {
            RaiseStatusChanged();
        }
    }

    /// <summary>Creates the folder watcher and has it look for what was missed since the marker (first use: since now).</summary>
    /// <param name="current">Location facts.</param>
    /// <returns>A task completing once watching (the catch-up runs on).</returns>
    private async Task StartWatchingAsync(WindowsScreenshotsLocation current)
    {
        if (shutdown.IsCancellationRequested)
        {
            return; // finding the folder took longer than the exit waited: the history may be closed by now
        }

        // First activation: from now on, never the archive of screenshots taken before; the marker is stored when this
        // returns.
        var ledger = await keeper.OpenAsync().ConfigureAwait(false);
        var created = new WindowsScreenshotWatcher(current, DeliverAsync, maxItemBytes, time, ledger) { CatchUpLimit = CatchUpLimit };

        // The folder may have come or gone, which Settings shows.
        created.EventsLost += (_, _) => RaiseStatusChanged();
        created.Start();
        Interlocked.Exchange(ref watcher, created);
        if (disposed)
        {
            StopWatching(); // the exit did not wait for a slow drive, and found no watcher yet
            return;
        }

        if (created.WatchedFolder is not null)
        {
            AppLog.Info("Watching the Screenshots folder for new screenshots (Snipping Tool, Win+PrtScn).");
        }

        // Watch BEFORE looking: a screenshot saved in between is then seen live rather than falling into a gap between the
        // two (the ledger drops doubles). Also at a first activation, for the moment between its marker and the watch.
        created.LookFrom(ledger.Since);
        if (created.WatchedFolder is { } folder)
        {
            StartFileSearch(folder);
        }
    }

    /// <summary>
    /// Starts, once per process and after <see cref="FileSearchDelay"/>, the one-time search for the files of Snipping Tool and
    /// Win+PrtScn screenshots stored before BetterClipboard kept a picture's file (<see cref="ScreenshotFileFinder.RunOnceAsync"/>,
    /// which does nothing when the store marks it done). Runs in the background; logged, never thrown.
    /// </summary>
    /// <param name="folder">The Screenshots folder (not recursive: both tools save straight into it).</param>
    private void StartFileSearch(string folder)
    {
        if (Interlocked.Exchange(ref fileSearchStarted, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FileSearchDelay, shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return; // exiting before it began: the next start runs it
            }

            await ScreenshotFileFinder.RunOnceAsync(history, ClipFilter.Snipping, FilesSearchedStateName, () => ListScreenshotFiles(folder), "Snipping Tool and Win+PrtScn", shutdown.Token)
                .ConfigureAwait(false);
        });
    }

    /// <summary>Lists the image files straight in the Screenshots folder, whatever their age.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The files; none when the folder cannot be read (logged).</returns>
    private static IReadOnlyList<FileInfo> ListScreenshotFiles(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? new DirectoryInfo(folder).EnumerateFiles().Where(file => WindowsScreenshots.IsImageFile(file.Name)).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Could not list the Screenshots folder: {ex.Message}");
            return [];
        }
    }

    /// <summary>Stops the folder watcher.</summary>
    /// <returns>Whether a watcher existed.</returns>
    private bool StopWatching()
    {
        var running = Interlocked.Exchange(ref watcher, null);
        if (running is null)
        {
            return false;
        }

        running.Dispose();
        AppLog.Info("Stopped watching the Screenshots folder.");
        return true;
    }

    /// <summary>Stores one screenshot through the history worker.</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>Whether it was stored (new or refreshed); <see langword="false"/> when the rules rejected it (paused, ignored, too large, forgotten).</returns>
    /// <exception cref="InvalidOperationException">The history is shutting down (the file is then left to the next start).</exception>
    private async Task<bool> DeliverAsync(ClipCapture capture)
    {
        var entry = await history.AddAsync(capture).ConfigureAwait(false);
        if (entry is null)
        {
            return false;
        }

        Interlocked.Increment(ref importedThisSession);
        RaiseStatusChanged();
        return true;
    }

    /// <summary>Raises <see cref="StatusChanged"/> (subscriber exceptions are logged, not propagated into the watcher).</summary>
    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"A screenshots status subscriber failed ({ex.GetType().Name}).");
        }
    }
}
