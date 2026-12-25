using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;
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
/// be deleted and made again (alone, or together with the folders above it), be renamed away or be replaced by another one;
/// whatever has the path is watched, a moment later.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why Windows' own watch is not enough.</b> It belongs to the folder, not to the path. When the folder is deleted it
/// reports an error once and ends; when the folder is renamed it follows it to its new place and says nothing. Every watch
/// here used to stop at that: the path was still the same, so nobody looked twice, and no screenshot reached the history
/// until the next start (the review of 2026-12-22).
/// </para>
/// <para>
/// <b>How.</b> Two more watches wait for names: one on the deepest folder above that is there, for the next name on the way
/// down, and one above that, for that folder's own name. Windows refuses to rename or delete any folder above a watched one,
/// so nothing on the path can change without one of the three being told. Whatever they are told leads to the same
/// <see cref="Look"/>: it reads how things are now and puts the watches where they belong, from the top down, and reads again
/// until nothing had to be moved. What no watch can see (a drive that was away altogether, a link further up that leads
/// elsewhere now) is found by the same look, which also comes by itself every <see cref="LookInterval"/>, and soon after
/// something failed.
/// </para>
/// <para>
/// <b>Events can be lost</b> while no watch is up, and when more happens at once than Windows' buffer holds. The owner is
/// told each time, with the time up to which nothing was missed (<c>interrupted</c>), and looks for itself: the files are
/// still there.
/// </para>
/// <para>
/// <b>Threads.</b> No lock: the look is the only one that touches the watches, and there is only ever one
/// (<see cref="CoalescedWork"/>). Everybody else asks for it and goes on: <see cref="Check"/>, <see cref="IsWatching"/> and
/// <see cref="Dispose"/> never wait, also while a network folder takes a minute to answer. The callbacks come on
/// thread-pool threads, several at a time.
/// </para>
/// </remarks>
internal sealed class FolderWatch : IDisposable
{
    /// <summary>How often the look comes by itself when all is well.</summary>
    internal static readonly TimeSpan LookInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The first pause after something failed, and after a watch that ended young; doubled every time, up to
    /// <see cref="LookInterval"/>. A watch on a failing network folder would otherwise end, start and end in a loop.
    /// </summary>
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2);

    /// <summary>A watch that lived at least this long before it ended is set up again at once.</summary>
    private const long GrownUpMs = 60_000;

    /// <summary>64 KB, the documented maximum: a burst of files must not overflow the default 8 KB.</summary>
    private const int BufferBytes = 64 * 1024;

    /// <summary>
    /// The most times one look puts watches in place before it lets others have the thread: a folder that is swapped without
    /// a pause gets its next look from the events of that.
    /// </summary>
    private const int MaxRounds = 10;

    private readonly FolderWatchOptions options;
    private readonly string full;
    private readonly Action<FileSystemEventArgs> changed;
    private readonly Action<DateTimeOffset> interrupted;
    private readonly CoalescedWork look;
    private readonly Timer again;
    private volatile bool disposed;

    // From here on everything is the look's own: plain fields, touched by one run at a time (CoalescedWork).

    /// <summary>The watch on the folder's files. Others only read whether it is there (<see cref="IsWatching"/>).</summary>
    private readonly Post files = new();

    /// <summary>The watch for the next name on the way down, on the deepest folder above that is there.</summary>
    private readonly Post nextName = new();

    /// <summary>The watch for that folder's own name, on the one above it.</summary>
    private readonly Post ownName = new();

    /// <summary>Up to when nothing can have been missed: the start of the last look that found everything as it should be.</summary>
    private DateTimeOffset watchedUntil;

    private bool started;

    /// <summary>Looks in a row that could not do what they should, or watches that ended young: how long the next pause is.</summary>
    private int failures;

    /// <summary>The last failure that was logged, so that the same one every few minutes is one line.</summary>
    private string? complaint;

    /// <summary>The pause until the next look (<see cref="NextLook"/>).</summary>
    private double nextLookMs;

    /// <summary>Creates a watch; nothing is watched until <see cref="Start"/>.</summary>
    /// <param name="folder">The folder's full path; it need not exist.</param>
    /// <param name="options">What to report.</param>
    /// <param name="changed">
    /// Called for every change of a file (a <see cref="RenamedEventArgs"/> for a rename), several times for one save. Must be
    /// quick: events wait in Windows' buffer meanwhile.
    /// </param>
    /// <param name="interrupted">
    /// Called when events may have been lost, or the folder appeared, went or was replaced: look for yourself, for whatever
    /// was saved since the time given (by this PC's clock). The folder is watched already when there is one, so nothing falls
    /// between. One call at a time.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="folder"/> is null or blank, or not a valid path.</exception>
    /// <exception cref="ArgumentNullException">Another argument is <see langword="null"/>.</exception>
    public FolderWatch(string folder, FolderWatchOptions options, Action<FileSystemEventArgs> changed, Action<DateTimeOffset> interrupted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(interrupted);
        Folder = folder;
        full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        this.options = options;
        this.changed = changed;
        this.interrupted = interrupted;
        look = new CoalescedWork($"Looking after a watched folder ({options.Label})", Look);
        again = new Timer(_ => look.Ask());
    }

    /// <summary>The folder's path as it was given.</summary>
    public string Folder { get; }

    /// <summary>Whether subfolders are watched too.</summary>
    public bool Recursive => options.Recursive;

    /// <summary>Whether a folder is watched right now; <see langword="false"/> while there is none at the path. Never waits.</summary>
    public bool IsWatching => !disposed && files.Live is { HasEnded: false };

    /// <summary>
    /// When the next look comes by itself, counted from the last one (for tests): <see cref="LookInterval"/> while a watch
    /// tells of everything, sooner when nobody would.
    /// </summary>
    internal TimeSpan NextLook => TimeSpan.FromMilliseconds(Volatile.Read(ref nextLookMs));

    /// <summary>
    /// Starts watching: the folder when it is there, and in any case for it to come. Tells nobody about the folder it finds
    /// (<c>interrupted</c> is for changes): whoever starts it looks for itself afterwards. The first look runs on this thread
    /// and may wait for a slow drive.
    /// </summary>
    public void Start() => _ = look.AskHere();

    /// <summary>
    /// Has the path looked at again, soon, on another thread: whether it still leads to the folder that is watched. The watch
    /// does that by itself; this is for a moment when somebody wants to know now (Settings opened). Never waits; a change is
    /// told like any other (<c>interrupted</c>).
    /// </summary>
    public void Check() => look.Ask();

    /// <summary>Stops watching. Callbacks under way still end; none begins afterwards. Never waits for a drive.</summary>
    public void Dispose()
    {
        disposed = true;

        // Here and now when nobody is looking, so the folder is free when this returns. A look that waits for a drive meets
        // the flag when it comes back, and takes everything down then.
        _ = look.AskHere();
    }

    /// <summary>Reads how things are and puts the watches in place. Only ever run by <see cref="look"/>, one at a time.</summary>
    /// <returns>A completed task: the look waits for nothing but the drive.</returns>
    private Task Look()
    {
        if (disposed)
        {
            again.Dispose();
            files.Clear();
            nextName.Clear();
            ownName.Clear();
            return Task.CompletedTask;
        }

        // Before anything is read: whatever happens from here on is seen by this look, or told by a watch it leaves in place.
        var begun = DateTimeOffset.UtcNow;
        var before = files.Live;
        string? failure = before?.Failure;
        bool lost = before is not null && before.TakeLost();
        bool first = !started;
        started = true;

        // Once more after every change: what happened before a watch was up went unheard.
        var state = State.Moved;
        bool folderKnown = false;
        for (int round = 0; round < MaxRounds && state == State.Moved && !disposed; round++)
        {
            (state, folderKnown) = PutInPlace();
        }

        if (disposed)
        {
            return Task.CompletedTask; // Dispose asked for one more run, which takes down what this one set up
        }

        // The timer first: whatever the owner does with the news, there is a next look.
        ScheduleNext(state == State.InPlace);
        var now = files.Live;
        var since = watchedUntil;
        if (folderKnown || first)
        {
            watchedUntil = begun;
        }

        if (!first && (lost || !ReferenceEquals(before, now)))
        {
            Report(before, now, failure);
            Interrupt(since);
        }

        return Task.CompletedTask;
    }

    /// <summary>One round of the look: every watch that is not where it belongs is set up there.</summary>
    /// <returns>
    /// How it went, and whether the folder's own part is right: it is watched, or it is not there and its name is waited for.
    /// </returns>
    private (State State, bool FolderKnown) PutInPlace()
    {
        // From the top down: from the moment a watch is up, everything below it that changes is told.
        var (above, name, aboveIdentity) = DeepestFolderAbove();
        string? top = above is null ? null : Path.GetDirectoryName(above);
        var upper = Place(ownName, top, Path.GetFileName(above), top is null ? null : IdentityOf(top));
        var lower = Place(nextName, above, name, aboveIdentity);
        string? identity = IdentityOf(Folder);
        var own = Place(files, Folder, null, identity);
        if (above is null && identity is null)
        {
            // Not even its drive is there, and nobody tells when it comes back: the next look has to find out, and soon.
            return (State.Failed, false);
        }

        bool known = own == State.InPlace && (identity is not null || lower == State.InPlace);
        return ((State)Math.Max((int)own, Math.Max((int)upper, (int)lower)), known);
    }

    /// <summary>Finds the deepest folder above the watched one that is there.</summary>
    /// <returns>Its path, the name below it on the way down, and its identity; all <see langword="null"/> when there is none.</returns>
    private (string? Folder, string? Name, string? Identity) DeepestFolderAbove()
    {
        string below = full;
        string? folder = Path.GetDirectoryName(full);
        while (folder is not null)
        {
            if (IdentityOf(folder) is { } identity)
            {
                return (folder, Path.GetFileName(below), identity);
            }

            // Without its drive nothing on the way up is there either, and every question to a network drive that is away
            // takes its time.
            if (ReferenceEquals(below, full) && Path.GetPathRoot(full) is { } root && IdentityOf(root) is null)
            {
                break;
            }

            below = folder;
            folder = Path.GetDirectoryName(folder);
        }

        return (null, null, null);
    }

    /// <summary>Has one watch where it belongs.</summary>
    /// <param name="post">The watch's place.</param>
    /// <param name="folder">The folder to watch; <see langword="null"/> for none.</param>
    /// <param name="name">The folder name to wait for in it; <see langword="null"/> to watch its files.</param>
    /// <param name="identity">Which folder it is right now (<see cref="IdentityOf"/>); <see langword="null"/> when it is not there.</param>
    /// <returns>Whether it was there already, was set up just now, or could not be.</returns>
    private State Place(Post post, string? folder, string? name, string? identity)
    {
        if (post.Live is { HasEnded: true } ended)
        {
            // It ended by itself. The same folder is watched again at once if this watch was old enough, else after a pause.
            bool young = Environment.TickCount64 - ended.Since < GrownUpMs;
            post.Clear();
            (post.RestingIdentity, post.RestUntil) = young ? (ended.Identity, Environment.TickCount64 + (long)PauseAfter(failures + 1).TotalMilliseconds) : (null, 0);
        }

        if (folder is null || identity is null)
        {
            // Gone, not failing: whatever comes in its place is watched at once.
            post.Clear();
            post.RestingIdentity = null;
            return State.InPlace;
        }

        if (post.Live is { } there)
        {
            if (there.Identity == identity && there.Folder == folder && there.Name == name)
            {
                return State.InPlace;
            }

            post.Clear();
        }

        if (post.RestingIdentity == identity && Environment.TickCount64 < post.RestUntil)
        {
            return State.Failed;
        }

        post.RestingIdentity = null;
        post.Live = SetUp(folder, name, identity);
        return post.Live is null ? State.Failed : State.Moved;
    }

    /// <summary>Sets a watch up.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The folder name to wait for in it; <see langword="null"/> to watch its files.</param>
    /// <param name="identity">Which folder it was a moment ago; the next round finds out if it is another one by now.</param>
    /// <returns>The watch; <see langword="null"/> when Windows refused.</returns>
    private Watch? SetUp(string folder, string? name, string identity)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder, name ?? options.Filter);
            var watch = new Watch(watcher, folder, name, identity);
            if (name is null)
            {
                watcher.IncludeSubdirectories = options.Recursive;
                watcher.NotifyFilter = options.Notify;
                watcher.InternalBufferSize = BufferBytes;
                watcher.Created += (_, e) => OnFile(e);
                watcher.Changed += (_, e) => OnFile(e);
                watcher.Renamed += (_, e) => OnFile(e);
                if (options.Deletions)
                {
                    watcher.Deleted += (_, e) => OnFile(e);
                }
            }
            else
            {
                // Folders only, and only this name: whatever else lies there is none of our business. The attributes tell
                // when it becomes a link, which is how one is made (mklink /J makes the folder, then turns it): the watch
                // set up in between is on the plain folder, and hears nothing of what is saved behind the link.
                watcher.NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.Attributes;
                watcher.Created += (_, _) => look.Ask();
                watcher.Deleted += (_, _) => look.Ask();
                watcher.Renamed += (_, _) => look.Ask();
                watcher.Changed += (_, _) => look.Ask();
            }

            watcher.Error += (_, e) =>
            {
                watch.Note(e.GetException());
                look.Ask();
            };
            watcher.EnableRaisingEvents = true;
            return watch;
        }
        catch (Exception ex)
        {
            // Gone since it was looked at, or nobody may watch it; whatever it is, the next look tries again.
            watcher?.Dispose();
            Complain(name is null ? $"cannot be watched ({ex.GetType().Name})" : $"cannot be waited for ({ex.GetType().Name}); it is looked for every few minutes");
            return null;
        }
    }

    /// <summary>Sets the time of the next look.</summary>
    /// <param name="inPlace">Whether every watch is where it belongs.</param>
    private void ScheduleNext(bool inPlace)
    {
        if (!inPlace)
        {
            failures++;
        }
        else if (files.IsGrownUp && nextName.IsGrownUp && ownName.IsGrownUp)
        {
            // Not while a watch is up since a moment ago: one that ends again right away has to wait longer each time.
            failures = 0;
            complaint = null;
        }

        var pause = inPlace ? LookInterval : PauseAfter(failures);
        Volatile.Write(ref nextLookMs, pause.TotalMilliseconds);
        again.Change(pause, Timeout.InfiniteTimeSpan);
    }

    /// <summary>How long to wait after so many failures in a row.</summary>
    /// <param name="count">How many, from 1.</param>
    /// <returns>The pause, at most <see cref="LookInterval"/>.</returns>
    internal static TimeSpan PauseAfter(int count)
    {
        // The exponent is bounded, or the pause of a drive that is away for days would run over.
        var pause = FirstPause * Math.Pow(2, Math.Clamp(count - 1, 0, 10));
        return pause < LookInterval ? pause : LookInterval;
    }

    /// <summary>Logs what became of the folder, without its path.</summary>
    /// <param name="before">The watch before the look.</param>
    /// <param name="now">The watch after it.</param>
    /// <param name="failure">What the watch before reported, if it did.</param>
    private void Report(Watch? before, Watch? now, string? failure)
    {
        if (ReferenceEquals(before, now) || (now is not null && before?.Identity == now.Identity))
        {
            // The same folder: its watch missed something, or had to be set up again.
            AppLog.Warn($"{options.Label}: the watch reported an error ({failure ?? "unknown"}); it goes on.");
        }
        else if (now is not null)
        {
            AppLog.Info($"{options.Label} {(before is null ? "is there (again)" : "is another one now")}; watching it.");
        }
        else if (files.RestingIdentity is not null)
        {
            AppLog.Warn($"{options.Label}: the watch reported an error ({failure ?? "unknown"}); waiting for the folder.");
        }
        else
        {
            AppLog.Info($"{options.Label} is gone; waiting for it.");
        }
    }

    /// <summary>Logs that something could not be set up, once until it works again.</summary>
    /// <param name="what">What, without a path.</param>
    private void Complain(string what)
    {
        if (complaint != what)
        {
            complaint = what;
            AppLog.Info($"{options.Label} {what}.");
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
    /// <param name="since">Up to when nothing was missed.</param>
    private void Interrupt(DateTimeOffset since)
    {
        if (disposed)
        {
            return;
        }

        try
        {
            interrupted(since);
        }
        catch (Exception ex)
        {
            AppLog.Error($"{options.Label}: an interruption could not be handled.", ex);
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

    /// <summary>How a watch, or all of them, came out of a round of the look; the worst counts for all.</summary>
    private enum State
    {
        /// <summary>Where it belongs, and nothing had to be done for it.</summary>
        InPlace,

        /// <summary>Could not be set up, or rests: a later look tries again.</summary>
        Failed,

        /// <summary>Set up just now: how things are has to be read once more.</summary>
        Moved,
    }

    /// <summary>One of Windows' watches, on the folder it was set up on.</summary>
    /// <param name="watcher">The watch.</param>
    /// <param name="folder">The path it was set up with.</param>
    /// <param name="name">The folder name it waits for; <see langword="null"/> for one on files.</param>
    /// <param name="identity">Which folder it was.</param>
    private sealed class Watch(FileSystemWatcher watcher, string folder, string? name, string identity)
    {
        private volatile bool ended;
        private int lost;
        private volatile string? failure;

        /// <summary>The path it was set up with.</summary>
        public string Folder => folder;

        /// <summary>The folder name it waits for, or <see langword="null"/>.</summary>
        public string? Name => name;

        /// <summary>Which folder it is on.</summary>
        public string Identity => identity;

        /// <summary>When it was set up (<see cref="Environment.TickCount64"/>).</summary>
        public long Since { get; } = Environment.TickCount64;

        /// <summary>Whether Windows ended it: the folder was deleted, or its drive went.</summary>
        public bool HasEnded => ended;

        /// <summary>What it reported last (an exception's type; its text can hold a path), or <see langword="null"/>.</summary>
        public string? Failure => failure;

        /// <summary>Notes what the watch reported (its own thread).</summary>
        /// <param name="exception">The exception: too much at once for its buffer, after which it goes on, or its end.</param>
        public void Note(Exception exception)
        {
            failure = exception.GetType().Name;
            Interlocked.Exchange(ref lost, 1);
            if (exception is not InternalBufferOverflowException)
            {
                ended = true;
            }
        }

        /// <summary>Whether it reported lost events since this was last asked.</summary>
        /// <returns>Whether it did.</returns>
        public bool TakeLost() => Interlocked.Exchange(ref lost, 0) != 0;

        /// <summary>Takes it down.</summary>
        public void Close()
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    /// <summary>The place of one of the three watches.</summary>
    private sealed class Post
    {
        private volatile Watch? live;

        /// <summary>The watch that is up, or has just ended by itself; <see langword="null"/> for none.</summary>
        public Watch? Live
        {
            get => live;
            set => live = value;
        }

        /// <summary>The folder whose watch ended young: it is not watched again before <see cref="RestUntil"/>.</summary>
        public string? RestingIdentity { get; set; }

        /// <summary>Until when it rests (<see cref="Environment.TickCount64"/>).</summary>
        public long RestUntil { get; set; }

        /// <summary>Whether no watch is up that could still turn out to end again right away.</summary>
        public bool IsGrownUp => live is not { } up || Environment.TickCount64 - up.Since >= GrownUpMs;

        /// <summary>Takes the watch down, if there is one.</summary>
        public void Clear()
        {
            var up = live;
            live = null;
            up?.Close();
        }
    }
}
