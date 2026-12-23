using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Runs the ShareX integration for the app: finds ShareX, watches its screenshot folders while the
/// setting is on, catches up on screenshots saved while BetterClipboard was not running, and follows
/// ShareX when its settings move the folders.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is dealt with</b> is a <see cref="FileLedger"/>, kept in the encrypted store (<see cref="LedgerKeeper"/>):
/// <see cref="LastSeenStateName"/> says up to which write time every screenshot was dealt with, and
/// <see cref="DealtWithStateName"/> which later ones were too. At startup, whatever else was written after that time is imported:
/// every one by default, or the newest <see cref="CatchUpLimit"/> when Settings sets one. The first activation sets it to
/// "now", so turning the feature on never backfills a whole screenshot archive. Turning it off clears it, and turning it back
/// on starts fresh. Screenshots taken while it was off are not imported afterwards; exiting the app does
/// not count as off.
/// </para>
/// <para>
/// <b>Re-location.</b> The locator runs again when ShareX's personal folder comes, goes or is replaced, or its JSON settings
/// change (debounced), when Settings opens (<see cref="RefreshAsync"/>), and every <see cref="RefreshInterval"/>. The folder is
/// waited for also while there is no ShareX: a portable one is known by nothing else, and an installed one makes it at its
/// first start. The screenshot folders are followed by the watcher, which also looks for whatever was saved while nobody
/// watched one (<see cref="ShareXScreenshotWatcher.EventsLost"/>).
/// </para>
/// <para>
/// <b>Threads.</b> Every public member may be called from any thread. Turning it on or off and following ShareX happen one
/// after the other (a queue of tasks, no thread waits); the screenshots need none of that and take their way without a lock
/// (<see cref="ScreenshotIntake"/>). <see cref="StatusChanged"/> is raised on a pool thread.
/// </para>
/// </remarks>
public sealed class ShareXIntegration : IAsyncDisposable
{
    /// <summary>
    /// Store state name of the catch-up marker: every screenshot written up to then is dealt with (ISO 8601 round-trip UTC
    /// time; empty = none). An older BetterClipboard goes on from it too.
    /// </summary>
    public const string LastSeenStateName = "sharex.last_seen_utc";

    /// <summary>Store state name of the screenshots after the marker that are dealt with (<see cref="LedgerPage.FormatBeyond"/>; empty nearly always).</summary>
    public const string DealtWithStateName = "sharex.dealt_with";

    /// <summary>
    /// Store state name that marks the one-time search for the files of ShareX screenshots stored before BetterClipboard kept
    /// a picture's file as done (<see cref="ScreenshotFileFinder"/>; ISO 8601 UTC time; empty = not yet).
    /// </summary>
    public const string FilesSearchedStateName = "sharex.files_searched";

    /// <summary>How often ShareX is located again in the background (install, uninstall, folders appearing).</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    /// <summary>Quiet time after a ShareX settings write before re-locating (ShareX writes several files in a row).</summary>
    private static readonly TimeSpan ConfigSettleDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long an exit waits for each thing here that may take its time: a start that waits for a network drive, the
    /// screenshot that is being stored. Whatever is not done by then is found at the next start.
    /// </summary>
    internal static readonly TimeSpan ExitPatience = TimeSpan.FromSeconds(2);

    private readonly ClipHistoryService history;
    private readonly Func<long> maxItemBytes;
    private readonly Func<ShareXInstallation> locate;
    private readonly TimeProvider time;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly LedgerKeeper keeper;
    private readonly CancellationTokenSource shutdown = new();
    private volatile ShareXInstallation installation = ShareXInstallation.NotFound;
    private ShareXScreenshotWatcher? watcher;
    private FolderWatch? configWatch;
    private Timer? configDebounce;
    private Timer? periodicRefresh;
    private bool enabled;
    private bool started;
    private volatile bool disposed;
    private int importedThisSession;

    /// <summary>1 once this process started the one-time file search (<see cref="StartFileSearch"/>); it never starts twice.</summary>
    private int fileSearchStarted;

    /// <summary>
    /// Creates the integration; nothing happens until <see cref="StartAsync"/>.
    /// </summary>
    /// <param name="history">Where screenshots are stored and the marker is kept.</param>
    /// <param name="maxItemBytes">Current largest-item limit in bytes (files above it are skipped unread).</param>
    /// <param name="locate">Finds ShareX; defaults to <see cref="ShareXLocator.Locate"/> (tests pass fakes).</param>
    /// <param name="time">Clock for the first-activation marker; defaults to the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="history"/> or <paramref name="maxItemBytes"/> is <see langword="null"/>.</exception>
    public ShareXIntegration(ClipHistoryService history, Func<long> maxItemBytes, Func<ShareXInstallation>? locate = null, TimeProvider? time = null)
    {
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.maxItemBytes = maxItemBytes ?? throw new ArgumentNullException(nameof(maxItemBytes));
        this.locate = locate ?? ShareXLocator.Locate;
        this.time = time ?? TimeProvider.System;
        keeper = new LedgerKeeper(history, "ShareX catch-up marker", LastSeenStateName, DealtWithStateName, this.time);
    }

