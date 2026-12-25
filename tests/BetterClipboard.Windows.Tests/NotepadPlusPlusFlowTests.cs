using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.NotepadPlusPlus;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Integrations;

namespace BetterClipboard.Windows.Tests;

/// <summary>A stand-in for Notepad++'s settings folder: its session, and the backups of its unsaved tabs.</summary>
internal sealed class FakeNotepadPlusPlusFolder : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"));
    private int stamps;

    /// <summary>Makes the folder, with its backup folder and nothing in it.</summary>
    public FakeNotepadPlusPlusFolder()
    {
        Data = Directory.CreateDirectory(Path.Combine(root, "Notepad++")).FullName;
        Backup = Directory.CreateDirectory(Path.Combine(Data, "backup")).FullName;
    }

    /// <summary>The settings folder.</summary>
    public string Data { get; }

    /// <summary>The folder of the backups.</summary>
    public string Backup { get; }

    /// <summary>The session file.</summary>
    public string Session => Path.Combine(Data, "session.xml");

    /// <summary>Deletes everything.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a virus scanner may still have a file.
        }
    }

    /// <summary>Writes the backup of a tab, named as Notepad++ names it: with a stamp of its own.</summary>
    /// <param name="name">The tab's name.</param>
    /// <param name="text">Its text.</param>
    /// <returns>The file.</returns>
    public string WriteTab(string name, string text)
    {
        int n = stamps++;
        var path = Path.Combine(Backup, $"{name}@2026-12-23_10{n / 60:D2}{n % 60:D2}");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>Renames a tab as Notepad++ does: its backup gets the new name and keeps its stamp.</summary>
    /// <param name="tab">The backup.</param>
    /// <param name="name">The new name.</param>
    /// <returns>The backup's new path.</returns>
    public static string RenameTab(string tab, string name)
    {
        var renamed = Path.Combine(Path.GetDirectoryName(tab)!, name + Path.GetFileName(tab)[Path.GetFileName(tab).LastIndexOf('@')..]);
        File.Move(tab, renamed);
        return renamed;
    }

    /// <summary>Writes the session: which tabs there are.</summary>
    /// <param name="tabs">Their backups.</param>
    public void WriteSession(params string[] tabs)
    {
        var files = string.Concat(tabs.Select(tab => $"<File encoding=\"-1\" filename=\"{NameOf(tab)}\" backupFilePath=\"{tab}\" />"));
        File.WriteAllText(Session, $"<?xml version=\"1.0\" encoding=\"UTF-8\" ?><NotepadPlus><Session activeView=\"0\"><mainView activeIndex=\"0\">{files}</mainView></Session></NotepadPlus>");
    }

    /// <summary>The name of the tab a backup belongs to.</summary>
    /// <param name="tab">The backup.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string tab) => Path.GetFileName(tab)[..Path.GetFileName(tab).LastIndexOf('@')];
}

