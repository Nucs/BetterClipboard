using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.NotepadPlusPlus;

namespace BetterClipboard.Windows.Integrations;

/// <summary>One version of an unsaved Notepad++ tab, read from its backup file.</summary>
/// <param name="Key">The tab's identity: its backup file's full path (compared case-insensitively).</param>
/// <param name="TabName">The tab's name ("new 3").</param>
/// <param name="Text">The tab's text.</param>
/// <param name="WrittenUtc">When Notepad++ wrote the backup.</param>
public sealed record NotepadPlusPlusTabVersion(string Key, string TabName, string Text, DateTimeOffset WrittenUtc);

/// <summary>Where <see cref="NotepadPlusPlusTabWatcher"/> hands what it finds (the integration; tests use a fake).</summary>
public interface INotepadPlusPlusTabTarget
{
    /// <summary>Records versions of tabs. A failure means that none of them is stored: they come again.</summary>
    /// <param name="versions">The versions.</param>
    /// <param name="isImport">Whether this is the first activation's reading of the tabs Notepad++ already remembered.</param>
    /// <returns>
    /// The keys of the versions the history could not store, which come again; empty when all were dealt with, stored or
    /// refused by the history's rules.
    /// </returns>
    Task<IReadOnlyCollection<string>> RecordAsync(IReadOnlyList<NotepadPlusPlusTabVersion> versions, bool isImport);

    /// <summary>A tab was renamed: its backup file moved from <paramref name="oldKey"/> to <paramref name="newKey"/>.</summary>
    /// <param name="oldKey">The old key.</param>
    /// <param name="newKey">The new key.</param>
    /// <param name="newTitle">The tab's new name.</param>
    /// <returns>A task completing once moved.</returns>
    Task RenameAsync(string oldKey, string newKey, string newTitle);

    /// <summary>Tabs Notepad++ no longer remembers (closed, or saved as files).</summary>
    /// <param name="keys">Their keys.</param>
    /// <returns>A task completing once forgotten.</returns>
    Task ForgetAsync(IReadOnlyCollection<string> keys);

    /// <summary>
    /// The first activation is over: every tab Notepad++ remembered was offered as an import. Whoever is told keeps that in
    /// mind, or the next start imports them once more.
    /// </summary>
    /// <returns>A task completing once noted.</returns>
    Task ImportedAsync();
}

/// <summary>
/// Follows Notepad++'s unsaved tabs through its own files (CLAUDE.md §2.41): <c>session.xml</c> says which tabs exist and
/// which backup file holds each one's text; the backup files say when the text changed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read once a tab rests, never on every save</b> (the owner's "dont monitor every 7s", 2026-11-08). Notepad++ rewrites a
/// changed tab's backup every 7 seconds while the user types. A change only marks the tab; it is read once no change came for
/// <see cref="QuietTime"/>, or at the latest <see cref="MaxDelay"/> after its first unread change while it keeps changing.
/// Change notifications come from the folder (<see cref="FileSystemWatcher"/>), so nothing is polled; a timer only looks at
/// the marks every <see cref="Tick"/>.
/// </para>
/// <para>
/// <b>Never in Notepad++'s way.</b> Files are opened with every sharing mode granted and closed at once, so Notepad++ can always
/// write, replace and delete them; a file that changes while it is read is read again later. Only the session's untitled tabs
/// count: backups of saved files with unsaved changes, and backups the session no longer names, are not "new" tabs.
/// </para>
/// <para>
/// <b>Nothing is forgotten.</b> Whatever is to be read has a mark, and the mark goes before the file is read, so a save in the
/// middle of that leaves a new one. A text the history cannot store (a full drive) gets its mark back and comes again, after a
/// pause that grows with the waiting; so does a session that somebody holds, and the first reading of all tabs, which is over
/// only once every one of them was offered. Until 2026-12-23 each of these waited for the next change of the tab, and a first
/// reading that failed ended the watch until BetterClipboard's next start.
/// </para>
/// <para>
/// <b>Renames.</b> Notepad++ renames an untitled tab's backup with the tab and keeps the stamp, but rewrites
/// <c>session.xml</c> only later. The rename notification moves the tab at once; a rename missed while BetterClipboard was not
/// running is matched by its stamp when the session is read.
/// </para>
/// <para>
/// <b>Threads.</b> Every member may be called from any thread. Everything is done in looks, one at a time (no thread waits for
/// its turn, a task does), and only a look talks to the target: so the history hears of one thing after the other, in the
/// order in which they happened. A rename that overtook a text on its way left a second card under the old name.
/// </para>
/// </remarks>
public sealed class NotepadPlusPlusTabWatcher : IDisposable
{
    /// <summary>Most versions handed to the target in one call (a first import of hundreds of tabs goes in slices).</summary>
    public const int SliceSize = 50;

