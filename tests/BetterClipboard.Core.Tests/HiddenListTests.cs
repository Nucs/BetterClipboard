using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Shells;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The lists of what the user hid from the live tabs, changed through the history service (CLAUDE.md §2.62): several
/// changes at once lose none, limits keep the newest, and nothing is written when nothing changes.
/// </summary>
public sealed class HiddenListTests : IAsyncLifetime
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private ClipStore store = null!;
    private ClipHistoryService service = null!;

    /// <summary>Starts a history over a temp store.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        service = new ClipHistoryService(store, null, () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        service.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the history and deletes its store.</summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        await service.DisposeAsync();
        temp.Dispose();
    }

    /// <summary>
    /// The finding: Delete pressed again and again in a shell tab. Every hide is asked for before the one before it is
    /// stored; all of them are hidden afterwards, the last one first. Only the last one or two were.
    /// </summary>
    /// <param name="shell">The tab's shell.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(ShellKind.PowerShell)]
    [InlineData(ShellKind.Cmd)]
    public async Task HiddenCommands_InARow_AreAllHidden(ShellKind shell)
    {
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => service.HideCommandAsync(shell, $"hash{i}", i, limit: 0)));

        var hidden = ShellTab.ParseHidden(store.GetStateValue(ShellTab.HiddenStateName(shell)));
        Assert.Equal(Enumerable.Range(1, 30).Reverse().Select(i => ($"hash{i}", i)), hidden.Select(h => (h.ContentHash, h.Count)));

        // The other shell's list is its own.
        Assert.Null(store.GetStateValue(ShellTab.HiddenStateName(shell == ShellKind.Cmd ? ShellKind.PowerShell : ShellKind.Cmd)));
    }

    /// <summary>The same in the Everything tab, whose list keeps the files with the time they were hidden.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task HiddenPicks_InARow_AreAllHidden()
    {
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => service.HidePickAsync(Pick(i), limit: 0)));

        var hidden = EverythingTab.ParseHidden(store.GetStateValue(EverythingTab.HiddenStateName));
        Assert.Equal(30, hidden.Count);
        Assert.All(Enumerable.Range(1, 30), i => Assert.Contains(Pick(i).FullPath, hidden.Keys));
    }

    /// <summary>
    /// Hides and a lowered limit at the same time: the limit holds, and what is kept is the newest of all, never an older
    /// list that came back.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task HidesAndALowerLimit_AtOnce_KeepTheNewest()
    {
        for (int i = 1; i <= 10; i++)
        {
            await service.HideCommandAsync(ShellKind.Cmd, $"old{i}", 1, limit: 0);
        }

        var hides = Enumerable.Range(1, 5).Select(i => service.HideCommandAsync(ShellKind.Cmd, $"new{i}", 1, limit: 8)).ToList();
        var trimmed = service.TrimHiddenCommandsAsync(ShellKind.Cmd, 8);
        await Task.WhenAll([.. hides, trimmed]);

        Assert.Equal(
            ["new5", "new4", "new3", "new2", "new1", "old10", "old9", "old8"],
            ShellTab.ParseHidden(store.GetStateValue(ShellTab.HiddenStateName(ShellKind.Cmd))).Select(h => h.ContentHash));
        Assert.Equal((0, 8), await trimmed);
    }

    /// <summary>A lowered limit drops the oldest and says how many; one that drops nothing writes nothing.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Trim_DropsTheOldest_AndSaysHowMany()
    {
        Assert.Equal((0, 0), await service.TrimHiddenCommandsAsync(ShellKind.PowerShell, 3));
        Assert.Equal((0, 0), await service.TrimHiddenPicksAsync(3));
        Assert.Null(store.GetStateValue(ShellTab.HiddenStateName(ShellKind.PowerShell)));
        Assert.Null(store.GetStateValue(EverythingTab.HiddenStateName));

        for (int i = 1; i <= 5; i++)
        {
            await service.HideCommandAsync(ShellKind.PowerShell, $"hash{i}", 1, limit: 0);
            await service.HidePickAsync(Pick(i), limit: 0);
        }

        Assert.Equal((0, 5), await service.TrimHiddenCommandsAsync(ShellKind.PowerShell, 0));
        Assert.Equal((2, 3), await service.TrimHiddenCommandsAsync(ShellKind.PowerShell, 3));
        Assert.Equal(["hash5", "hash4", "hash3"], ShellTab.ParseHidden(store.GetStateValue(ShellTab.HiddenStateName(ShellKind.PowerShell))).Select(h => h.ContentHash));
        Assert.Equal((2, 3), await service.TrimHiddenPicksAsync(3));
        Assert.Equal((0, 3), await service.TrimHiddenPicksAsync(3));
    }

    /// <summary>
    /// The one step every list change is made of: it sees what is stored now, writes only what differs, and a change that
    /// fails leaves the value and the service as they were.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Fact]
    public async Task UpdateStateValue_IsOneStep()
    {
        const string name = "bc-test.counter";
        await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => service.UpdateStateValueAsync(name, value => $"{int.Parse(value ?? "0", System.Globalization.CultureInfo.InvariantCulture) + 1}")));
        Assert.Equal("200", store.GetStateValue(name));

        Assert.False(await service.UpdateStateValueAsync(name, value => value));
        Assert.False(await service.UpdateStateValueAsync(name, _ => null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateStateValueAsync(name, _ => throw new InvalidOperationException("BC-TEST")));
        Assert.Equal("200", store.GetStateValue(name));
        Assert.True(await service.UpdateStateValueAsync(name, _ => string.Empty));

        // Several at once, as they are when it is their turn: whatever was asked first, the last word is the newest.
        int value = 0;
        var writes = Enumerable.Range(0, 200).Select(_ =>
        {
            Interlocked.Increment(ref value);
            return service.UpdateStateValuesAsync(() =>
            {
                string now = $"{Volatile.Read(ref value)}";
                return [("test.one", now), ("test.two", now)];
            });
        }).ToArray();
        Assert.True((await Task.WhenAll(writes)).Sum() >= 2);
        Assert.Equal(("200", "200"), (await service.GetStateValueAsync("test.one"), await service.GetStateValueAsync("test.two")));
        Assert.Equal(0, await service.UpdateStateValuesAsync(() => [("test.one", "200"), ("test.two", "200")]));
        Assert.Equal(1, await service.UpdateStateValuesAsync(() => [("test.one", "200"), ("test.two", string.Empty)]));
        Assert.Equal(0, await service.UpdateStateValuesAsync(() => []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.UpdateStateValuesAsync(null!));
        Assert.Equal(string.Empty, store.GetStateValue(name));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.UpdateStateValueAsync(name, null!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => service.HideCommandAsync(ShellKind.Cmd, " ", 1, 0));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.HidePickAsync(null!, 0));
    }

    /// <summary>A file opened in Everything.</summary>
    /// <param name="number">Which one.</param>
    /// <returns>The pick.</returns>
    private static EverythingPick Pick(int number) => new($@"C:\BC-TEST\{number}.txt", false, null, null, 1, TestData.Now);
}