/// <summary>
/// The way of Notepad++'s tabs into the history when something is in the way (CLAUDE.md §2.41): a save in the middle of the
/// reading, a session that somebody holds, a history that cannot store, a rename at the wrong moment. Whatever happens, the
/// history has the last text of every tab in the end, under its last name, without a restart and without another change.
/// </summary>
public sealed class NotepadPlusPlusFlowTests : IDisposable
{
    private readonly FakeNotepadPlusPlusFolder folder = new();
    private readonly Target target = new();
    private readonly ManualClock clock = new(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));

    /// <summary>Deletes the stand-in folder.</summary>
    public void Dispose() => folder.Dispose();

    /// <summary>
    /// A tab is saved again while the look at it is under way, at any moment of it: that save is read too. The mark of the
    /// new save used to be taken away together with the one that was just answered, and the text stayed a version behind
    /// until the tab changed once more.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ASaveWhileTheTabIsRead_IsReadToo()
    {
        // Large, so that reading takes some milliseconds: only then is there a middle to hit.
        var tab = folder.WriteTab("new 1", $"BC-TEST {0:D6} " + new string('x', 6_000_000));
        folder.WriteSession(tab);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        var random = new Random(20261223);
        for (int round = 1; round <= 40; round++)
        {
            Save((2 * round) - 1);
            await UntilAsync(() => watcher.PendingCount == 1, "The save was not noticed");
            clock.Advance(watcher.QuietTime);
            double moment = random.NextDouble() * 15;
            var look = Task.Run(watcher.ProcessDueAsync, TestContext.Current.CancellationToken);
            for (var wait = Stopwatch.StartNew(); wait.Elapsed.TotalMilliseconds < moment;)
            {
                Thread.SpinWait(50);
            }

            Save(2 * round);
            await look;
            string last = $"BC-TEST {2 * round:D6}";
            await UntilStoredAsync(watcher, tab, text => text.StartsWith(last, StringComparison.Ordinal), $"round {round}: the last save was never read");
        }

        // Only the number changes, in its place: a save of an instant.
        void Save(int number)
        {
            using var stream = new FileStream(tab, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = 8;
            stream.Write(Encoding.ASCII.GetBytes($"{number:D6}"));
        }
    }

    /// <summary>
    /// Somebody else has the session open and lets nobody read it (a scanner, a backup) at the moment it is looked at: it is
    /// read once it is free, although nothing tells of that. It used to wait for Notepad++'s next change of it.
    /// </summary>
    /// <param name="atFirst">Whether that is at the start, when the tabs are imported.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionSomebodyHolds_IsReadOnceItIsFree(bool atFirst)
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        folder.WriteSession(one);
        using var watcher = CreateWatcher();
        if (!atFirst)
        {
            await watcher.StartAsync(isImport: true);
        }

        var two = folder.WriteTab("new 2", "BC-TEST two");
        folder.WriteSession(one, two);
        using (new FileStream(folder.Session, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (atFirst)
            {
                await watcher.StartAsync(isImport: true);
            }

            await LookAsync(watcher, 40);
            Assert.False(target.Has(two));
            Assert.Equal(atFirst ? 0 : 1, target.Imports);
        }

        await UntilStoredAsync(watcher, two, "BC-TEST two");
        await UntilStoredAsync(watcher, one, "BC-TEST one");
        Assert.Equal(1, target.Imports);
        Assert.Equal(atFirst, target.Calls.Contains("import new 2: BC-TEST two"));
    }

    /// <summary>
    /// The history cannot store for a while (a full drive): every tab that changed meanwhile comes again by itself, with its
    /// last text, once the history can. They used to be read once, and then to wait for their next change.
    /// </summary>
    /// <param name="count">How many tabs changed.</param>
    /// <param name="partly">Whether the history stores the others and says of one that it could not.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task WhatCannotBeStored_ComesAgain(int count, bool partly)
    {
        var tabs = Enumerable.Range(1, count).Select(i => folder.WriteTab($"new {i}", $"BC-TEST {i} before")).ToArray();
        folder.WriteSession(tabs);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        foreach (var tab in tabs)
        {
            Assert.EndsWith("before", target.TextOf(tab), StringComparison.Ordinal);
        }

        target.CannotStore = version => partly && version.TabName == "new 2";
        target.Refuses = call => !partly && call == "record";
        foreach (var tab in tabs)
        {
            File.WriteAllText(tab, $"{target.TextOf(tab)}, then");
        }

        await UntilAsync(() => watcher.PendingCount == count, "The saves were not noticed");
        await LookAsync(watcher, 30);
        Assert.Equal(partly ? count - 1 : 0, tabs.Count(tab => target.TextOf(tab)!.EndsWith("then", StringComparison.Ordinal)));

        // One of several is saved once more while the others wait.
        string last = count == 1 ? "BC-TEST 1 before, then" : "BC-TEST the last text";
        if (count > 1)
        {
            File.WriteAllText(tabs[^1], last);
        }

        target.CannotStore = _ => false;
        target.Refuses = _ => false;
        clock.Advance(SettledPaths.LongestPause);
        await watcher.ProcessDueAsync();
        Assert.All(tabs[..^1], tab => Assert.EndsWith("before, then", target.TextOf(tab), StringComparison.Ordinal));
        await UntilStoredAsync(watcher, tabs[^1], last);
        await UntilNothingWaitsAsync(watcher, "Something still waits");
        int calls = target.Calls.Count;
        await LookAsync(watcher, 10);
        Assert.Equal(calls, target.Calls.Count);
    }

    /// <summary>
    /// While the history cannot store, it is left alone between two tries, longer each time; the text it refused is read
    /// again at the first look after that, also while the tab goes on changing.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AHistoryThatRefuses_IsLeftAloneForAWhile()
    {
        var tab = folder.WriteTab("new 1", "BC-TEST one");
        folder.WriteSession(tab);
        int tries = 0;
        target.Refuses = _ => Interlocked.Increment(ref tries) > 0;
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        Assert.Equal(1, tries);
        await watcher.ProcessDueAsync();
        await watcher.ProcessDueAsync();
        Assert.Equal(1, tries);
        clock.Advance(SettledPaths.ShortestPause);
        await watcher.ProcessDueAsync();
        Assert.Equal(2, tries);

        // After eight minutes of that it is a minute.
        clock.Advance(TimeSpan.FromMinutes(8));
        await watcher.ProcessDueAsync();
        Assert.Equal(3, tries);
        clock.Advance(TimeSpan.FromSeconds(50));
        File.WriteAllText(tab, "BC-TEST one, changed");
        await UntilAsync(() => watcher.PendingCount == 1, "The save was not noticed");
        await watcher.ProcessDueAsync();
        Assert.Equal(3, tries);
        target.Refuses = _ => false;
        clock.Advance(TimeSpan.FromSeconds(12));
        await UntilAsync(async () =>
        {
            await watcher.ProcessDueAsync();
            return target.TextOf(tab) == "BC-TEST one, changed";
        }, "It waits for the tab to rest");
    }

    /// <summary>
    /// A tab gets another name, or is closed, at the very moment the history refuses its text: nothing waits under the old
    /// name for good, and the text comes under the new one.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ATabRenamedWhileItIsRefused_LeavesNothingWaiting()
    {
        var tab = folder.WriteTab("new 1", "BC-TEST one");
        folder.WriteSession(tab);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        File.WriteAllText(tab, "BC-TEST one, changed");
        await UntilAsync(() => watcher.PendingCount == 1, "The save was not noticed");
        string renamed = string.Empty;
        target.Refuses = call =>
        {
            if (call == "record" && renamed.Length == 0)
            {
                renamed = FakeNotepadPlusPlusFolder.RenameTab(tab, "Ideas");

                // Its mark is out of the way while it is stored; the rename brings one under the new name.
                Assert.True(SpinWait.SpinUntil(() => watcher.PendingCount == 1, TimeSpan.FromSeconds(5)), "The rename was not noticed");
                return true;
            }

            return false;
        };
        clock.Advance(watcher.QuietTime);
        await watcher.ProcessDueAsync();
        await UntilStoredAsync(watcher, renamed, "BC-TEST one, changed");
        await UntilNothingWaitsAsync(watcher, "Something waits under a name that is gone");
        Assert.False(target.Has(tab));
        Assert.Equal(1, target.Count);
    }

    /// <summary>
    /// The history cannot store when the tabs are read for the first time: they are followed all the same, the import is
    /// finished by itself later, and only then is it noted as done. It used to end the watch for this run: nothing looked at
    /// the tabs any more.
    /// </summary>
    /// <param name="refused">What fails: the texts, or the note that the import is over.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("record")]
    [InlineData("imported")]
    public async Task AnImportThatCannotBeStored_IsFinishedLater(string refused)
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        var two = folder.WriteTab("new 2", "BC-TEST two");
        folder.WriteSession(one, two);
        target.Refuses = call => call == refused;
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: true);
        await LookAsync(watcher, 30);
        Assert.Equal(0, target.Imports);
        Assert.Equal(refused == "imported", target.Has(one));

        target.Refuses = _ => false;
        await UntilStoredAsync(watcher, one, "BC-TEST one");
        await UntilStoredAsync(watcher, two, "BC-TEST two");
        await UntilAsync(async () =>
        {
            await LookAsync(watcher, 1);
            return target.Imports == 1;
        }, "The import was never noted as done");
        Assert.Equal(["import new 1: BC-TEST one", "import new 2: BC-TEST two"], target.Calls.Where(call => call.StartsWith("import new", StringComparison.Ordinal)).Distinct().Order());

        // From here on a change is a change, and the import is over for good.
        File.WriteAllText(two, "BC-TEST two, changed");
        await UntilStoredAsync(watcher, two, "BC-TEST two, changed");
        Assert.Contains("record new 2: BC-TEST two, changed", target.Calls);
        Assert.Equal(1, target.Imports);
    }

    /// <summary>
    /// A tab is renamed and changed while the history cannot store: the history hears of the rename first, then of the new
    /// text, so its card gets both. A rename that failed used to be forgotten, and the tab went on as a stranger.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ARenameThatCannotBeStored_ComesBeforeTheNewText()
    {
        var tab = folder.WriteTab("new 1", "BC-TEST a note");
        folder.WriteSession(tab);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);

        target.Refuses = _ => true;
        var renamed = FakeNotepadPlusPlusFolder.RenameTab(tab, "Ideas");
        File.WriteAllText(renamed, "BC-TEST a note, longer");
        await LookAsync(watcher, 30);
        target.Refuses = _ => false;
        target.Calls.Clear();
        await UntilStoredAsync(watcher, renamed, "BC-TEST a note, longer");
        Assert.Equal("rename new 1 to Ideas", target.Calls.First());
        Assert.False(target.Has(tab));
    }

    /// <summary>
    /// A tab is renamed after its text was read and before that is stored: the text goes to the card it belongs to, and there
    /// is no second one under the old name.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ARenameBetweenReadingAndStoring_LeavesOneCard()
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        var two = folder.WriteTab("new 2", "BC-TEST two");
        folder.WriteSession(one, two);

        // Asked for before each file is read. At the second one, the first is read already.
        int read = 0;
        string renamed = string.Empty;
        NotepadPlusPlusTabWatcher watcher = null!;
        using var created = watcher = CreateWatcher(maxBytes: () =>
        {
            if (Volatile.Read(ref read) > 0 && Interlocked.Increment(ref read) == 3)
            {
                int calls = target.Calls.Count, pending = watcher.PendingCount;
                renamed = FakeNotepadPlusPlusFolder.RenameTab(one, "Ideas");

                // Until the watcher knows: either the history was told, or the tab waits under its new name.
                SpinWait.SpinUntil(() => target.Calls.Count > calls || watcher.PendingCount > pending, TimeSpan.FromSeconds(3));
            }

            return 64L * 1024 * 1024;
        });
        await watcher.StartAsync(isImport: false);
        File.WriteAllText(one, "BC-TEST one, changed");
        File.WriteAllText(two, "BC-TEST two, changed");
        await UntilAsync(() => watcher.PendingCount == 2, "The saves were not noticed");
        Volatile.Write(ref read, 1);
        clock.Advance(watcher.QuietTime);
        await watcher.ProcessDueAsync();
        await UntilStoredAsync(watcher, renamed, "BC-TEST one, changed");
        await UntilStoredAsync(watcher, two, "BC-TEST two, changed");
        await LookAsync(watcher, 5);
        Assert.False(target.Has(one), "There is a second card under the old name.");
    }

    /// <summary>
    /// A new session names a tab less and a tab more, and the history cannot forget the one that is gone right now: the new
    /// one is read all the same, and the old one is forgotten later. The new one used to be left out until it changed.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ANewTab_IsReadThoughTheClosedOneCannotBeForgotten()
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        var closed = folder.WriteTab("new 2", "BC-TEST closed");
        folder.WriteSession(one, closed);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);

        target.Refuses = call => call == "forget";
        var fresh = folder.WriteTab("new 3", "BC-TEST new");
        folder.WriteSession(one, fresh);
        await LookAsync(watcher, 30);
        Assert.True(target.Has(closed));
        target.Refuses = _ => false;
        await UntilStoredAsync(watcher, fresh, "BC-TEST new");
        await UntilAsync(async () =>
        {
            await LookAsync(watcher, 1);
            return !target.Has(closed);
        }, "The closed tab was never forgotten");
        Assert.True(target.Has(one));
    }

    /// <summary>
    /// The PC's clock is set back by hours after a tab changed: the tab is read all the same, and does not wait until the
    /// clock is where it was.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AClockThatIsSetBack_HoldsNothingUp()
    {
        var tab = folder.WriteTab("new 1", "BC-TEST one");
        folder.WriteSession(tab);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        File.WriteAllText(tab, "BC-TEST one, changed");
        await UntilAsync(() => watcher.PendingCount == 1, "The save was not noticed");
        clock.Advance(TimeSpan.FromHours(-3));
        await UntilAsync(async () =>
        {
            await watcher.ProcessDueAsync();
            return target.TextOf(tab) == "BC-TEST one, changed";
        }, "It waits for the clock");
    }

    /// <summary>
    /// One tab cannot be read for a reason nobody thought of: the others are, in the same look, and this one is at its next
    /// change.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="FormatException">Thrown into the watcher, as that reason; it never comes out of there.</exception>
    [Fact]
    public async Task ATabNobodyCanRead_CostsTheOthersNothing()
    {
        var tabs = Enumerable.Range(1, 3).Select(i => folder.WriteTab($"new {i}", $"BC-TEST {i}")).ToArray();
        folder.WriteSession(tabs);
        int asked = 0;
        using var watcher = CreateWatcher(maxBytes: () => Interlocked.Increment(ref asked) == 5 ? throw new FormatException("BC-TEST") : 64L * 1024 * 1024);
        await watcher.StartAsync(isImport: false);
        Assert.Equal(3, target.Count);

        // The fourth to sixth reading; the fifth fails.
        foreach (var tab in tabs)
        {
            File.WriteAllText(tab, "BC-TEST changed");
        }

        await UntilAsync(() => watcher.PendingCount == 3, "The saves were not noticed");
        clock.Advance(watcher.QuietTime);
        await watcher.ProcessDueAsync();
        var left = Assert.Single(tabs, tab => target.TextOf(tab) != "BC-TEST changed");
        File.WriteAllText(left, "BC-TEST changed again");
        await UntilStoredAsync(watcher, left, "BC-TEST changed again");
    }

    /// <summary>
    /// The history hears of one thing at a time, in the order in which it happened, also while tabs are renamed and saved
    /// without a pause.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheHistory_HearsOneThingAtATime()
    {
        var tab = folder.WriteTab("new 1", "BC-TEST 0");
        var other = folder.WriteTab("new 2", "BC-TEST 0");
        folder.WriteSession(tab, other);
        using var watcher = CreateWatcher();
        await watcher.StartAsync(isImport: false);
        target.Takes = TimeSpan.FromMilliseconds(3);
        bool done = false;
        var looks = Task.Run(async () =>
        {
            while (!Volatile.Read(ref done))
            {
                clock.Advance(watcher.QuietTime);
                await watcher.ProcessDueAsync();
                await Task.Yield();
            }
        }, TestContext.Current.CancellationToken);
        for (int i = 1; i <= 40; i++)
        {
            File.WriteAllText(other, $"BC-TEST {i}");
            tab = FakeNotepadPlusPlusFolder.RenameTab(tab, $"note {i}");
            File.WriteAllText(tab, $"BC-TEST {i}");
            await Task.Delay(i % 5, TestContext.Current.CancellationToken);
        }

        await UntilAsync(() => target.TextOf(tab) == "BC-TEST 40" && target.TextOf(other) == "BC-TEST 40", "The last texts never arrived");
        await UntilAsync(() => target.Count == 2, "There are cards under old names");
        Volatile.Write(ref done, true);
        await looks;
        Assert.Equal(1, target.Together);
        Assert.Equal(2, target.Count);
    }

    /// <summary>
    /// The watch is ended while it still reads the tabs for the first time: nothing of it goes on, no timer either, which
    /// used to tick for as long as BetterClipboard ran. And who waits for the end has it once the look in hand is over.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnEndInTheMiddle_LeavesNothingRunning()
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        var two = folder.WriteTab("new 2", "BC-TEST two");
        folder.WriteSession(one, two);
        using var middle = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var timers = new CountingClock();
        int asked = 0;
        var watcher = new NotepadPlusPlusTabWatcher([folder.Data], target, LastFileWaits, 1252, timers, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromHours(1));
        var starting = Task.Run(() => watcher.StartAsync(isImport: true), TestContext.Current.CancellationToken);
        Assert.True(middle.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var stopping = watcher.StopAsync(TimeSpan.FromSeconds(10));
        Assert.False(stopping.IsCompleted, "It did not wait for the look in hand.");
        goOn.Set();
        await stopping;
        await starting;
        Assert.Equal(0, target.Count);
        Assert.Equal(0, target.Imports);
        Assert.Equal(0, timers.Running);

        // And one that takes too long is not waited for.
        middle.Reset();
        goOn.Reset();
        var slow = new NotepadPlusPlusTabWatcher([folder.Data], target, LastFileWaits, 1252, timers, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromHours(1));
        starting = Task.Run(() => slow.StartAsync(isImport: true), TestContext.Current.CancellationToken);
        Assert.True(middle.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var watch = Stopwatch.StartNew();
        await slow.StopAsync(TimeSpan.FromMilliseconds(200));
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        goOn.Set();
        await starting;
        Assert.Equal(0, target.Count);
        Assert.Equal(0, timers.Running);

        // Asked for before each file is read: the second of the two has to wait.
        long LastFileWaits()
        {
            if (Interlocked.Increment(ref asked) % 2 == 0)
            {
                middle.Set();
                goOn.Wait(TimeSpan.FromSeconds(10));
            }

            return 64L * 1024 * 1024;
        }
    }

    /// <summary>Creates the watcher over the stand-in folder; its timer never fires, the tests look for themselves.</summary>
    /// <param name="maxBytes">Asked for the size limit before each file is read.</param>
    /// <returns>The watcher, not started.</returns>
    private NotepadPlusPlusTabWatcher CreateWatcher(Func<long>? maxBytes = null) =>
        new([folder.Data], target, maxBytes ?? (() => 64L * 1024 * 1024), 1252, clock, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromHours(1));

    /// <summary>Has the watcher look several times, with every tab rested, and time for events to arrive in between.</summary>
    /// <param name="watcher">The watcher.</param>
    /// <param name="times">How often.</param>
    /// <returns>A task.</returns>
    private async Task LookAsync(NotepadPlusPlusTabWatcher watcher, int times)
    {
        for (int i = 0; i < times; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            clock.Advance(watcher.QuietTime);
            await watcher.ProcessDueAsync();
        }
    }

    /// <summary>Has the watcher look until the history has a text of a tab.</summary>
    /// <param name="watcher">The watcher.</param>
    /// <param name="tab">The tab's backup.</param>
    /// <param name="text">The text.</param>
    /// <returns>A task.</returns>
    private Task UntilStoredAsync(NotepadPlusPlusTabWatcher watcher, string tab, string text) =>
        UntilStoredAsync(watcher, tab, stored => stored == text, $"never stored: {text}");

    /// <summary>Has the watcher look until the history has a text of a tab that is right.</summary>
    /// <param name="watcher">The watcher.</param>
    /// <param name="tab">The tab's backup.</param>
    /// <param name="isRight">Whether the text is right.</param>
    /// <param name="what">What is wrong when it never comes.</param>
    /// <returns>A task.</returns>
    private Task UntilStoredAsync(NotepadPlusPlusTabWatcher watcher, string tab, Func<string, bool> isRight, string what) => UntilAsync(async () =>
    {
        if (target.TextOf(tab) is { } stored && isRight(stored))
        {
            return true;
        }

        await LookAsync(watcher, 1);
        return false;
    }, what);

    /// <summary>Has the watcher look until no tab is marked: one save tells of itself more than once, also after it was read.</summary>
    /// <param name="watcher">The watcher.</param>
    /// <param name="what">What is wrong when it never comes to that.</param>
    /// <returns>A task.</returns>
    private Task UntilNothingWaitsAsync(NotepadPlusPlusTabWatcher watcher, string what) => UntilAsync(async () =>
    {
        await LookAsync(watcher, 1);
        return watcher.PendingCount == 0;
    }, what);

    /// <summary>Waits until a condition holds, five seconds at most.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="what">What is wrong when it never holds.</param>
    /// <returns>A task.</returns>
    private static Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

    /// <summary>Waits until a condition holds, five seconds at most.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="what">What is wrong when it never holds.</param>
    /// <returns>A task.</returns>
    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var watch = Stopwatch.StartNew(); !await condition();)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), what);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// A small history: it keeps the last text of every tab under the name it was told, refuses when a test says so, and
    /// notes every call it accepted, and how many came at the same time.
    /// </summary>
    private sealed class Target : INotepadPlusPlusTabTarget
    {
        private readonly ConcurrentDictionary<string, string> texts = new(StringComparer.OrdinalIgnoreCase);
        private int now, together, imports;

        /// <summary>Whether a call fails right now: "record", "rename", "forget" or "imported".</summary>
        public Func<string, bool> Refuses { get; set; } = _ => false;

        /// <summary>Whether it says of a version that it could not store it, while it stores the others.</summary>
        public Func<NotepadPlusPlusTabVersion, bool> CannotStore { get; set; } = _ => false;

        /// <summary>How long every call takes.</summary>
        public TimeSpan Takes { get; set; }

        /// <summary>What it did, in order, in words ("record new 1: text", "import …", "rename a to b", "forget …", "imported").</summary>
        public ConcurrentQueue<string> Calls { get; } = new();

        /// <summary>The most calls at the same time.</summary>
        public int Together => Volatile.Read(ref together);

        /// <summary>How often it was told that the import is over.</summary>
        public int Imports => Volatile.Read(ref imports);

        /// <summary>How many tabs it has.</summary>
        public int Count => texts.Count;

        /// <summary>Whether it has a tab.</summary>
        /// <param name="tab">The tab's backup.</param>
        /// <returns>Whether it has.</returns>
        public bool Has(string tab) => texts.ContainsKey(Path.GetFullPath(tab));

        /// <summary>The text it has of a tab.</summary>
        /// <param name="tab">The tab's backup.</param>
        /// <returns>The text, or <see langword="null"/>.</returns>
        public string? TextOf(string tab) => texts.GetValueOrDefault(Path.GetFullPath(tab));

        /// <inheritdoc/>
        public async Task<IReadOnlyCollection<string>> RecordAsync(IReadOnlyList<NotepadPlusPlusTabVersion> versions, bool isImport)
        {
            using var call = await EnterAsync("record");
            var left = versions.Where(CannotStore).Select(version => version.Key).ToList();
            foreach (var version in versions.Where(version => !left.Contains(version.Key)))
            {
                // Only the beginning: the texts of one test are megabytes long.
                texts[version.Key] = version.Text[..Math.Min(version.Text.Length, 60)];
                Calls.Enqueue($"{(isImport ? "import" : "record")} {version.TabName}: {texts[version.Key]}");
            }

            return left;
        }

        /// <inheritdoc/>
        public async Task RenameAsync(string oldKey, string newKey, string newTitle)
        {
            using var call = await EnterAsync("rename");
            if (texts.TryRemove(oldKey, out var text))
            {
                texts[newKey] = text;
            }

            Calls.Enqueue($"rename {FakeNotepadPlusPlusFolder.NameOf(oldKey)} to {newTitle}");
        }

        /// <inheritdoc/>
        public async Task ForgetAsync(IReadOnlyCollection<string> keys)
        {
            using var call = await EnterAsync("forget");
            foreach (var key in keys)
            {
                texts.TryRemove(key, out _);
                Calls.Enqueue($"forget {FakeNotepadPlusPlusFolder.NameOf(key)}");
            }
        }

        /// <inheritdoc/>
        public async Task ImportedAsync()
        {
            using var call = await EnterAsync("imported");
            Interlocked.Increment(ref imports);
            Calls.Enqueue("imported");
        }

        /// <summary>Counts a call in, takes its time, and refuses it when the test says so.</summary>
        /// <param name="call">The call.</param>
        /// <returns>Counts it out again.</returns>
        /// <exception cref="IOException">It is refused.</exception>
        private async Task<Leaving> EnterAsync(string call)
        {
            int inside = Interlocked.Increment(ref now);
            for (int seen = Volatile.Read(ref together); inside > seen; seen = Volatile.Read(ref together))
            {
                Interlocked.CompareExchange(ref together, inside, seen);
            }

            if (Takes > TimeSpan.Zero)
            {
                await Task.Delay(Takes);
            }

            if (Refuses(call))
            {
                Interlocked.Decrement(ref now);
                throw new IOException("BC-TEST: no room");
            }

            return new Leaving(this);
        }

        /// <summary>The end of a call.</summary>
        /// <param name="target">Whose.</param>
        private sealed class Leaving(Target target) : IDisposable
        {
            /// <summary>Counts it out.</summary>
            public void Dispose() => Interlocked.Decrement(ref target.now);
        }
    }

    /// <summary>The real time, with timers that are counted as long as nobody ends them.</summary>
    private sealed class CountingClock : TimeProvider
    {
        private int running;

        /// <summary>How many timers nobody ended.</summary>
        public int Running => Volatile.Read(ref running);

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref running);
            return new Counted(this, base.CreateTimer(callback, state, dueTime, period));
        }

        /// <summary>A real timer that is counted.</summary>
        /// <param name="clock">Whose.</param>
        /// <param name="real">The timer.</param>
        private sealed class Counted(CountingClock clock, ITimer real) : ITimer
        {
            private int ended;

            /// <inheritdoc/>
            public bool Change(TimeSpan dueTime, TimeSpan period) => real.Change(dueTime, period);

            /// <inheritdoc/>
            public void Dispose()
            {
                real.Dispose();
                if (Interlocked.Exchange(ref ended, 1) == 0)
                {
                    Interlocked.Decrement(ref clock.running);
                }
            }

            /// <inheritdoc/>
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}

