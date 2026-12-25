using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using BetterClipboard.Windows.Integrations;
using Microsoft.Win32.SafeHandles;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The watch that belongs to a path instead of a folder (<see cref="FolderWatch"/>): what it reports, what it leaves alone,
/// that it follows the path whatever happens to the folders on it, and that neither a flood of files, nor a failing callback,
/// nor many threads at once end it. What becomes of the files is tested through its owners
/// (<see cref="WindowsScreenshotWatcherTests"/>, <see cref="ShareXScreenshotWatcherTests"/>, <see cref="ScreenshotFlowTests"/>).
/// </summary>
public sealed class FolderWatchTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string folder;
    private readonly ConcurrentQueue<string> seen = new();
    private int interrupted;

    /// <summary>Creates the folder under test.</summary>
    public FolderWatchTests() => folder = Directory.CreateDirectory(Path.Combine(root, "Watched")).FullName;

    /// <summary>Deletes the temp tree.</summary>
    public void Dispose()
    {
        try
        {
            // A link first and by itself: .NET's recursive delete asks for an administrator's rights for one.
            if (Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(folder);
            }

            Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    /// <summary>
    /// Created, changed and renamed files are reported with their names; deleted ones and files in subfolders only when asked
    /// for, and only names the filter takes.
    /// </summary>
    /// <param name="deletions">Whether deletions are asked for.</param>
    /// <param name="recursive">Whether subfolders are.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Reports_WhatWasAskedFor(bool deletions, bool recursive)
    {
        var inside = Directory.CreateDirectory(Path.Combine(folder, "Sub")).FullName;
        using var watch = Create(new FolderWatchOptions("BC-TEST") { Filter = "*.txt", Deletions = deletions, Recursive = recursive });
        watch.Start();
        Assert.True(watch.IsWatching);
        Assert.Equal(recursive, watch.Recursive);

        File.WriteAllText(Path.Combine(folder, "other.png"), "BC-TEST");
        File.WriteAllText(Path.Combine(inside, "deep.txt"), "BC-TEST");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "BC-TEST");
        File.Move(Path.Combine(folder, "a.txt"), Path.Combine(folder, "b.txt"));
        File.Delete(Path.Combine(folder, "b.txt"));
        File.WriteAllText(Path.Combine(folder, "last.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Any(s => s.EndsWith("last.txt", StringComparison.Ordinal)));

        Assert.Contains("Created a.txt", seen);
        Assert.Contains("Renamed b.txt", seen);
        Assert.Equal(deletions, seen.Contains("Deleted b.txt"));
        Assert.Equal(recursive, seen.Any(s => s.EndsWith("deep.txt", StringComparison.Ordinal)));
        Assert.DoesNotContain(seen, s => s.Contains("other", StringComparison.Ordinal));
        Assert.Equal(0, interrupted);
    }

    /// <summary>Folders and files next to the watched one come and go without a word, also ones whose names begin like its own.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Neighbors_AreNoneOfItsBusiness()
    {
        using var watch = Create();
        watch.Start();
        for (int i = 0; i < 20; i++)
        {
            var neighbor = Directory.CreateDirectory(Path.Combine(root, $"Watched {i}")).FullName;
            Directory.Move(neighbor, neighbor + " renamed");
            Directory.Delete(neighbor + " renamed");
            File.WriteAllText(Path.Combine(root, $"Watched{i}"), "BC-TEST");
        }

        watch.Check();
        File.WriteAllText(Path.Combine(folder, "last.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !seen.IsEmpty);
        Assert.All(seen, s => Assert.EndsWith("last.txt", s, StringComparison.Ordinal));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref interrupted));
        Assert.True(watch.IsWatching);
    }

    /// <summary>
    /// More files at once than Windows' buffer holds, while the owner is busy with the first: it is told that events are
    /// missing, and the watch goes on.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Overflow_IsTold_AndTheWatchGoesOn()
    {
        using var busy = new ManualResetEventSlim();
        using var watch = new FolderWatch(folder, new FolderWatchOptions("BC-TEST"), e =>
        {
            busy.Wait(TimeSpan.FromSeconds(30));
            seen.Enqueue(e.Name!);
        }, _ => Interlocked.Increment(ref interrupted));
        watch.Start();
        for (int i = 0; i < 1_500; i++)
        {
            File.WriteAllBytes(Path.Combine(folder, $"{i:0000} {new string('x', 100)}"), []);
        }

        busy.Set();
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Volatile.Read(ref interrupted) > 0);
        Assert.True(watch.IsWatching);
        File.WriteAllText(Path.Combine(folder, "after"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("after"));
    }

    /// <summary>
    /// A callback that throws is logged and forgotten: it runs on a thread of the pool, where an exception that gets away ends
    /// the process (here: the test run).
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Fact]
    public async Task FailingCallbacks_EndNothing()
    {
        using var watch = new FolderWatch(folder, new FolderWatchOptions("BC-TEST"), e =>
        {
            seen.Enqueue(e.Name!);
            throw new InvalidOperationException("BC-TEST");
        }, _ =>
        {
            Interlocked.Increment(ref interrupted);
            throw new InvalidOperationException("BC-TEST");
        });
        watch.Start();
        File.WriteAllText(Path.Combine(folder, "one"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("one"));

        await ShareXScreenshotWatcherTests.ChangeFolderAsync(folder, root, "deleted");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Volatile.Read(ref interrupted) > 0 && watch.IsWatching);
        File.WriteAllText(Path.Combine(folder, "two"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("two"));
    }

    /// <summary>
    /// A path without a folder: nothing is watched, whatever else has the name, until there is a folder. The root of a drive,
    /// with nothing above it, is one like any other; a drive that is not there is waited for without a fuss.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task NoFolder_IsNotWatched()
    {
        // A file of that name is no folder; once it makes room for one, that is watched.
        var file = Path.Combine(root, "File");
        File.WriteAllText(file, "BC-TEST");
        using var notAFolder = Create(target: file);
        notAFolder.Start();
        Assert.False(notAFolder.IsWatching);
        File.Delete(file);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(notAFolder.IsWatching);
        Directory.CreateDirectory(file);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => notAFolder.IsWatching);
        Assert.Equal(FolderWatch.LookInterval, notAFolder.NextLook);

        using var drive = Create(target: Path.GetPathRoot(root)!);
        drive.Start();
        Assert.True(drive.IsWatching);
        Assert.Equal(FolderWatch.LookInterval, drive.NextLook);

        var letters = Enumerable.Range('D', 23).Select(letter => $"{(char)letter}:\\").Except(DriveInfo.GetDrives().Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
        if (letters.LastOrDefault() is { } free)
        {
            using var nowhere = Create(target: Path.Combine(free, "BC-TEST", "Folder"));
            nowhere.Start();
            Assert.False(nowhere.IsWatching);

            // Nothing tells when a drive comes: it is looked for soon, and then less and less often.
            Assert.Equal(FolderWatch.PauseAfter(1), nowhere.NextLook);
            nowhere.Check();
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => nowhere.NextLook >= FolderWatch.PauseAfter(2));
            using var noDrive = Create(target: free);
            noDrive.Start();
            Assert.False(noDrive.IsWatching);
            Assert.Equal(FolderWatch.PauseAfter(1), noDrive.NextLook);
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(1, Volatile.Read(ref interrupted));
    }

    /// <summary>
    /// The finding: the folder goes together with the ones above it (a whole ShareX folder deleted, a profile tidied up), or
    /// was never there with several of them missing. Nothing was left to wait at, and it was found minutes later. Now the
    /// path is followed down from the deepest folder that is there, however it comes back: all at once, one level after the
    /// other, or moved in as a whole; and as often as it happens. At once, not with a look that comes seconds later: that
    /// one would be the next, and the watch says it is minutes away.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AWholeBranch_ThatGoesAndComes_IsFollowed()
    {
        string top = Path.Combine(root, "One"), deep = Path.Combine(top, "Two", "Three", "Four");
        using var watch = Create(target: deep);
        watch.Start();
        Assert.False(watch.IsWatching);
        Assert.Equal(FolderWatch.LookInterval, watch.NextLook);

        int round = 0;
        foreach (Action make in (Action[])
        [
            () => Directory.CreateDirectory(deep),
            () =>
            {
                foreach (var level in (string[])[top, Path.Combine(top, "Two"), Path.Combine(top, "Two", "Three"), deep])
                {
                    Directory.CreateDirectory(level);
                    Thread.Sleep(60);
                }
            },
            () =>
            {
                var made = Directory.CreateDirectory(Path.Combine(root, "Made")).FullName;
                Directory.CreateDirectory(Path.Combine(made, "Two", "Three", "Four"));
                Directory.Move(made, top);
            },
        ])
        {
            int told = Volatile.Read(ref interrupted);
            make();
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => watch.IsWatching && Volatile.Read(ref interrupted) > told);
            var name = $"{++round}.txt";
            File.WriteAllText(Path.Combine(deep, name), "BC-TEST");
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains($"Created {name}"));
            ShareXScreenshotWatcherTests.DeleteFolder(top);
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !watch.IsWatching && watch.NextLook == FolderWatch.LookInterval);
        }
    }

    /// <summary>
    /// While the folder is missing, the one that is waited at is renamed away, and another one takes its place with the folder
    /// in it already. Windows' watch goes along with the renamed one and says nothing.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task TheFolderItWaitsAt_IsReplaced()
    {
        string above = Directory.CreateDirectory(Path.Combine(root, "Above")).FullName, target = Path.Combine(above, "Missing", "Folder");
        using var watch = Create(target: target);
        watch.Start();
        Assert.False(watch.IsWatching);
        Directory.Move(above, Path.Combine(root, "Old"));
        Directory.CreateDirectory(target);

        // Told a moment after the watch is up, and once.
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => watch.IsWatching && Volatile.Read(ref interrupted) == 1);

        // What happens in the renamed one is none of its business any more.
        Directory.CreateDirectory(Path.Combine(root, "Old", "Missing", "Folder"));
        File.WriteAllText(Path.Combine(root, "Old", "Missing", "Folder", "old.txt"), "BC-TEST");
        File.WriteAllText(Path.Combine(target, "new.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("Created new.txt"));
        Assert.DoesNotContain("Created old.txt", seen);
        Assert.Equal(1, Volatile.Read(ref interrupted));
    }

    /// <summary>
    /// Whoever is told of an interruption is told since when to look: not before the last time all was well (or an old archive
    /// would be looked through), and never after what was missed.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnInterruption_SaysSinceWhen()
    {
        var times = new ConcurrentQueue<DateTimeOffset>();
        using var watch = new FolderWatch(folder, new FolderWatchOptions("BC-TEST"), _ => { }, times.Enqueue);
        var before = DateTimeOffset.UtcNow;
        watch.Start();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var broken = DateTimeOffset.UtcNow;
        ShareXScreenshotWatcherTests.DeleteFolder(folder);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => times.Count == 1);
        Assert.InRange(times.Last(), before, broken);

        // Gone and waited for is well too: only what comes with the new folder is news.
        await Task.Delay(100, TestContext.Current.CancellationToken);
        broken = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(folder);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => times.Count == 2);
        Assert.InRange(times.Last(), times.First(), broken);
        Assert.NotEqual(times.First(), times.Last());

        // A look in between that finds everything in place moves the time on.
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var looked = DateTimeOffset.UtcNow;
        watch.Check();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        ShareXScreenshotWatcherTests.DeleteFolder(folder);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => times.Count == 3);
        Assert.InRange(times.Last(), looked, looked.AddMilliseconds(250));
    }

    /// <summary>
    /// A look that is stuck, as on a network drive that is away (here: in the owner's own callback, which is part of it), holds
    /// up nobody: asking, reading the state and stopping return at once, and it is stopped for good.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AStuckLook_HoldsUpNobody()
    {
        using var stuck = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        int told = 0;
        var watch = new FolderWatch(folder, new FolderWatchOptions("BC-TEST"), e => seen.Enqueue(e.Name!), _ =>
        {
            Interlocked.Increment(ref told);
            stuck.Set();
            go.Wait(TimeSpan.FromSeconds(20));
        });
        watch.Start();
        ShareXScreenshotWatcherTests.DeleteFolder(folder);
        Assert.True(stuck.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Directory.CreateDirectory(folder);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1_000; i++)
        {
            watch.Check();
            _ = watch.IsWatching;
        }

        watch.Dispose();
        Assert.False(watch.IsWatching);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));
        go.Set();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        File.WriteAllText(Path.Combine(folder, "late"), "BC-TEST");
        ShareXScreenshotWatcherTests.DeleteFolder(folder);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(1, told);
        Assert.Empty(seen);
        Assert.False(watch.IsWatching);
    }

    /// <summary>
    /// Everything at once, again and again: the folder and its branch come and go, are renamed and replaced, while other
    /// threads ask for looks, and stop it at any moment. The owner never hears from two threads at once, a watch that was left
    /// alone ends up on whatever is there, and one that was stopped lets go of the folder.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ManyThreads_AtOnce_AreNoTrouble()
    {
        string top = Path.Combine(root, "Branch"), target = Path.Combine(top, "Folder");
        for (int round = 0; round < 12; round++)
        {
            int inside = 0, overlaps = 0;
            Directory.CreateDirectory(target);
            using var kept = new FolderWatch(target, new FolderWatchOptions("BC-TEST"), e => seen.Enqueue($"{e.ChangeType} {e.Name}"), _ =>
            {
                if (Interlocked.Increment(ref inside) != 1)
                {
                    Interlocked.Increment(ref overlaps);
                }

                Thread.SpinWait(5_000);
                Interlocked.Decrement(ref inside);
            });
            var stopped = new FolderWatch(target, new FolderWatchOptions("BC-TEST"), _ => { }, _ => { });
            kept.Start();
            stopped.Start();
            bool done = false;
            var askers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
            {
                while (!Volatile.Read(ref done))
                {
                    kept.Check();
                    Thread.SpinWait(2_000);
                }
            }, TestContext.Current.CancellationToken)).ToArray();
            var stopper = Task.Run(async () =>
            {
                await Task.Delay(round * 7, TestContext.Current.CancellationToken);
                stopped.Dispose();
            }, TestContext.Current.CancellationToken);
            for (int i = 0; i < 6; i++)
            {
                switch ((round + i) % 3)
                {
                    case 0:
                        ShareXScreenshotWatcherTests.DeleteFolder(top);
                        break;
                    case 1:
                        ShareXScreenshotWatcherTests.DeleteFolder(target);
                        break;
                    default:
                        Directory.Move(target, Path.Combine(root, $"Old {round} {i}"));
                        break;
                }

                Directory.CreateDirectory(target);
            }

            Volatile.Write(ref done, true);
            await Task.WhenAll([.. askers, stopper]);
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => kept.IsWatching);
            var name = $"round {round}.txt";
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() =>
            {
                // Again until it is told: a look for the last swap may still be on its way.
                File.WriteAllText(Path.Combine(target, name), "BC-TEST");
                return seen.Any(s => s.EndsWith(name, StringComparison.Ordinal));
            });
            Assert.Equal(0, Volatile.Read(ref overlaps));
            Assert.False(stopped.IsWatching);
            kept.Dispose();
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() =>
            {
                // Nobody holds the branch any more: a folder with a watch below it cannot be renamed.
                try
                {
                    Directory.Move(top, Path.Combine(root, $"Free {round}"));
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            });
        }
    }

    /// <summary>What fails is tried again soon, then less and less often, and never less than the regular look.</summary>
    /// <param name="failures">How often in a row it failed.</param>
    /// <param name="seconds">The pause that follows.</param>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(5, 32)]
    [InlineData(9, 300)]
    [InlineData(100_000, 300)]
    public void Pauses_GrowWithTheFailures(int failures, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), FolderWatch.PauseAfter(failures));

    /// <summary>
    /// A link to another folder (<c>mklink /J</c>, PowerShell's <c>New-Item</c>) is made as a plain folder that is turned
    /// into the link a moment later. A watch set up in that moment is on the plain one and hears nothing of what is saved
    /// behind the link; the regular look, minutes later, found out (seen on a test desktop, 2026-12-22). Now the turn itself
    /// is noticed. The same the other way, when the link is taken away and a folder is made in its place.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AFolderThatBecomesALink_IsFollowedAtOnce()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(root, "Elsewhere")).FullName;
        using var watch = Create();
        watch.Start();
        Assert.True(watch.IsWatching);

        TurnIntoLink(folder, elsewhere);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Volatile.Read(ref interrupted) > 0);
        File.WriteAllText(Path.Combine(elsewhere, "behind.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("Created behind.txt"));

        Directory.Delete(folder);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !watch.IsWatching);
        Directory.CreateDirectory(folder);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => watch.IsWatching);
        File.WriteAllText(Path.Combine(elsewhere, "not here.txt"), "BC-TEST");
        File.WriteAllText(Path.Combine(folder, "here.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("Created here.txt"));
        Assert.DoesNotContain("Created not here.txt", seen);
    }

    /// <summary>
    /// A folder that only looks different (hidden, not indexed) is the same folder: nobody is told, and its files are
    /// reported as before.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AFolderWithOtherAttributes_IsNoNews()
    {
        using var watch = Create();
        watch.Start();
        File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.Hidden);
        File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.NotContentIndexed);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => seen.Contains("Created a.txt"));

        // The turn of a folder into a link comes the same way: once that one is noticed, so would have been the two above.
        var elsewhere = Directory.CreateDirectory(Path.Combine(root, "Elsewhere")).FullName;
        Assert.Equal(0, Volatile.Read(ref interrupted));
        File.Delete(Path.Combine(folder, "a.txt"));
        TurnIntoLink(folder, elsewhere);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Volatile.Read(ref interrupted) > 0);
        Assert.Equal(1, Volatile.Read(ref interrupted));
    }

    /// <summary>After it is disposed nothing is watched, looked at or reported, however often it is asked.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Disposed_IsSilent()
    {
        var watch = Create();
        watch.Start();
        watch.Dispose();
        watch.Dispose();
        watch.Start();
        Assert.False(watch.IsWatching);
        watch.Check();
        File.WriteAllText(Path.Combine(folder, "late"), "BC-TEST");
        await ShareXScreenshotWatcherTests.ChangeFolderAsync(folder, root, "deleted");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(watch.IsWatching);
        Assert.Empty(seen);
        Assert.Equal(0, interrupted);
    }

    /// <summary>One folder has one identity, however its path is written, and no other folder has it, also not one made in its place.</summary>
    [Fact]
    public void Identity_IsTheFoldersOwn()
    {
        var identity = FolderWatch.IdentityOf(folder);
        Assert.False(string.IsNullOrEmpty(identity));
        Assert.Equal(identity, FolderWatch.IdentityOf(folder.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.Equal(identity, FolderWatch.IdentityOf(Path.Combine(root, ".", "Watched")));
        Assert.NotEqual(identity, FolderWatch.IdentityOf(root));
        Assert.Null(FolderWatch.IdentityOf(Path.Combine(root, "missing")));
        Assert.Null(FolderWatch.IdentityOf(Path.Combine(root, "missing", "deeper")));

        Directory.Move(folder, Path.Combine(root, "Old"));
        Assert.Null(FolderWatch.IdentityOf(folder));
        Directory.CreateDirectory(folder);
        Assert.NotEqual(identity, FolderWatch.IdentityOf(folder));
        Assert.Equal(identity, FolderWatch.IdentityOf(Path.Combine(root, "Old")));
    }

    /// <summary>What cannot be a watch is refused.</summary>
    [Fact]
    public void Arguments_AreChecked()
    {
        var options = new FolderWatchOptions("BC-TEST");
        Assert.Throws<ArgumentException>(() => new FolderWatch(" ", options, _ => { }, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, null!, _ => { }, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, options, null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, options, _ => { }, null!));
    }

    /// <summary>Turns an empty folder into a junction, as the last step of <c>mklink /J</c> does.</summary>
    /// <param name="path">The folder.</param>
    /// <param name="target">Where the junction leads, a full local path.</param>
    /// <exception cref="Win32Exception">Windows refused (the folder is not empty, or its drive has no links).</exception>
    private static void TurnIntoLink(string path, string target)
    {
        const uint genericWrite = 0x40000000, shareAll = 7, openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        const uint setReparsePoint = 0x000900A4, mountPoint = 0xA0000003;
        byte[] real = Encoding.Unicode.GetBytes(@"\??\" + target), shown = Encoding.Unicode.GetBytes(target);

        // REPARSE_DATA_BUFFER for a mount point: the tag, the length of what follows, then two names with their places.
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Encoding.Unicode, leaveOpen: true))
        {
            writer.Write(mountPoint);
            writer.Write((ushort)(8 + real.Length + 2 + shown.Length + 2));
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)real.Length);
            writer.Write((ushort)(real.Length + 2));
            writer.Write((ushort)shown.Length);
            writer.Write(real);
            writer.Write((ushort)0);
            writer.Write(shown);
            writer.Write((ushort)0);
        }

        using var handle = CreateFile(path, genericWrite, shareAll, 0, openExisting, backupSemantics | openReparsePoint, 0);
        if (handle.IsInvalid || !DeviceIoControl(handle, setReparsePoint, data.ToArray(), (int)data.Length, 0, 0, out _, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    /// <summary>Opens a folder (kernel32).</summary>
    /// <param name="name">Its path.</param>
    /// <param name="access">The rights asked for.</param>
    /// <param name="share">What others may do meanwhile.</param>
    /// <param name="security">Not used, 0.</param>
    /// <param name="disposition">What to do when it is there or not.</param>
    /// <param name="flags">How to open it.</param>
    /// <param name="template">Not used, 0.</param>
    /// <returns>The handle; an invalid one on failure.</returns>
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    /// <summary>Sends a control code to a file system (kernel32).</summary>
    /// <param name="device">The open folder.</param>
    /// <param name="code">The code.</param>
    /// <param name="input">Its data.</param>
    /// <param name="inputSize">The data's length.</param>
    /// <param name="output">Not used, 0.</param>
    /// <param name="outputSize">Not used, 0.</param>
    /// <param name="returned">Bytes returned.</param>
    /// <param name="overlapped">Not used, 0.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);

    /// <summary>A watch that notes what it is told.</summary>
    /// <param name="options">What to report; <see langword="null"/> for the defaults.</param>
    /// <param name="target">The path; <see langword="null"/> for the folder under test.</param>
    /// <returns>The watch, not started.</returns>
    private FolderWatch Create(FolderWatchOptions? options = null, string? target = null) => new(
        target ?? folder,
        options ?? new FolderWatchOptions("BC-TEST"),
        e => seen.Enqueue($"{e.ChangeType} {e.Name}"),
        _ => Interlocked.Increment(ref interrupted));
}
