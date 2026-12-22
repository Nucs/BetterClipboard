using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Integrations;

/// <summary>What a <see cref="FolderWatch"/> reports.</summary>
/// <param name="Label">The folder in words for the log ("The Screenshots folder"): its path never is, it can hold a name.</param>
internal sealed record FolderWatchOptions(string Label)
{
    /// <summary>Which files, as <see cref="FileSystemWatcher.Filter"/> takes it.</summary>
    public string Filter { get; init; } = "*";

    /// <summary>Whether subfolders are watched too.</summary>
    public bool Recursive { get; init; }

    /// <summary>Whether a deleted file is reported.</summary>
    public bool Deletions { get; init; }

    /// <summary>Which changes of a file count.</summary>
    public NotifyFilters Notify { get; init; } = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
}

/// <summary>
/// Watches the files of a folder <b>by its path</b>, for as long as BetterClipboard runs: the folder may be missing at first,
/// be deleted and made again, be renamed away or be replaced by another one; whatever has the path is watched.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why Windows' own watch is not enough.</b> It belongs to the folder, not to the path. When the folder is deleted it
/// reports an error once and ends; when the folder is renamed it follows it to its new place and says nothing. Every watch
/// here used to stop at that: the path was still the same, so nobody looked twice, and no screenshot reached the history
/// until the next start (the review of 2026-12-22).
/// </para>
/// <para>
/// <b>How.</b> A second watch on the folder above notices this folder's name coming and going, and sets the first one up
/// again at once. What neither can see (the folder above was missing too, a redirected path leads elsewhere now) is found by
/// <see cref="Check"/>, which the owner calls every few minutes: it compares the folder the path leads to with the one that
/// is watched.
/// </para>
/// <para>
/// <b>Events can be lost</b> while no watch is up, and when more happens at once than Windows' buffer holds. The owner is
/// told each time (<c>interrupted</c>) and looks for itself: the files are still there.
/// </para>
/// <para>
/// Thread-safe. The callbacks come on thread-pool threads, several at a time. <see cref="IsWatching"/> and
/// <see cref="Dispose"/> never wait, also while a network folder takes its time to answer: the slow calls happen under a
/// lock that neither takes.
/// </para>
/// </remarks>
internal sealed class FolderWatch : IDisposable
{
    /// <summary>
    /// A watch that ends sooner than this after it was set up is not set up again at once: one on a failing network folder
    /// would end, start and end in a loop. <see cref="Check"/> tries again.
    /// </summary>
    private const long ShortLifeMs = 2_000;

    /// <summary>64 KB, the documented maximum: a burst of files must not overflow the default 8 KB.</summary>
    private const int BufferBytes = 64 * 1024;

    private readonly FolderWatchOptions options;
    private readonly string? parent;
    private readonly string name;
    private readonly Action<FileSystemEventArgs> changed;
    private readonly Action interrupted;

    /// <summary>Held while a watch is set up or taken down, which may wait for a drive; never by the owner's reads.</summary>
    private readonly Lock arming = new();

    /// <summary>The watch on the folder; <see langword="null"/> while there is none to watch.</summary>
    private FileSystemWatcher? folderWatcher;

    /// <summary>The watch on the folder above, for this folder's name; <see langword="null"/> while there is none.</summary>
    private FileSystemWatcher? parentWatcher;

    /// <summary>Which folder is watched (<see cref="IdentityOf"/>), and which one above it. Under <see cref="arming"/>.</summary>
    private string? folderIdentity, parentIdentity;

    /// <summary>When each watch was set up (<see cref="Environment.TickCount64"/>). Under <see cref="arming"/>.</summary>
    private long folderArmedAt, parentArmedAt;

    private volatile bool disposed;

    /// <summary>Creates a watch; nothing is watched until <see cref="Start"/>.</summary>
    /// <param name="folder">The folder's full path; it need not exist.</param>
    /// <param name="options">What to report.</param>
    /// <param name="changed">
    /// Called for every change of a file (a <see cref="RenamedEventArgs"/> for a rename), several times for one save. Must be
    /// quick: events wait in Windows' buffer meanwhile.
    /// </param>
    /// <param name="interrupted">
    /// Called when events may have been lost, or the folder appeared, went or was replaced: look for yourself.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="folder"/> is null or blank, or not a valid path.</exception>
    /// <exception cref="ArgumentNullException">Another argument is <see langword="null"/>.</exception>
    public FolderWatch(string folder, FolderWatchOptions options, Action<FileSystemEventArgs> changed, Action interrupted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(interrupted);
        Folder = folder;
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        parent = Path.GetDirectoryName(full);
        name = Path.GetFileName(full);
        this.options = options;
        this.changed = changed;
        this.interrupted = interrupted;
    }

    /// <summary>The folder's path as it was given.</summary>
    public string Folder { get; }

    /// <summary>Whether subfolders are watched too.</summary>
    public bool Recursive => options.Recursive;