/// <summary>
/// The same with the app's own integration and a real history that refuses for a while, as on a full drive: the timers run,
/// nobody helps, and nothing is lost.
/// </summary>
public sealed class NotepadPlusPlusRefusedTests : IAsyncLifetime
{
    /// <summary>Everything the history writes for a tab.</summary>
    private static readonly string[] Everything = ["clips", "tracked_documents", "meta"];

    private readonly FakeNotepadPlusPlusFolder folder = new();
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"))).FullName;
    private ClipStore store = null!;
    private ClipHistoryService history = null!;

    /// <summary>Starts a history over a temp store.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        store = new ClipStore(Path.Combine(root, "history.db"));
        store.Initialize();
        history = new ClipHistoryService(store, null, () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        history.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Ends the history and deletes the folders.</summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        await history.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        folder.Dispose();
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    /// <summary>
    /// Nothing can be stored when BetterClipboard starts, and again later, with one tab or several changed at once: the tabs
    /// arrive by themselves within seconds of the end of it, the first ones as an import that is then noted as done.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AHistoryThatRefuses_GetsEveryTabLater()
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        var two = folder.WriteTab("new 2", "BC-TEST two");
        folder.WriteSession(one, two);
        await using var integration = Create();
        using (new HistoryRefusal(store.DatabasePath, Everything))
        {
            await integration.StartAsync(keepTabs: true, recordFiles: false);
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.Empty(Texts());
        }

        await UntilAsync(() => Texts().SequenceEqual(["BC-TEST one", "BC-TEST two"]) && IsImported());

        // Two at once go to the history as a batch, which tells of a failure in another way than a single one.
        using (new HistoryRefusal(store.DatabasePath, Everything))
        {
            File.WriteAllText(one, "BC-TEST one, and more");
            File.WriteAllText(two, "BC-TEST two, and more");
            await Task.Delay(1_000, TestContext.Current.CancellationToken);
            Assert.Equal(["BC-TEST one", "BC-TEST two"], Texts());
        }

        await UntilAsync(() => Texts().SequenceEqual(["BC-TEST one, and more", "BC-TEST two, and more"]));
        using (new HistoryRefusal(store.DatabasePath, Everything))
        {
            File.WriteAllText(two, "BC-TEST two, and more, and the end");
            await Task.Delay(1_000, TestContext.Current.CancellationToken);
        }

        await UntilAsync(() => Texts().SequenceEqual(["BC-TEST one, and more", "BC-TEST two, and more, and the end"]));
        Assert.Equal(2, store.GetDocuments(NotepadPlusPlusSources.DocumentScope).Count);
    }

