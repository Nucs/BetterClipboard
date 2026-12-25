using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Imaging;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Turns every screenshot ShareX saves into a history item the moment the file is complete.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why files and not ShareX's history database:</b> ShareX writes the image to its final path right
/// after capture, but appends its <c>History.db</c> row only when the whole task ends — after any
/// upload, and not at all when history saving is off. The file is the earliest reliable signal.
/// </para>
/// <para>
/// <b>Pipeline per file:</b>
/// <list type="bullet">
/// <item>only paths that <see cref="ShareXInstallation.IsScreenshotFile"/> accepts (image extension, not a
/// thumbnail, in a folder ShareX's patterns produce); the folders are watched by their paths, also when one is deleted, made
/// again or replaced (<see cref="FolderWatch"/>);</item>
/// <item>events for one path are waited out for <see cref="SettleDelay"/>, and a file that cannot be read or stored yet comes
/// again until it can (<see cref="ScreenshotIntake"/>, which also looks for what nobody saw);</item>
/// <item>the file is read without keeping anybody out, and counts once it is all there (<see cref="ScreenshotReader"/>):
/// ShareX itself, and the programs it runs on a new screenshot, may write to it at any moment;</item>
/// <item>it is decoded (again until <see cref="ReadTimeout"/>, in case the write is still settling);</item>
/// <item>animated GIFs (screen recordings) and files over the size limit are skipped;</item>
/// <item>the capture goes out with <see cref="ClipOrigin.ShareX"/>.</item>
/// </list>
/// Files are processed one at a time; one that is not ready lets the others go first.
/// </para>
/// <para>
/// <b>Dedupe:</b> path, size and write time stop the several events of one save from importing twice; a look for missed
/// files goes by size, write time and content whatever the name (<see cref="FileStamp"/>), so a renamed folder brings
/// nothing back.
/// Across channels (ShareX also copying the screenshot to the clipboard) the history's pixel hash merges
/// the file and the clipboard copy into one item.
/// </para>
/// <para>
/// <b>Threads.</b> <see cref="Start"/> and <see cref="Update"/> are for one caller at a time, and may wait for a slow drive;
/// everything else may be called from any thread at any time and never waits. No lock.
/// </para>
/// </remarks>
public sealed class ShareXScreenshotWatcher : IDisposable
{
    private readonly Func<ClipCapture, Task<bool>> deliver;
    private readonly Func<long> maxBytes;
    private readonly FileLedger ledger;

    /// <summary>One watch per folder of <see cref="ShareXInstallation.WatchFolders"/>, whether or not it exists; replaced as a whole.</summary>
    private FolderWatch[] watches = [];

    /// <summary>The way of the files, made at the first use, once the properties are set.</summary>
    private ScreenshotIntake? intake;
    private volatile ShareXInstallation installation;
    private volatile bool disposed;

    /// <summary>
    /// When ShareX's folders were last known to be the ones that are watched. Only touched by <see cref="Start"/> and
    /// <see cref="Update"/>, which are for one caller at a time.
    /// </summary>
    private DateTimeOffset knownUntil;