    /// <summary>
    /// How long after the watch starts the one-time search for earlier screenshots' files begins (<see cref="StartFileSearch"/>):
    /// half a minute by default, so the start's own work (imports, the panel's warm-up) goes first. Tests set zero.
    /// </summary>
    public TimeSpan FileSearchDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The most screenshots one catch-up imports, asked at each catch-up — the newest of those saved meanwhile
    /// (<see cref="Core.Settings.ListLimit"/>: 0 = every one, the default). The app passes Settings'
    /// <see cref="Core.Settings.AppSettings.MaxShareXCatchUp"/>; until 2026-11-21 it was a constant 100
    /// (<c>MaxCatchUpFiles</c>), so a long absence could not flood the history.
    /// </summary>
    public Func<int> CatchUpLimit { get; init; } = static () => 0;

    /// <summary>Raised on a pool thread whenever <see cref="Installation"/>, <see cref="IsWatching"/> or the import count changed.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>What was found about ShareX (<see cref="ShareXInstallation.NotFound"/> until located).</summary>
    public ShareXInstallation Installation => installation;

    /// <summary>Whether screenshot folders are being watched right now.</summary>
    public bool IsWatching => Volatile.Read(ref watcher) is not null;

    /// <summary>The folders being watched (empty when not watching).</summary>
    public IReadOnlyList<string> WatchedFolders => Volatile.Read(ref watcher)?.WatchedFolders ?? [];

    /// <summary>Screenshots stored since the app started (new items or refreshed duplicates).</summary>
    public int ImportedThisSession => Volatile.Read(ref importedThisSession);

    /// <summary>
    /// Locates ShareX and applies <paramref name="enable"/> (watch + catch-up when on and installed). Call once.
    /// </summary>
    /// <param name="enable">The <c>ImportShareXScreenshots</c> setting.</param>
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
                throw new InvalidOperationException("The ShareX integration was already started.");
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

    /// <summary>
    /// Turns the import on or off (the setting changed). Off stops watching and clears the catch-up marker.
    /// </summary>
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

    /// <summary>
    /// Locates ShareX again and follows any change (tab visibility, watched folders). Failures are logged,
    /// never thrown (fire-and-forget safe).
    /// </summary>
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
            AppLog.Warn($"Refreshing the ShareX integration failed ({ex.GetType().Name}: {ex.Message}).");
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Stops watching and timers; the catch-up marker is kept (exit is not "off"). Waits a moment for the screenshot that is
    /// being stored and for the marker, never for a drive (<see cref="ExitPatience"/>).
    /// </summary>
    /// <returns>A task completing once stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel();

        // Whoever has the gate may wait for a network drive that is away, for a minute. Without it everything below is safe
        // too: each part is taken in one step, and whoever makes a new one meanwhile looks at the flag afterwards.
        bool mine = await gate.WaitAsync(ExitPatience).ConfigureAwait(false);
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

            configDebounce?.Dispose();
            Interlocked.Exchange(ref configWatch, null)?.Dispose();
            if (Interlocked.Exchange(ref watcher, null) is { } running)
            {
                await running.StopAsync(ExitPatience).ConfigureAwait(false);
                AppLog.Info("Stopped watching ShareX screenshot folders.");
            }