    private readonly IReadOnlyList<string> dataFolders;
    private readonly INotepadPlusPlusTabTarget target;
    private readonly Func<long> maxBytes;
    private readonly int ansiCodePage;
    private readonly TimeProvider time;

    /// <summary>Guards the lists below. Held for moments only, never while a file or folder is asked: Settings takes it too, for its counts.</summary>
    private readonly Lock gate = new();
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly CancellationTokenSource shutdown = new();
    private readonly List<FolderWatch> watchers = [];
    private readonly Dictionary<string, TabInfo> tabs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tabs to read, by key.</summary>
    private readonly Dictionary<string, Mark> pending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the target was not told yet of renamed and closed tabs, in the order in which it happened.</summary>
    private readonly Queue<Func<Task>> untold = new();
    private readonly HashSet<string> watchedBackupFolders = new(StringComparer.OrdinalIgnoreCase);
    private bool sessionDirty;
    private ITimer? timer;
    private volatile bool disposed;

    // From here on everything is the look's own: plain fields, touched by the one that has its turn (serial).

    /// <summary>Whether no session was read yet: a tab found now was there before, and is read at once.</summary>
    private bool catchingUp;

    /// <summary>Whether this is a first activation whose tabs were not all offered yet.</summary>
    private bool importing;

    /// <summary>How long the history is left alone after it could not store.</summary>
    private readonly HistoryRest rest;

