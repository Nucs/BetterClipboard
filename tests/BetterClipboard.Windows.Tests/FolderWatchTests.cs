using System.Collections.Concurrent;
using BetterClipboard.Windows.Integrations;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The watch that belongs to a path instead of a folder (<see cref="FolderWatch"/>): what it reports, what it leaves alone,
/// and that neither a flood of files nor a failing callback ends it. How it follows a folder that is deleted, renamed or
/// replaced is tested through its owners (<see cref="WindowsScreenshotWatcherTests"/>, <see cref="ShareXScreenshotWatcherTests"/>).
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
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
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

        File.WriteAllText(Path.Combine(folder, "last.txt"), "BC-TEST");
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !seen.IsEmpty);
        Assert.Equal(0, interrupted);
        Assert.All(seen, s => Assert.EndsWith("last.txt", s, StringComparison.Ordinal));
        Assert.False(watch.Check());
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
        }, () => Interlocked.Increment(ref interrupted));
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
        }, () =>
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

    /// <summary>A path without a folder: nothing is watched, whatever else has the name; <see cref="FolderWatch.Check"/> says when that changes.</summary>
    [Fact]
    public void NoFolder_IsNotWatched()
    {
        // The folder above is missing too, so nothing can tell: only the regular look finds it.
        var deep = Path.Combine(root, "Not yet", "Folder");
        using var missing = Create(target: deep);
        missing.Start();
        Assert.False(missing.IsWatching);
        Assert.False(missing.Check());
        Directory.CreateDirectory(deep);
        Assert.True(missing.Check());
        Assert.True(missing.IsWatching);
        Assert.False(missing.Check());

        // A file of that name is no folder.
        var file = Path.Combine(root, "File");
        File.WriteAllText(file, "BC-TEST");
        using var notAFolder = Create(target: file);
        notAFolder.Start();
        Assert.False(notAFolder.IsWatching);
        Assert.False(notAFolder.Check());

        // The root of a drive has no folder above it.
        using var drive = Create(target: Path.GetPathRoot(root)!);
        drive.Start();
        Assert.True(drive.IsWatching);
        Assert.False(drive.Check());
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
        Assert.False(watch.Check());
        File.WriteAllText(Path.Combine(folder, "late"), "BC-TEST");
        await ShareXScreenshotWatcherTests.ChangeFolderAsync(folder, root, "deleted");
        await Task.Delay(300, TestContext.Current.CancellationToken);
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
        Assert.Throws<ArgumentException>(() => new FolderWatch(" ", options, _ => { }, () => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, null!, _ => { }, () => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, options, null!, () => { }));
        Assert.Throws<ArgumentNullException>(() => new FolderWatch(folder, options, _ => { }, null!));
    }

    /// <summary>A watch that notes what it is told.</summary>
    /// <param name="options">What to report; <see langword="null"/> for the defaults.</param>
    /// <param name="target">The path; <see langword="null"/> for the folder under test.</param>
    /// <returns>The watch, not started.</returns>
    private FolderWatch Create(FolderWatchOptions? options = null, string? target = null) => new(
        target ?? folder,
        options ?? new FolderWatchOptions("BC-TEST"),
        e => seen.Enqueue($"{e.ChangeType} {e.Name}"),
        () => Interlocked.Increment(ref interrupted));
}
