using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Imaging;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Turns every screenshot Windows' own tools save — Snipping Tool's auto-save and Win+PrtScn — into a history item the
/// moment its file in the Screenshots folder is complete (the panel's Snipping tab; CLAUDE.md §2.18).
/// </summary>
/// <remarks>
/// <para>
/// <b>Pipeline per file:</b>
/// <list type="bullet">
/// <item>one folder, not recursive: both tools save straight into it, and subfolders are the user's own sorting; watched by
/// its path, also when it is deleted, made again or replaced (<see cref="FolderWatch"/>);</item>
/// <item>image files only (<see cref="WindowsScreenshots.IsImageFile"/>); events for one path are waited out for
/// <see cref="SettleDelay"/>, and a file that cannot be read or stored yet comes again until it can
/// (<see cref="ScreenshotIntake"/>, which also looks for what nobody saw);</item>
/// <item>cloud placeholders (OneDrive "online-only") are never opened: reading one downloads it;</item>
/// <item>the file is read without keeping anybody out, and counts once it is all there (<see cref="ScreenshotReader"/>): a
/// writer that closes and reopens its file (WinRT's StorageFile does) must never be refused because of this;</item>
/// <item>a live event's file whose write time, once complete, is more than <see cref="WindowsScreenshots.FreshWriteWindow"/>
/// older than that event was copied or moved in, and is skipped (a look for missed files decides by the ledger's mark
/// instead);</item>
/// <item>animated GIFs and files over the size limit are skipped;</item>
/// <item>the capture: PNG (a PNG file's own bytes) + DIBV5, the tool named from the file name
/// (<see cref="WindowsScreenshots.Classify"/>), origin <see cref="ClipOrigin.WindowsScreenshot"/>.</item>
/// </list>
/// Files are processed one at a time; one that is not ready lets the others go first.
/// </para>
/// <para>
/// <b>Dedupe:</b> size, write time and content, not the path (<see cref="FileStamp"/>), so the several events of one save —
/// and a rename right after it, or a copy — import a file once. Across channels (Snipping Tool also copies every snip to the clipboard) the history's pixel hash merges the
/// file and the copy into one item.
/// </para>
/// <para>
/// <b>Threads.</b> <see cref="Start"/> and <see cref="Update"/> are for one caller at a time, and may wait for a slow drive;
/// everything else may be called from any thread at any time and never waits. No lock.
/// </para>
/// </remarks>
public sealed class WindowsScreenshotWatcher : IDisposable
{
    /// <summary>
    /// Attributes of a cloud placeholder whose data is not on this disk (recall on open / on data access, offline):
    /// opening one makes the sync engine download it.
    /// </summary>
    private const FileAttributes PlaceholderAttributes = (FileAttributes)0x00040000 | (FileAttributes)0x00400000 | FileAttributes.Offline;

    private readonly Func<ClipCapture, Task<bool>> deliver;
    private readonly Func<long> maxBytes;
    private readonly TimeProvider time;
    private readonly FileLedger ledger;
    private volatile WindowsScreenshotsLocation location;

    /// <summary>The folder's watch, from <see cref="Start"/> on, whether or not the folder exists.</summary>
    private FolderWatch? watch;

    /// <summary>The way of the files, made at the first use, once the properties are set.</summary>
    private ScreenshotIntake? intake;
    private volatile bool disposed;

    /// <summary>
    /// When the folder was last known to be the one that is watched. Only touched by <see cref="Start"/> and
    /// <see cref="Update"/>, which are for one caller at a time.
    /// </summary>
    private DateTimeOffset knownUntil;