    /// <summary>Whether a folder is watched right now; <see langword="false"/> while there is none at the path. Never waits.</summary>
    public bool IsWatching => Volatile.Read(ref folderWatcher) is not null;

    /// <summary>
    /// Starts watching: the folder when it is there, and in any case for it to come. Tells nobody about the folder it finds
    /// (<c>interrupted</c> is for changes). May wait for a slow drive.
    /// </summary>
    public void Start()
    {
        lock (arming)
        {
            // The folder above first: from then on nothing that happens to this one goes unnoticed.
            ArmParent();
            ArmFolder();
        }
    }

    /// <summary>
    /// Looks whether the path still leads to the folder that is watched, and follows it when it does not (see the class
    /// remarks). Cheap: two opens of a folder. May wait for a slow drive.
    /// </summary>
    /// <returns>
    /// Whether something changed: the folder is there now, it is gone, or it is another one. The caller then looks for what
    /// it missed; <c>interrupted</c> is not called.
    /// </returns>
    public bool Check()
    {
        lock (arming)
        {
            if (disposed)
            {
                return false;
            }

            if (Volatile.Read(ref parentWatcher) is null || (parent is not null && IdentityOf(parent) != parentIdentity))
            {
                ArmParent();
            }

            string? now = IdentityOf(Folder);
            bool watched = IsWatching;
            if (watched ? now == folderIdentity : now is null)
            {
                return false;
            }

            ArmFolder();

            // A folder that is there but cannot be watched (no rights) is no news: this look comes every few minutes.
            return watched || IsWatching;
        }
    }

    /// <summary>Stops watching. Callbacks under way still end; none begins afterwards.</summary>
    public void Dispose()
    {
        disposed = true;

        // Without the lock, which a slow drive may hold for a while: whoever sets a watch up looks at the flag afterwards.
        Close(ref folderWatcher);
        Close(ref parentWatcher);
    }