    /// <summary>
    /// Creates a watcher (nothing is watched until <see cref="Start"/>).
    /// </summary>
    /// <param name="installation">Where ShareX saves screenshots (from <see cref="ShareXLocator"/>).</param>
    /// <param name="deliver">
    /// Stores a capture; returns whether it became (or refreshed) a history item. Called on a pool thread, one file at a time.
    /// When it fails, the file comes again later.
    /// </param>
    /// <param name="maxBytes">Current largest-item limit in bytes; bigger files are skipped before being read.</param>
    /// <param name="ledger">Which files are dealt with; <see langword="null"/> begins a new one that knows everything up to now.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public ShareXScreenshotWatcher(ShareXInstallation installation, Func<ClipCapture, Task<bool>> deliver, Func<long> maxBytes, FileLedger? ledger = null)
    {
        this.installation = installation ?? throw new ArgumentNullException(nameof(installation));
        this.deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
        this.maxBytes = maxBytes ?? throw new ArgumentNullException(nameof(maxBytes));
        this.ledger = ledger ?? new FileLedger(DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Raised after a screenshot file was dealt with — stored, merged, or deliberately skipped (paused,
    /// ignored, too large, an animation, given up) — with the file's write time. Pool thread.
    /// </summary>
    /// <remarks>
    /// What is dealt with is kept in the ledger, for skips too: a screenshot taken while capture was paused must not be
    /// imported later by a look for missed files.
    /// </remarks>
    public event EventHandler<DateTimeOffset>? Handled;

    /// <summary>
    /// Raised when change events may be missing: Windows dropped some (buffer overflow, network folder hiccup), or a folder
    /// appeared, went or was replaced (<see cref="WatchedFolders"/> then has the ones there are). The look for what was missed
    /// is on its way already — events are gone, the files are not. Pool thread.
    /// </summary>
    public event EventHandler? EventsLost;

    /// <summary>Quiet time after the last event for a file before it is read (ShareX's write plus a margin).</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How long to keep retrying a file that does not decode yet before giving up on it. One that another program holds is
    /// tried for much longer (<see cref="ScreenshotIntake.IsHopeless(TimeSpan, TimeSpan)"/>).
    /// </summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>For formats without an end marker (TIFF, WebP): how long size and write time must hold still to call the file complete.</summary>
    public TimeSpan StableDelay { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// The most screenshots one look for missed files imports, asked at each look — the newest of those saved meanwhile
    /// (<see cref="Core.Settings.ListLimit"/>: 0 = every one, the default). The older ones are left out for good.
    /// </summary>
    public Func<int> CatchUpLimit { get; init; } = static () => 0;

    /// <summary>The clock; the tests have one they can move.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>The installation currently watched.</summary>
    public ShareXInstallation Installation => installation;

    /// <summary>Folders actually being watched (existing ones among <see cref="ShareXInstallation.WatchFolders"/>). Never waits.</summary>
    public IReadOnlyList<string> WatchedFolders => [.. Volatile.Read(ref watches).Where(w => w.IsWatching).Select(w => w.Folder)];

    /// <summary>The way of the files. Two threads that come first at the same time agree on one.</summary>
    private ScreenshotIntake Intake
    {
        get
        {
            var made = LazyInitializer.EnsureInitialized(ref intake, () => new ScreenshotIntake(
                new ScreenshotSource
                {
                    Label = "ShareX screenshot",
                    Find = Find,
                    Look = LookAsync,
                    Deliver = deliver,
                    Handled = written => Handled?.Invoke(this, written),
                    CatchUpLimit = CatchUpLimit,
                    RenamedIsNew = true,
                    SettleDelay = SettleDelay,
                    ReadTimeout = ReadTimeout,
                    Time = Time,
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
    /// Starts watching every folder of <see cref="Installation"/> (recursively); one that does not exist is waited for
    /// (<see cref="EventsLost"/> tells when it is there). Nothing while folders are watched already.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The watcher was disposed.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        knownUntil = Time.GetUtcNow();
        if (Volatile.Read(ref watches).Length == 0)
        {
            WatchFolders(installation.WatchFolders);
        }
    }

    /// <summary>
    /// Switches to a re-located installation (ShareX's settings changed). A folder that is still among ShareX's stays watched
    /// without a gap, new ones are watched from now on, and what was saved in them since ShareX's folders were last looked up
    /// is looked for. The folders that stay are looked at (<see cref="FolderWatch.Check"/>).
    /// </summary>
    /// <param name="updated">The new location facts.</param>
    /// <returns>Whether ShareX's folders are other ones now.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="updated"/> is <see langword="null"/>.</exception>
    public bool Update(ShareXInstallation updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        // Not from the newest screenshot on: that one may have been saved in a folder that was known, after one in the folder
        // that was not.
        var since = knownUntil;
        knownUntil = Time.GetUtcNow();

        // Swap first: matching (IsScreenshotFile) uses the new rules even when the roots stay the same.
        installation = updated;
        if (disposed)
        {
            return false;
        }

        var before = Volatile.Read(ref watches);
        if (before.Select(w => w.Folder).SequenceEqual(updated.WatchFolders, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var watch in before)
            {
                watch.Check();
            }

            return false;
        }

        WatchFolders(updated.WatchFolders);
        LookFrom(ledger.MissedSince(since));
        return true;
    }

    /// <summary>
    /// Has the folders looked through for screenshots nobody saw (BetterClipboard was not running): files written after
    /// <paramref name="since"/> that were not dealt with, oldest first, at most the <see cref="CatchUpLimit"/> newest. Returns
    /// at once. The look is owed from now on, also across an end of BetterClipboard.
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

    /// <summary>Watches exactly these folders: those that are watched already stay, the others go, the new ones start.</summary>
    /// <param name="folders">The folders.</param>
    private void WatchFolders(IReadOnlyList<string> folders)
    {
        var before = Volatile.Read(ref watches);
        var after = new List<FolderWatch>();
        var added = new List<FolderWatch>();
        foreach (var folder in folders)
        {
            if (before.FirstOrDefault(w => string.Equals(w.Folder, folder, StringComparison.OrdinalIgnoreCase)) is { } running)
            {
                after.Add(running);
                running.Check();
                continue;
            }

            try
            {
                var watch = new FolderWatch(folder, new FolderWatchOptions("A ShareX screenshots folder") { Recursive = true }, e => OnFile(e.FullPath), OnInterrupted);
                after.Add(watch);
                added.Add(watch);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                AppLog.Warn($"Cannot watch a ShareX screenshots folder: {ex.Message}");
            }
        }

        Interlocked.Exchange(ref watches, [.. after]);
        foreach (var gone in before.Except(after))
        {
            gone.Dispose();
        }

        foreach (var watch in added)
        {
            watch.Start();
            if (!watch.IsWatching)
            {
                AppLog.Info("A ShareX screenshots folder does not exist yet; waiting for it.");
            }
        }

        if (disposed)
        {
            StopWatching(); // Dispose came meanwhile, and may have taken the watches before these
        }
    }

    /// <summary>A file changed: a screenshot goes on its way.</summary>
    /// <param name="path">Changed file.</param>
    private void OnFile(string path)
    {
        if (!disposed && installation.IsScreenshotFile(path))
        {
            Intake.Touch(path);
        }
    }

    /// <summary>Nobody watched a folder for a while: what was saved there since is looked for.</summary>
    /// <param name="watchedUntil">Up to when nothing was missed.</param>
    private void OnInterrupted(DateTimeOffset watchedUntil)
    {
        if (!disposed)
        {
            LookFrom(ledger.MissedSince(watchedUntil));
            EventsLost?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Lists ShareX's screenshots written after a time.</summary>
    /// <param name="since">The time.</param>
    /// <returns>The files, and whether every folder that is there could be listed.</returns>
    private (List<FileInfo> Files, bool IsAll) Find(DateTimeOffset since)
    {
        var current = installation;
        var files = new List<FileInfo>();
        bool isAll = true;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var folder in current.WatchFolders.Where(Directory.Exists))
        {
            try
            {
                files.AddRange(new DirectoryInfo(folder).EnumerateFiles("*", options)
                    .Where(file => file.LastWriteTimeUtc > since.UtcDateTime && current.IsScreenshotFile(file.FullName)));
            }
            catch (DirectoryNotFoundException)
            {
                // Deleted while it was read: its watch tells when there is one again.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                isAll = false;
                AppLog.Warn($"Could not scan a ShareX screenshots folder ({ex.GetType().Name}); it is tried again.");
            }
        }

        return (files, isAll);
    }

    /// <summary>Looks at one file: reads it, and decodes it if it is all there; skips animations and oversize files.</summary>
    /// <param name="info">The file, which exists.</param>
    /// <param name="turn">Its turn.</param>
    /// <param name="isKnown">Whether what was read was dealt with under another name.</param>
    /// <param name="token">Ends the look.</param>
    /// <returns>What was found.</returns>
    /// <exception cref="OperationCanceledException">The watcher is shutting down.</exception>
    private async Task<ScreenshotLook> LookAsync(FileInfo info, PathTurn turn, Func<FileStamp, bool> isKnown, CancellationToken token)
    {
        var stamp = FileStamp.Of(info);
        if (info.Length > maxBytes())
        {
            AppLog.Info($"Skipped a {info.Length:N0}-byte ShareX screenshot (over the size limit).");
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

        if (string.Equals(Path.GetExtension(turn.Path), ".gif", StringComparison.OrdinalIgnoreCase)
            && await ImageCodec.GetFrameCountAsync(bytes, token).ConfigureAwait(false) > 1)
        {
            AppLog.Info("Skipped an animated GIF from ShareX (a screen recording, not a screenshot).");
            return new ScreenshotLook(ScreenshotOutcome.LeftOut, stamp);
        }

        IReadOnlyList<ClipFormatData> formats;
        try
        {
            formats = await ImageCodec.ToClipboardFormatsAsync(bytes, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The decoder rejected a file that may still be incomplete.
            return new ScreenshotLook(ScreenshotOutcome.Incomplete, stamp, Why: ex.GetType().Name);
        }

        return new ScreenshotLook(ScreenshotOutcome.Ready, stamp, new ClipCapture
        {
            Formats = formats,
            CapturedAtUtc = stamp.WrittenUtc,
            Source = new SourceAppInfo("ShareX", installation.ExecutablePath, "ShareX"),
            Origin = ClipOrigin.ShareX,

            // The file and its details as read now, kept with the entry: the card's menu can then copy its path, open it or
            // its folder, and still tell what it was after it is gone (CLAUDE.md §2.49).
            File = SourceFile.FromDisk(info, bytes),
        });
    }

    /// <summary>Ends every folder's watch. Never waits, also not for a slow drive: neither must the exit.</summary>
    private void StopWatching()
    {
        foreach (var watch in Interlocked.Exchange(ref watches, []))
        {
            watch.Dispose();
        }
    }
}