    /// <summary>Creates a watcher (nothing is watched until <see cref="Start"/>).</summary>
    /// <param name="location">Where screenshots go (from <see cref="WindowsScreenshotsLocator"/>).</param>
    /// <param name="deliver">
    /// Stores a capture; returns whether it became (or refreshed) a history item. Called on a pool thread, one file at a time.
    /// When it fails, the file comes again later.
    /// </param>
    /// <param name="maxBytes">Current largest-item limit in bytes; bigger files are skipped before being read.</param>
    /// <param name="time">Clock for the fresh-write rule; defaults to the system clock.</param>
    /// <param name="ledger">Which files are dealt with; <see langword="null"/> begins a new one that knows everything up to now.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public WindowsScreenshotWatcher(WindowsScreenshotsLocation location, Func<ClipCapture, Task<bool>> deliver, Func<long> maxBytes, TimeProvider? time = null, FileLedger? ledger = null)
    {
        this.location = location ?? throw new ArgumentNullException(nameof(location));
        this.deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
        this.maxBytes = maxBytes ?? throw new ArgumentNullException(nameof(maxBytes));
        this.time = time ?? TimeProvider.System;
        this.ledger = ledger ?? new FileLedger(DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Raised after a new screenshot was dealt with — stored, merged, or deliberately skipped (paused, ignored, too large,
    /// an animation, undecodable, given up) — with the file's write time. Pool thread.
    /// </summary>
    /// <remarks>
    /// What is dealt with is kept in the ledger, for skips too: a screenshot taken while capture was paused must not be
    /// imported later by a look for missed files. Files copied or moved in are not screenshots and do not raise it.
    /// </remarks>
    public event EventHandler<DateTimeOffset>? Handled;

    /// <summary>
    /// Raised when change events may be missing: Windows dropped some (buffer overflow), or the folder appeared, went or was
    /// replaced (<see cref="WatchedFolder"/> then says whether there is one). The look for what was missed is on its way
    /// already — events are gone, the files are not. Pool thread.
    /// </summary>
    public event EventHandler? EventsLost;

    /// <summary>Quiet time after the last event for a file before it is read (the tool's write plus a margin).</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How long to keep checking a file that is incomplete before giving up on it. One that another program holds is tried for
    /// much longer (<see cref="ScreenshotIntake.IsHopeless(TimeSpan, TimeSpan)"/>).
    /// </summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>For formats without an end marker: how long size and write time must hold still to call the file complete.</summary>
    public TimeSpan StableDelay { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The most screenshots one look for missed files imports, asked at each look — the newest of those saved meanwhile
    /// (<see cref="Core.Settings.ListLimit"/>: 0 = every one, the default). The older ones are left out for good.
    /// </summary>
    public Func<int> CatchUpLimit { get; init; } = static () => 0;

    /// <summary>The location currently used.</summary>
    public WindowsScreenshotsLocation Location => location;

    /// <summary>The folder being watched, or <see langword="null"/> while there is none (it does not exist, or cannot be watched). Never waits.</summary>
    public string? WatchedFolder => Volatile.Read(ref watch) is { IsWatching: true } running ? running.Folder : null;

    /// <summary>The way of the files. Two threads that come first at the same time agree on one.</summary>
    private ScreenshotIntake Intake
    {
        get
        {
            var made = LazyInitializer.EnsureInitialized(ref intake, () => new ScreenshotIntake(
                new ScreenshotSource
                {
                    Label = "screenshot",
                    Find = Find,
                    Look = LookAsync,
                    Deliver = deliver,
                    Handled = written => Handled?.Invoke(this, written),
                    CatchUpLimit = CatchUpLimit,
                    SettleDelay = SettleDelay,
                    ReadTimeout = ReadTimeout,
                    Time = time,
                },
                ledger));
            if (disposed)
            {
                made.Dispose(); // Dispose came meanwhile, and may have found none yet
            }

            return made;
        }
    }

    /// <summary>
    /// Starts watching <see cref="Location"/>'s folder; one that does not exist is waited for (<see cref="EventsLost"/> tells
    /// when it is there).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The watcher was disposed.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        knownUntil = time.GetUtcNow();
        if (Volatile.Read(ref watch) is not null || location.Folder is not { } folder)
        {
            return;
        }

        FolderWatch created;
        try
        {
            created = new FolderWatch(folder, new FolderWatchOptions("The Screenshots folder"), e => OnFile(e.FullPath), OnInterrupted);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            AppLog.Warn($"Cannot watch the Screenshots folder: {ex.Message}");
            return;
        }

        Interlocked.Exchange(ref watch, created);
        created.Start();
        if (!created.IsWatching)
        {
            AppLog.Info("The Screenshots folder does not exist yet (Windows creates it with the first screenshot); waiting for it.");
        }

        if (disposed)
        {
            StopWatching(); // Dispose came meanwhile, and may have found no watch yet
        }
    }

    /// <summary>
    /// Switches to a new snapshot of the facts (the folder moved, Snipping Tool was installed). The same folder stays watched
    /// and is looked at (<see cref="FolderWatch.Check"/>); another one is watched from now on, and what was saved in it since
    /// the folder was last looked up is looked for.
    /// </summary>
    /// <param name="updated">The new facts.</param>
    /// <returns>Whether it is another folder now.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="updated"/> is <see langword="null"/>.</exception>
    public bool Update(WindowsScreenshotsLocation updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        // Not from the newest screenshot on: that one may have been saved in the old folder, after one in the new.
        var since = knownUntil;
        knownUntil = time.GetUtcNow();

        // Swap first: a file processed from now on is attributed with the new Snipping Tool path.
        var previous = location;
        location = updated;
        if (disposed)
        {
            return false;
        }

        if (updated.WatchesSameAs(previous) && Volatile.Read(ref watch) is { } running)
        {
            running.Check();
            return false;
        }

        StopWatching();
        Start();
        LookFrom(ledger.MissedSince(since));
        return !updated.WatchesSameAs(previous) || WatchedFolder is not null;
    }

    /// <summary>
    /// Has the folder looked through for screenshots nobody saw (BetterClipboard was not running): image files written after
    /// <paramref name="since"/> that were not dealt with, oldest first, at most the <see cref="CatchUpLimit"/> newest. Cloud
    /// placeholders are left alone. Returns at once. The look is owed from now on, also across an end of BetterClipboard.
    /// </summary>
    /// <param name="since">Only files written after this instant.</param>
    public void LookFrom(DateTimeOffset since)
    {
        if (!disposed)
        {
            Intake.LookFrom(since);
        }
    }

    /// <summary>Stops watching; queued and in-flight files are left to the next start, which finds them.</summary>
    public void Dispose()
    {
        disposed = true;
        StopWatching();
        Volatile.Read(ref intake)?.Dispose();
    }

    /// <summary>Stops like <see cref="Dispose"/>, and waits for the file that is being stored right now.</summary>
    /// <param name="patience">How long at most.</param>
    /// <returns>A task completing once the ledger says what is stored, or the time is over.</returns>
    public async Task StopAsync(TimeSpan patience)
    {
        Dispose();
        if (Volatile.Read(ref intake) is { } running)
        {
            await running.StopAsync(patience).ConfigureAwait(false);
        }
    }

    /// <summary>A file changed: an image goes on its way.</summary>
    /// <param name="path">Changed file.</param>
    private void OnFile(string path)
    {
        if (!disposed && WindowsScreenshots.IsImageFile(path))
        {
            Intake.Touch(path);
        }
    }

    /// <summary>Nobody watched the folder for a while: what was saved there since is looked for.</summary>
    /// <param name="watchedUntil">Up to when nothing was missed.</param>
    private void OnInterrupted(DateTimeOffset watchedUntil)
    {
        if (!disposed)
        {
            LookFrom(ledger.MissedSince(watchedUntil));
            EventsLost?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Lists the images in the folder that were written after a time; placeholders are left alone.</summary>
    /// <param name="since">The time.</param>
    /// <returns>The files, and whether the folder could be listed, if it is there.</returns>
    private (List<FileInfo> Files, bool IsAll) Find(DateTimeOffset since)
    {
        if (location.Folder is not { } folder || !Directory.Exists(folder))
        {
            return ([], true);
        }

        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            return ([.. new DirectoryInfo(folder).EnumerateFiles("*", options)
                .Where(file => file.LastWriteTimeUtc > since.UtcDateTime && WindowsScreenshots.IsImageFile(file.Name) && (file.Attributes & PlaceholderAttributes) == 0)], true);
        }
        catch (DirectoryNotFoundException)
        {
            // Deleted while it was read: its watch tells when there is one again.
            return ([], true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Could not scan the Screenshots folder ({ex.GetType().Name}); it is tried again.");
            return ([], false);
        }
    }

    /// <summary>
    /// Looks at one file: reads it without ever locking its writer out (see the class remarks), and converts it if it is all
    /// there.
    /// </summary>
    /// <param name="info">The file, which exists.</param>
    /// <param name="turn">Its turn.</param>
    /// <param name="isKnown">Whether what was read was dealt with under another name.</param>
    /// <param name="token">Ends the look.</param>
    /// <returns>What was found.</returns>
    /// <exception cref="OperationCanceledException">The watcher is shutting down.</exception>
    private async Task<ScreenshotLook> LookAsync(FileInfo info, PathTurn turn, Func<FileStamp, bool> isKnown, CancellationToken token)
    {
        var stamp = FileStamp.Of(info);
        if ((info.Attributes & PlaceholderAttributes) != 0)
        {
            return new ScreenshotLook(ScreenshotOutcome.NotOurs, stamp);
        }

        if (info.Length > maxBytes())
        {
            if (IsCopiedIn(turn, stamp))
            {
                return new ScreenshotLook(ScreenshotOutcome.NotNew, stamp);
            }

            AppLog.Info($"Skipped a {info.Length:N0}-byte screenshot (over the size limit).");
            return new ScreenshotLook(ScreenshotOutcome.LeftOut, stamp);
        }

        var (bytes, read) = await ScreenshotReader.ReadAsync(info, turn, StableDelay, token).ConfigureAwait(false);
        if (bytes is null)
        {
            return read;
        }

        stamp = read.Stamp;
        if (isKnown(stamp))
        {
            return new ScreenshotLook(ScreenshotOutcome.Known, stamp);
        }

        if (IsCopiedIn(turn, stamp))
        {
            AppLog.Info("Skipped an image copied or moved into the Screenshots folder (not a new screenshot).");
            return new ScreenshotLook(ScreenshotOutcome.NotNew, stamp);
        }

        if (Path.GetExtension(turn.Path).Equals(".gif", StringComparison.OrdinalIgnoreCase)
            && await ImageCodec.GetFrameCountAsync(bytes, token).ConfigureAwait(false) > 1)
        {
            AppLog.Info("Skipped an animated GIF in the Screenshots folder (a recording, not a screenshot).");
            return new ScreenshotLook(ScreenshotOutcome.LeftOut, stamp);
        }

        IReadOnlyList<ClipFormatData> formats;
        try
        {
            formats = await ImageCodec.ToClipboardFormatsAsync(bytes, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Complete by its own markers yet not decodable (a codec Windows lacks, a damaged file): retrying gains nothing.
            AppLog.Warn($"A screenshot file could not be decoded ({ex.GetType().Name}).");
            return new ScreenshotLook(ScreenshotOutcome.LeftOut, stamp);
        }

        return new ScreenshotLook(ScreenshotOutcome.Ready, stamp, new ClipCapture
        {
            Formats = formats,
            CapturedAtUtc = stamp.WrittenUtc,
            Source = WindowsScreenshots.SourceFor(WindowsScreenshots.Classify(turn.Path), location.SnippingToolPath),
            Origin = ClipOrigin.WindowsScreenshot,

            // The file and its details as read: the card's menu acts on it while it exists (CLAUDE.md §2.49).
            File = SourceFile.FromDisk(info, bytes),
        });
    }

    /// <summary>
    /// Whether a file was copied or moved in rather than taken: a live event for a file that was written long before it. By
    /// the time of the event, not by now: a new screenshot that another program held for an hour is still a new one.
    /// </summary>
    /// <param name="turn">The file's turn.</param>
    /// <param name="stamp">Its version.</param>
    /// <returns>Whether it was; never for a file that a look for missed ones found.</returns>
    private bool IsCopiedIn(PathTurn turn, FileStamp stamp) =>
        !turn.IsOwed && !WindowsScreenshots.IsFresh(stamp.WrittenUtc, time.GetUtcNow() - turn.SinceEvent);

    /// <summary>Ends the folder's watch. Never waits, also not for a slow drive: neither must the exit.</summary>
    private void StopWatching() => Interlocked.Exchange(ref watch, null)?.Dispose();
}