    /// <summary>Sets the watch on the folder up when there is one, in place of an earlier watch. The caller holds <see cref="arming"/>.</summary>
    private void ArmFolder()
    {
        Close(ref folderWatcher);
        folderIdentity = disposed ? null : IdentityOf(Folder);
        if (folderIdentity is null)
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(Folder, options.Filter)
            {
                IncludeSubdirectories = options.Recursive,
                NotifyFilter = options.Notify,
                InternalBufferSize = BufferBytes,
            };
            watcher.Created += (_, e) => OnFile(e);
            watcher.Changed += (_, e) => OnFile(e);
            watcher.Renamed += (_, e) => OnFile(e);
            if (options.Deletions)
            {
                watcher.Deleted += (_, e) => OnFile(e);
            }

            watcher.Error += (_, e) => OnFolderWatchFailed(watcher, e.GetException());
            Publish(ref folderWatcher, watcher);
            folderArmedAt = Environment.TickCount64;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Gone since the look above, or nobody may watch it: Check tries again.
            AppLog.Warn($"{options.Label} cannot be watched ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// Sets the watch for the folder's name up on the folder above, when there is one, in place of an earlier watch. The
    /// caller holds <see cref="arming"/>.
    /// </summary>
    private void ArmParent()
    {
        Close(ref parentWatcher);
        parentIdentity = disposed || parent is null ? null : IdentityOf(parent);
        if (parentIdentity is null)
        {
            return;
        }

        try
        {
            // Folders only, and only this name: whatever else lies there is none of our business. The attributes tell when it
            // becomes a link.
            var watcher = new FileSystemWatcher(parent!, name)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.Attributes,
            };
            watcher.Created += (_, _) => OnFolderCameOrWent();
            watcher.Deleted += (_, _) => OnFolderCameOrWent();
            watcher.Renamed += (_, _) => OnFolderCameOrWent();
            watcher.Changed += (_, _) => OnFolderAttributesChanged();
            watcher.Error += (_, e) => OnParentWatchFailed(watcher, e.GetException());
            Publish(ref parentWatcher, watcher);
            parentArmedAt = Environment.TickCount64;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Only the quick notice is missing then: Check still finds the folder, minutes later.
            AppLog.Info($"{options.Label} cannot be waited for ({ex.GetType().Name}); it is looked for every few minutes.");
        }
    }

    /// <summary>Turns a watch on and puts it into its field, unless this object was disposed meanwhile.</summary>
    /// <param name="field">Where it goes.</param>
    /// <param name="watcher">The watch, with its handlers.</param>
    /// <exception cref="IOException">The folder is gone.</exception>
    /// <exception cref="ArgumentException">Windows refuses to watch it.</exception>
    private void Publish(ref FileSystemWatcher? field, FileSystemWatcher watcher)
    {
        try
        {
            // Before it is on: an error in its first instant must find it in its field.
            Volatile.Write(ref field, watcher);
            watcher.EnableRaisingEvents = true;
        }
        catch (ObjectDisposedException)
        {
            return; // this object was disposed between the two lines, and took the watch with it
        }
        catch
        {
            Close(ref field);
            throw;
        }

        if (disposed)
        {
            Close(ref field);
        }
    }

    /// <summary>The folder appeared, went, or was renamed (to or from its name): whatever is there now is watched.</summary>
    private void OnFolderCameOrWent()
    {
        lock (arming)
        {
            if (disposed)
            {
                return;
            }

            ArmFolder();
        }

        AppLog.Info($"{options.Label} {(IsWatching ? "is there (again); watching it" : "is gone; waiting for it")}.");
        Interrupt();
    }

    /// <summary>
    /// The folder's attributes changed: a plain folder may have become a link, which is how one is made (<c>mklink /J</c>
    /// makes the folder, then turns it). The watch set up in between is on the plain folder, and hears nothing of what is
    /// saved behind the link. Anything else (hidden, not indexed) leaves the same folder, which <see cref="Check"/> sees.
    /// </summary>
    private void OnFolderAttributesChanged()
    {
        if (Check())
        {
            AppLog.Info($"{options.Label} {(IsWatching ? "is another one now; watching it" : "is gone; waiting for it")}.");
            Interrupt();
        }
    }

    /// <summary>
    /// The watch on the folder failed: too much at once for its buffer (it goes on by itself), or it ended because the folder
    /// was deleted or its drive went.
    /// </summary>
    /// <param name="failed">The watch.</param>
    /// <param name="failure">What it reported; only its type is logged, the text can hold a path.</param>
    private void OnFolderWatchFailed(FileSystemWatcher failed, Exception failure)
    {
        if (failure is not InternalBufferOverflowException)
        {
            lock (arming)
            {
                if (disposed || !ReferenceEquals(Volatile.Read(ref folderWatcher), failed))
                {
                    return; // the last word of a watch that was replaced already
                }

                if (Environment.TickCount64 - folderArmedAt < ShortLifeMs)
                {
                    Close(ref folderWatcher);
                }
                else
                {
                    ArmFolder();
                }
            }
        }

        AppLog.Warn($"{options.Label}: the watch reported an error ({failure.GetType().Name}); {(IsWatching ? "it goes on" : "waiting for the folder")}.");
        Interrupt();
    }

    /// <summary>The watch on the folder above failed: set up again when it ended, and the folder is looked at once.</summary>
    /// <param name="failed">The watch.</param>
    /// <param name="failure">What it reported.</param>
    private void OnParentWatchFailed(FileSystemWatcher failed, Exception failure)
    {
        bool endedAtOnce = false;
        lock (arming)
        {
            if (disposed || !ReferenceEquals(Volatile.Read(ref parentWatcher), failed))
            {
                return;
            }

            if (failure is not InternalBufferOverflowException)
            {
                endedAtOnce = Environment.TickCount64 - parentArmedAt < ShortLifeMs;
                Close(ref parentWatcher);
            }
        }

        // Check sets it up again, which must not happen in a loop (ShortLifeMs): then its regular call does.
        if (!endedAtOnce && Check())
        {
            Interrupt();
        }
    }

    /// <summary>Hands a change on, and keeps an exception from leaving the watch's own thread, which would end the process.</summary>
    /// <param name="e">The change.</param>
    private void OnFile(FileSystemEventArgs e)
    {
        if (disposed)
        {
            return;
        }

        try
        {
            changed(e);
        }
        catch (Exception ex)
        {
            AppLog.Error($"{options.Label}: a change could not be handled.", ex);
        }
    }

    /// <summary>Tells the owner to look for itself; guarded like <see cref="OnFile"/>.</summary>
    private void Interrupt()
    {
        if (disposed)
        {
            return;
        }

        try
        {
            interrupted();
        }
        catch (Exception ex)
        {
            AppLog.Error($"{options.Label}: an interruption could not be handled.", ex);
        }
    }

    /// <summary>Takes a watch out of its field and ends it.</summary>
    /// <param name="field">The field.</param>
    private static void Close(ref FileSystemWatcher? field)
    {
        if (Interlocked.Exchange(ref field, null) is { } watcher)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    /// <summary>
    /// Which folder a path leads to right now: its volume and its number there, which another folder of the same name does
    /// not have.
    /// </summary>
    /// <param name="path">The path; links and junctions in it are followed.</param>
    /// <returns>
    /// The identity; empty for a folder that is there but does not tell (some network drives, no rights): such ones are all
    /// taken for the same; <see langword="null"/> when there is no folder.
    /// </returns>
    internal static string? IdentityOf(string path)
    {
        using var handle = NativeMethods.CreateFile(path, NativeMethods.FILE_READ_ATTRIBUTES, NativeMethods.FILE_SHARE_EVERYTHING, 0, NativeMethods.OPEN_EXISTING, NativeMethods.FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (handle.IsInvalid || !NativeMethods.GetFileInformationByHandle(handle, out var info))
        {
            return Directory.Exists(path) ? string.Empty : null;
        }

        return (info.dwFileAttributes & (uint)FileAttributes.Directory) == 0
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"{info.dwVolumeSerialNumber:x8}-{info.nFileIndexHigh:x8}{info.nFileIndexLow:x8}");
    }
}