    /// <summary>
    /// The tabs are switched off while one of them is being read: the history knows of no tab afterwards. The look in hand
    /// used to go on and to store its tab after they had been forgotten.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task SwitchedOffInTheMiddle_LeavesNoTabBehind()
    {
        var one = folder.WriteTab("new 1", "BC-TEST one");
        folder.WriteSession(one);
        using var middle = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim(initialState: true);
        await using var integration = Create(maxBytes: () =>
        {
            if (!goOn.IsSet)
            {
                middle.Set();
                goOn.Wait(TimeSpan.FromSeconds(10));
            }

            return 64L * 1024 * 1024;
        });
        await integration.StartAsync(keepTabs: true, recordFiles: false);
        await UntilAsync(() => Texts().SequenceEqual(["BC-TEST one"]) && IsImported());
        goOn.Reset();
        File.WriteAllText(one, "BC-TEST one, changed");
        Assert.True(middle.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var off = integration.SetEnabledAsync(keepTabs: false, recordFiles: false);
        await Task.WhenAny(off, Task.Delay(400, TestContext.Current.CancellationToken));
        goOn.Set();
        await off;
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Empty(store.GetDocuments(NotepadPlusPlusSources.DocumentScope));
        Assert.False(IsImported());
        Assert.False(integration.IsWatchingTabs);
    }

    /// <summary>The integration over the stand-in folder, with tabs that rest for a moment only.</summary>
    /// <param name="maxBytes">Asked for the size limit before each file is read.</param>
    /// <returns>The integration, not started.</returns>
    private NotepadPlusPlusIntegration Create(Func<long>? maxBytes = null) =>
        new(history, maxBytes ?? (() => 64L * 1024 * 1024), () => new NotepadPlusPlusLocation(null, null, [folder.Data], "test", NotepadPlusPlusConfig.Defaults),
            timing: new NotepadPlusPlusTiming(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(50)));

    /// <summary>The texts of the history's Notepad++ cards.</summary>
    /// <returns>The texts, in order.</returns>
    private List<string> Texts() =>
        [.. store.Query(new ClipQuery { Filter = ClipFilter.NotepadPlusPlus }, TestContext.Current.CancellationToken).Select(entry => UnicodeTextCodec.Decode(store.GetFormats(entry.Id).Single().Data)).Order(StringComparer.Ordinal)];

    /// <summary>Whether the import is noted as done.</summary>
    /// <returns>Whether it is.</returns>
    private bool IsImported() => store.GetStateValue(NotepadPlusPlusIntegration.ImportedStateName) == "1";

    /// <summary>Waits until a condition holds, ten seconds at most.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task.</returns>
    private async Task UntilAsync(Func<bool> condition)
    {
        for (var watch = Stopwatch.StartNew(); !condition();)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"The history has: {string.Join(" | ", Texts())}; imported: {IsImported()}");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }
}