    /// <summary>Creates the watcher; nothing is watched until <see cref="StartAsync"/>.</summary>
    /// <param name="dataFolders">Notepad++'s settings folders (each with its <c>session.xml</c>).</param>
    /// <param name="target">Where versions, renames and closed tabs go.</param>
    /// <param name="maxBytes">The history's largest item in bytes; bigger backups are not read.</param>
    /// <param name="ansiCodePage">The system's ANSI code page, for "ANSI" documents.</param>
    /// <param name="time">The clock (tests pass a fake one); defaults to the system clock.</param>
    /// <param name="quietTime">How long a tab must rest before it is read; default one minute.</param>
    /// <param name="maxDelay">The longest a changing tab waits; default five minutes.</param>
    /// <param name="tick">How often the marks are looked at; default five seconds.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public NotepadPlusPlusTabWatcher(IReadOnlyList<string> dataFolders, INotepadPlusPlusTabTarget target, Func<long> maxBytes, int ansiCodePage,
        TimeProvider? time = null, TimeSpan? quietTime = null, TimeSpan? maxDelay = null, TimeSpan? tick = null)
    {
        this.dataFolders = dataFolders ?? throw new ArgumentNullException(nameof(dataFolders));
        this.target = target ?? throw new ArgumentNullException(nameof(target));
        this.maxBytes = maxBytes ?? throw new ArgumentNullException(nameof(maxBytes));
        this.ansiCodePage = ansiCodePage;
        this.time = time ?? TimeProvider.System;
        rest = new HistoryRest("Notepad++'s tabs", this.time);
        QuietTime = quietTime ?? TimeSpan.FromMinutes(1);
        MaxDelay = maxDelay ?? TimeSpan.FromMinutes(5);
        Tick = tick ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>Raised on a pool thread after the tabs were read again or a version was handed over (for the status line).</summary>
    public event EventHandler? Changed;

    /// <summary>How long a tab must rest (no new save) before its text is read.</summary>
    public TimeSpan QuietTime { get; }

    /// <summary>The longest a tab that keeps changing waits before it is read anyway.</summary>
    public TimeSpan MaxDelay { get; }

    /// <summary>How often the marks are looked at.</summary>
    public TimeSpan Tick { get; }

    /// <summary>How many unsaved tabs the sessions name.</summary>
    public int TabCount
    {
        get
        {
            lock (gate)
            {
                return tabs.Count;
            }
        }
    }

    /// <summary>How many tabs changed and wait to be read.</summary>
    public int PendingCount
    {
        get
        {
            lock (gate)
            {
                return pending.Count;
            }
        }
    }

    /// <summary>
    /// Starts watching, then reads every unsaved tab once (the catch-up: what changed while BetterClipboard did not watch).
    /// </summary>
    /// <param name="isImport">Whether this is the first activation (the tabs are an import, see <see cref="INotepadPlusPlusTabTarget.RecordAsync"/>).</param>
    /// <returns>
    /// A task completing once the first look is over. What the history could not store by then comes by itself later, and the
    /// target is told once an import is complete (<see cref="INotepadPlusPlusTabTarget.ImportedAsync"/>).
    /// </returns>
    /// <exception cref="ObjectDisposedException">Disposed.</exception>
    public async Task StartAsync(bool isImport)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (var folder in dataFolders)
        {
            Watch(folder, "session.xml");
        }

        // Watch before reading: a change in between is then marked and read later rather than lost.
        lock (gate)
        {
            sessionDirty = true;
        }

        catchingUp = true;
        importing = isImport;

        // The timer before the first look: that one may find a history that cannot store, and the tabs are followed all the same.
        Interlocked.Exchange(ref timer, time.CreateTimer(_ => _ = ProcessDueAsync(), null, Tick, Tick));
        if (disposed)
        {
            Interlocked.Exchange(ref timer, null)?.Dispose(); // Dispose came meanwhile, and found no timer yet
        }

        await ProcessDueAsync().ConfigureAwait(false);
        RaiseChanged();
    }

    /// <summary>
    /// Has the watched folders looked at: whether they are still the ones their paths lead to (<see cref="FolderWatch.Check"/>).
    /// When one is not, everything is read again. For a moment when somebody wants to know now (Settings opened); a folder
    /// that comes, goes or is replaced is followed by itself. Never waits.
    /// </summary>
    public void CheckFolders()
    {
        FolderWatch[] running;
        lock (gate)
        {
            running = [.. watchers];
        }

        foreach (var watcher in running)
        {
            watcher.Check();
        }
    }

    /// <summary>
    /// One look: what the session says now, then the marked tabs that are due (rested, waited too long, or still owed). Called
    /// by the timer, and after a rename, so that the card has its new name at once.
    /// </summary>
    /// <returns>A task completing once they were handed over. It never faults: what did not work comes again.</returns>
    public async Task ProcessDueAsync()
    {
        try
        {
            await serial.WaitAsync(shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        bool news = false;
        try
        {
            ReadSessionIfMarked();
            if (rest.Left > TimeSpan.Zero)
            {
                return; // the history could not store a moment ago: reading the tabs again would lead nowhere
            }

            news = await TellAsync().ConfigureAwait(false);
            (int stored, string? trouble) = await ReadDueAsync().ConfigureAwait(false);
            news |= stored > 0;
            if (trouble is null)
            {
                await FinishImportAsync().ConfigureAwait(false);
            }

            NoteStoring(trouble);
        }
        catch (Exception ex)
        {
            NoteStoring(ex.GetType().Name);
        }
        finally
        {
            serial.Release();
            if (news)
            {
                RaiseChanged();
            }
        }
    }

    /// <summary>
    /// Stops watching. A look under way ends at the file it has in hand, and nothing is stored after that
    /// (<see cref="StopAsync"/> waits for it); tabs still marked are read by the next start's catch-up.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        shutdown.Cancel();
        Interlocked.Exchange(ref timer, null)?.Dispose();
        FolderWatch[] running;
        lock (gate)
        {
            running = [.. watchers];
            watchers.Clear();
        }

        foreach (var watcher in running)
        {
            watcher.Dispose();
        }
    }

    /// <summary>
    /// Stops like <see cref="Dispose"/>, and waits for the look that is under way: whoever forgets the tabs next, or follows
    /// them with another watcher, must not have an older text stored after that.
    /// </summary>
    /// <param name="patience">How long at most: a look may wait for a drive, or for the history.</param>
    /// <returns>A task.</returns>
    public async Task StopAsync(TimeSpan patience)
    {
        Dispose();

        // Its turn is kept for good: nobody gets another one.
        await serial.WaitAsync(patience).ConfigureAwait(false);
    }

    /// <summary>Tells the target of the tabs that were renamed or closed. What it cannot take now stays, with everything after it.</summary>
    /// <returns>Whether it was told of any.</returns>
    private async Task<bool> TellAsync()
    {
        bool any = false;
        while (true)
        {
            Func<Task>? next;
            lock (gate)
            {
                if (disposed || !untold.TryPeek(out next))
                {
                    return any;
                }
            }

            await next().ConfigureAwait(false);
            lock (gate)
            {
                untold.Dequeue(); // the one that was told: only a look takes any away
            }

            any = true;
        }
    }

    /// <summary>Reads the tabs that are due and hands them over in slices.</summary>
    /// <returns>How many the target dealt with, and what went wrong with the others, for the log.</returns>
    private async Task<(int Stored, string? Trouble)> ReadDueAsync()
    {
        var now = time.GetUtcNow();
        List<(string Key, TabInfo Tab, Mark Mark)> due;
        lock (gate)
        {
            due = pending
                .Where(p => tabs.ContainsKey(p.Key) && IsDue(p.Value, now))
                .Select(p => (p.Key, tabs[p.Key], p.Value))
                .ToList();
        }

        var read = new List<(NotepadPlusPlusTabVersion Version, Mark Mark)>();
        foreach (var (key, tab, mark) in due)
        {
            if (disposed)
            {
                return (0, null);
            }

            // Before the file is read: a save from here on leaves a mark of its own. Taken away afterwards, that one went too.
            lock (gate)
            {
                pending.Remove(key);
            }

            try
            {
                if (TryRead(key, tab) is { } version)
                {
                    read.Add((version, mark));
                }
                else
                {
                    // Busy or changing right now, missing, too large: once it rests, and nothing waits for it.
                    PutBack(key, mark with { IsOwed = false, IsImport = false });
                }
            }
            catch (Exception ex)
            {
                // Something nobody thought of must not cost the other tabs their turn; this one is read at its next change.
                AppLog.Warn($"One of Notepad++'s tabs could not be read ({ex.GetType().Name}).");
            }
        }

        int stored = 0;
        string? trouble = null;
        foreach (var slice in read.GroupBy(r => r.Mark.IsImport).SelectMany(group => group.Chunk(SliceSize)))
        {
            IReadOnlyCollection<string>? left = null;
            if (trouble is null && !disposed)
            {
                try
                {
                    left = await target.RecordAsync([.. slice.Select(r => r.Version)], slice[0].Mark.IsImport).ConfigureAwait(false);
                    stored += slice.Length - left.Count;
                    trouble = left.Count > 0 ? $"{left.Count} of {slice.Length} refused" : null;
                }
                catch (Exception ex)
                {
                    trouble = ex.GetType().Name;
                }
            }

            foreach (var (version, mark) in slice.Where(r => left is null || left.Contains(r.Version.Key)))
            {
                PutBack(version.Key, mark with { IsOwed = true });
            }
        }

        return (stored, trouble);
    }

    /// <summary>
    /// Tells the target that the import is over. Called after a look that got everything stored: every tab that was there at
    /// the first activation is due at every look until it is, so none is missing then.
    /// </summary>
    /// <returns>A task.</returns>
    private async Task FinishImportAsync()
    {
        if (importing && !catchingUp && !disposed)
        {
            await target.ImportedAsync().ConfigureAwait(false);
            importing = false;
        }
    }

    /// <summary>Notes how a look went with the history: one that cannot store is left alone for a while (<see cref="HistoryRest"/>).</summary>
    /// <param name="trouble">What went wrong, without content (a tab's name is content); <see langword="null"/> when nothing did.</param>
    private void NoteStoring(string? trouble)
    {
        if (disposed)
        {
            return; // the history may be closed by now, which is no trouble: the next start reads every tab
        }

        if (trouble is not null)
        {
            rest.Refused(trouble);
        }
        else
        {
            rest.Settled(); // everything that is owed is due at every look: this one had it all
        }
    }

    /// <summary>Reads the session when it changed, and once more later when somebody holds it right now.</summary>
    private void ReadSessionIfMarked()
    {
        lock (gate)
        {
            if (!sessionDirty)
            {
                return;
            }

            // Before it is read, like a tab's mark: a change from here on needs another look.
            sessionDirty = false;
        }

        if (ReadSessions())
        {
            catchingUp = false;
            return;
        }

        lock (gate)
        {
            sessionDirty = true;
        }
    }

    /// <summary>
    /// Reads every session again: the untitled tabs with a backup, renames matched by stamp, tabs gone, and the backup
    /// folders to watch. A session that cannot be read (half-written) keeps the tabs as they were.
    /// </summary>
    /// <returns>Whether that is all: not when somebody holds a session right now. Nothing tells when it is free again.</returns>
    private bool ReadSessions()
    {
        bool isAll = true;
        var found = new Dictionary<string, TabInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in dataFolders)
        {
            var path = Path.Combine(folder, "session.xml");
            IReadOnlyList<NotepadPlusPlusSessionFile> files;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                files = NotepadPlusPlusSession.Parse(stream);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                // Keep what was known. One that is missing or half written is read at its next change, which tells of itself.
                isAll &= ex is FileNotFoundException or DirectoryNotFoundException or FormatException;
                lock (gate)
                {
                    foreach (var (key, tab) in tabs)
                    {
                        if (tab.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase))
                        {
                            found[key] = tab;
                        }
                    }
                }

                continue;
            }

            foreach (var file in files)
            {
                if (!file.IsUntitled || file.BackupFilePath is not { } backup || !Path.IsPathFullyQualified(backup))
                {
                    continue;
                }

                var key = Path.GetFullPath(backup);
                found[key] = new TabInfo(folder, file.FileName, file.Encoding);
            }
        }

        List<string> unwatched = [];
        lock (gate)
        {
            // A rename that happened while nobody watched: one vanished key and one new key with the same stamp and folder.
            var vanished = tabs.Keys.Where(k => !found.ContainsKey(k)).ToList();
            var added = found.Keys.Where(k => !tabs.ContainsKey(k)).ToList();
            foreach (var newKey in added.ToList())
            {
                var candidates = vanished.Where(old => SameStampAndFolder(old, newKey)).ToList();
                if (candidates.Count == 1)
                {
                    MoveTab(candidates[0], newKey, found[newKey]);
                    vanished.Remove(candidates[0]);
                    added.Remove(newKey);
                }
            }

            foreach (var key in vanished)
            {
                tabs.Remove(key);
                pending.Remove(key);
            }

            if (vanished.Count > 0)
            {
                untold.Enqueue(() => target.ForgetAsync(vanished));
            }

            foreach (var (key, tab) in found)
            {
                tabs[key] = tab;
            }

            foreach (var key in added)
            {
                // At the start all of them are read at once. One that is new later is being written, most likely: once it rests.
                MarkChanged(key);
                pending[key] = pending[key] with { IsOwed = catchingUp, IsImport = catchingUp && importing };
            }

            foreach (var folder in found.Keys.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (watchedBackupFolders.Add(folder))
                {
                    unwatched.Add(folder);
                }
            }
        }

        foreach (var folder in unwatched)
        {
            Watch(folder, "*");
        }

        return isAll;
    }

    /// <summary>Reads one tab's backup, or <see langword="null"/> when it cannot now (missing, too large, changing, locked).</summary>
    /// <param name="key">The backup's full path.</param>
    /// <param name="tab">The tab.</param>
    /// <returns>The version, or <see langword="null"/>.</returns>
    private NotepadPlusPlusTabVersion? TryRead(string key, TabInfo tab)
    {
        try
        {
            var before = new FileInfo(key);
            if (!before.Exists || before.Length > maxBytes())
            {
                return null;
            }

            byte[] bytes;
            using (var stream = new FileStream(key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
            }

            var after = new FileInfo(key);
            if (after.Length != before.Length || after.LastWriteTimeUtc != before.LastWriteTimeUtc)
            {
                // Notepad++ wrote while it was read (only older versions write in place): read it again later.
                return null;
            }

            var text = NotepadPlusPlusBackup.DecodeText(bytes, tab.Encoding, ansiCodePage);
            return new NotepadPlusPlusTabVersion(key, tab.Name, text, new DateTimeOffset(after.LastWriteTimeUtc, TimeSpan.Zero));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Watches one more folder by its path, whether or not it is there (pool-thread events). May wait for a slow drive, so
    /// never under <see cref="gate"/>.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="filter">"session.xml" for a settings folder, "*" for a backup folder.</param>
    private void Watch(string folder, string filter)
    {
        var watcher = new FolderWatch(folder, new FolderWatchOptions("A folder of Notepad++") { Filter = filter, Deletions = true }, OnFile, _ => MarkEverything());
        lock (gate)
        {
            watchers.Add(watcher);
        }

        watcher.Start();
        if (disposed)
        {
            watcher.Dispose(); // Dispose came meanwhile, and may have taken the list before this one was in it
        }
    }

    /// <summary>A file changed or was renamed (a folder watch's thread).</summary>
    /// <param name="e">The event.</param>
    private void OnFile(FileSystemEventArgs e)
    {
        if (e is RenamedEventArgs renamed)
        {
            OnRenamed(renamed);
        }
        else
        {
            OnChanged(e);
        }
    }

    /// <summary>A file changed: the session is read again, or the tab whose backup it is gets a mark.</summary>
    /// <param name="e">The event.</param>
    private void OnChanged(FileSystemEventArgs e)
    {
        if (string.Equals(e.Name, "session.xml", StringComparison.OrdinalIgnoreCase))
        {
            lock (gate)
            {
                sessionDirty = true;
            }

            return;
        }

        if (e.Name is null || e.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || !NotepadPlusPlusBackup.TryParseName(e.Name, out _, out _))
        {
            // Notepad++'s temporary file before its swap, or not a backup at all.
            return;
        }

        var key = Path.GetFullPath(e.FullPath);
        lock (gate)
        {
            if (!tabs.ContainsKey(key))
            {
                // A backup the session does not name yet: Notepad++ rewrites the session right after creating one.
                sessionDirty = true;
            }

            if (e.ChangeType != WatcherChangeTypes.Deleted)
            {
                MarkChanged(key);
            }
        }
    }

    /// <summary>A backup was renamed with its tab: the tab moves to its new key and name at once.</summary>
    /// <param name="e">The event.</param>
    private void OnRenamed(RenamedEventArgs e)
    {
        if (e.Name is null || !NotepadPlusPlusBackup.TryParseName(e.Name, out var newName, out _))
        {
            // Renamed onto the backup from the temporary file (Notepad++'s swap) or into something else: a change of the target.
            OnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(e.FullPath) ?? string.Empty, e.Name));
            return;
        }

        var oldKey = Path.GetFullPath(e.OldFullPath);
        var newKey = Path.GetFullPath(e.FullPath);
        bool known;
        lock (gate)
        {
            known = tabs.TryGetValue(oldKey, out var tab);
            if (known)
            {
                MoveTab(oldKey, newKey, tab! with { Name = newName });
            }
            else
            {
                sessionDirty = true;
                MarkChanged(newKey);
            }
        }

        if (known)
        {
            // Not here: a look reads files, and this is the thread that hears of the next change.
            _ = Task.Run(ProcessDueAsync);
        }
    }

    /// <summary>
    /// Gives a tab its new key and name, and the target its turn to hear of it. The caller holds <see cref="gate"/>.
    /// </summary>
    /// <param name="oldKey">The old key.</param>
    /// <param name="newKey">The new key.</param>
    /// <param name="tab">The tab, with its new name.</param>
    private void MoveTab(string oldKey, string newKey, TabInfo tab)
    {
        tabs.Remove(oldKey);
        tabs[newKey] = tab;
        if (pending.Remove(oldKey, out var mark))
        {
            pending[newKey] = mark;
        }
        else
        {
            // Its text may be in a look's hand right now, under the old name: if that comes to nothing, nobody finds the mark
            // to give back. Read once more for nothing, it is the text the history has, which changes nothing there.
            MarkChanged(newKey);
        }

        untold.Enqueue(() => target.RenameAsync(oldKey, newKey, tab.Name));
    }

    /// <summary>Marks a tab as changed now (its first unread change keeps its time). The caller holds <see cref="gate"/>.</summary>
    /// <param name="key">The tab's key.</param>
    private void MarkChanged(string key)
    {
        var now = time.GetUtcNow();
        pending[key] = pending.TryGetValue(key, out var mark) ? mark with { Last = now } : new Mark(now, now, IsOwed: false, IsImport: false);
    }

    /// <summary>
    /// Gives a tab the mark back it had before it was read. One that was closed meanwhile needs none, and one that was renamed
    /// has its own by now (<see cref="MoveTab"/>).
    /// </summary>
    /// <param name="key">The tab's key.</param>
    /// <param name="mark">The mark.</param>
    private void PutBack(string key, Mark mark)
    {
        lock (gate)
        {
            if (tabs.ContainsKey(key))
            {
                pending[key] = pending.TryGetValue(key, out var newer) ? mark with { Last = newer.Last } : mark;
            }
        }
    }

    /// <summary>Whether a marked tab is read now.</summary>
    /// <param name="mark">Its mark.</param>
    /// <param name="now">Now.</param>
    /// <returns>Whether it is; also when the PC's clock was set back, or it would wait until the clock is where it was.</returns>
    private bool IsDue(Mark mark, DateTimeOffset now) =>
        mark.IsOwed || now - mark.Last >= QuietTime || now - mark.First >= MaxDelay || now < mark.First;

    /// <summary>
    /// Change notifications may be missing (buffer overflow, a folder that came, went or was replaced): every tab is read
    /// again once it rests, and the session too.
    /// </summary>
    private void MarkEverything()
    {
        lock (gate)
        {
            sessionDirty = true;
            foreach (var key in tabs.Keys)
            {
                MarkChanged(key);
            }
        }
    }

    /// <summary>Whether two backup keys share their folder and their stamp (a renamed tab's backup).</summary>
    /// <param name="a">One key.</param>
    /// <param name="b">The other.</param>
    /// <returns><see langword="true"/> for the same tab under another name.</returns>
    private static bool SameStampAndFolder(string a, string b) =>
        string.Equals(Path.GetDirectoryName(a), Path.GetDirectoryName(b), StringComparison.OrdinalIgnoreCase)
        && NotepadPlusPlusBackup.TryParseName(Path.GetFileName(a), out _, out var stampA)
        && NotepadPlusPlusBackup.TryParseName(Path.GetFileName(b), out _, out var stampB)
        && stampA == stampB;

    /// <summary>Raises <see cref="Changed"/>, shielding the watcher from subscriber exceptions.</summary>
    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"A Notepad++ tabs subscriber failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>One unsaved tab as the session names it.</summary>
    /// <param name="Folder">The settings folder whose session names it.</param>
    /// <param name="Name">The tab's name.</param>
    /// <param name="Encoding">The session's encoding for it (-1, or a code page).</param>
    private sealed record TabInfo(string Folder, string Name, int Encoding);

    /// <summary>That a tab is to be read.</summary>
    /// <param name="First">When it changed first since it was last read.</param>
    /// <param name="Last">When it changed last.</param>
    /// <param name="IsOwed">
    /// Whether it is read at the next look, rested or not: it was there at the start, or the history could not store it.
    /// </param>
    /// <param name="IsImport">Whether it was there at the first activation and was not offered yet: then it is an import.</param>
    private readonly record struct Mark(DateTimeOffset First, DateTimeOffset Last, bool IsOwed, bool IsImport);
}