            // The last word on what is stored, while the history still takes it.
            await keeper.SaveAsync().WaitAsync(ExitPatience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            if (mine)
            {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// Brings the running state in line with the setting and the latest location facts (under the gate).
    /// </summary>
    /// <param name="relocate">Run the locator first (off the calling thread: registry and file reads).</param>
    /// <returns>A task completing once applied.</returns>
    private async Task ApplyAsync(bool relocate)
    {
        var previous = installation;
        if (relocate)
        {
            try
            {
                installation = await Task.Run(locate).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The locator degrades to defaults on bad files; an exception here is unexpected — keep the last facts.
                AppLog.Warn($"Locating ShareX failed ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        var current = installation;
        if (current.IsInstalled != previous.IsInstalled || !current.WatchesSameAs(previous))
        {
            AppLog.Info(current.IsInstalled
                ? $"ShareX found ({current.DetectedBy}); screenshots go to {string.Join(", ", current.Folders.Select(f => f.RelativePattern.Length > 0 ? $"{f.Root} ({f.RelativePattern})" : f.Root))}."
                : "ShareX is not installed.");
        }

        WatchConfiguration(current);
        bool changed = current.IsInstalled != previous.IsInstalled;
        if (enabled && current.IsInstalled)
        {
            if (watcher is null)
            {
                await StartWatchingAsync(current).ConfigureAwait(false);
                changed = true;
            }
            else if (watcher.Update(current))
            {
                // Whatever ShareX saved there meanwhile is still unseen; the watcher looks for it.
                AppLog.Info($"ShareX screenshot folders changed; watching {watcher.WatchedFolders.Count} folder(s).");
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
    private async Task StartWatchingAsync(ShareXInstallation current)
    {
        if (shutdown.IsCancellationRequested)
        {
            return; // finding the folder took longer than the exit waited: the history may be closed by now
        }

        // First activation: from now on, never the archive of screenshots taken before; the marker is stored when this
        // returns.
        var ledger = await keeper.OpenAsync().ConfigureAwait(false);
        var created = new ShareXScreenshotWatcher(current, DeliverAsync, maxItemBytes, ledger) { CatchUpLimit = CatchUpLimit, Time = time };

        // A folder may have come or gone, which Settings shows.
        created.EventsLost += (_, _) => RaiseStatusChanged();
        created.Start();
        Interlocked.Exchange(ref watcher, created);
        if (disposed)
        {
            StopWatching(); // the exit did not wait for a slow drive, and found no watcher yet
            return;
        }

        AppLog.Info($"Watching {created.WatchedFolders.Count} ShareX screenshot folder(s) for new screenshots.");

        // Watch BEFORE looking: a screenshot saved in between is then seen live rather than falling into a gap between the
        // two (the ledger drops doubles). Also at a first activation, for the moment between its marker and the watch.
        created.LookFrom(ledger.Since);
        StartFileSearch(current);
    }

    /// <summary>
    /// Starts, once per process and after <see cref="FileSearchDelay"/>, the one-time search for the files of ShareX
    /// screenshots stored before BetterClipboard kept a picture's file (<see cref="ScreenshotFileFinder.RunOnceAsync"/>, which
    /// does nothing when the store marks it done). Runs in the background; logged, never thrown.
    /// </summary>
    /// <param name="current">The location facts whose folders are searched.</param>
    private void StartFileSearch(ShareXInstallation current)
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

            await ScreenshotFileFinder.RunOnceAsync(history, ClipFilter.ShareX, FilesSearchedStateName, () => ListScreenshotFiles(current), "ShareX", shutdown.Token)
                .ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Lists the screenshot files of ShareX's folders, the way the catch-up finds them (the folders' patterns, image files,
    /// no thumbnails), whatever their age.
    /// </summary>
    /// <param name="current">The location facts.</param>
    /// <returns>The files; a folder that cannot be read is skipped (logged).</returns>
    private static IReadOnlyList<FileInfo> ListScreenshotFiles(ShareXInstallation current)
    {
        var files = new List<FileInfo>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var folder in current.WatchFolders.Where(Directory.Exists))
        {
            try
            {
                files.AddRange(new DirectoryInfo(folder).EnumerateFiles("*", options).Where(file => current.IsScreenshotFile(file.FullName)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Could not list a ShareX screenshots folder: {ex.Message}");
            }
        }

        return files;
    }

    /// <summary>Stops the folder watcher (not the configuration watch).</summary>
    /// <returns>Whether a watcher was running.</returns>
    private bool StopWatching()
    {
        var running = Interlocked.Exchange(ref watcher, null);
        if (running is null)
        {
            return false;
        }

        running.Dispose();
        AppLog.Info("Stopped watching ShareX screenshot folders.");
        return true;
    }

    /// <summary>Stores one screenshot through the history worker.</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>Whether it was stored (new or refreshed); <see langword="false"/> when the rules rejected it (paused, ignored, too large).</returns>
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

    /// <summary>
    /// Watches ShareX's personal folder for settings writes (<c>*.json</c>, not recursive — backups live in a
    /// subfolder) and re-locates after they settle. Re-created when the personal folder moves. Also without a ShareX, at the
    /// place where the folder would be: until 2026-12-23 one that went and came back was only noticed by the look every five
    /// minutes.
    /// </summary>
    /// <param name="current">Location facts.</param>
    private void WatchConfiguration(ShareXInstallation current)
    {
        string folder = current.PersonalFolder;
        if (string.Equals(configWatch?.Folder ?? string.Empty, folder, StringComparison.OrdinalIgnoreCase))
        {
            configWatch?.Check();
            return;
        }

        Interlocked.Exchange(ref configWatch, null)?.Dispose();
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            configDebounce ??= new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
            var created = new FolderWatch(folder, new FolderWatchOptions("ShareX's settings folder") { Filter = "*.json" }, _ => DebounceRefresh(), _ => DebounceRefresh());
            Interlocked.Exchange(ref configWatch, created);
            created.Start();
            if (disposed)
            {
                created.Dispose(); // the exit did not wait for a slow drive, and took what was there before
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            AppLog.Warn($"Cannot watch ShareX's settings folder ({ex.Message}); changes are picked up every {RefreshInterval.TotalMinutes:0} minutes.");
        }
    }

    /// <summary>(Re)arms the settings-change debounce.</summary>
    private void DebounceRefresh()
    {
        try
        {
            configDebounce?.Change(ConfigSettleDelay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Disposed while an event was in flight.
        }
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
            AppLog.Warn($"A ShareX status subscriber failed ({ex.GetType().Name}).");
        }
    }
}
