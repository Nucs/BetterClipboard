using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// <see cref="CreateOnce"/>: the one instance a field holds, also when creating it lets the same thread call again before the
/// constructor returns (the panel's second summon during the first one's <c>new FocuslessPanelInput(…)</c>, the crash of
/// 2026-12-12) or when threads race; the instance not stored is handed over to be released, never lost or kept twice.
/// </summary>
public sealed class CreateOnceTests
{
    /// <summary>The first call creates and stores; later calls return the stored instance without creating another.</summary>
    [Fact]
    public void CreatesOnce_ThenReturnsTheStoredInstance()
    {
        Instance? field = null;
        int created = 0;
        var discarded = new List<Instance>();

        var first = CreateOnce.Get(ref field, () => new Instance(++created), discarded.Add);
        var second = CreateOnce.Get(ref field, () => new Instance(++created), discarded.Add);

        Assert.Same(first, field);
        Assert.Same(first, second);
        Assert.Equal(1, created);
        Assert.Empty(discarded);
    }

    /// <summary>
    /// A call made while the creation runs (on the same thread, as a summon dispatched during the constructor's wait) stores
    /// its own instance first: both calls then return that one, and the outer call's instance, never stored, is discarded
    /// once. A plain <c>??=</c> would have stored the outer one over it, leaving the inner one used and unreferenced.
    /// </summary>
    [Fact]
    public void ACallDuringTheCreation_StoresFirst_AndTheOuterInstanceIsDiscarded()
    {
        Instance? field = null;
        Instance? inner = null;
        var discarded = new List<Instance>();

        var outer = CreateOnce.Get(
            ref field,
            () =>
            {
                inner = CreateOnce.Get(ref field, () => new Instance(2), discarded.Add);
                return new Instance(1);
            },
            discarded.Add);

        Assert.NotNull(inner);
        Assert.Same(inner, outer);
        Assert.Same(inner, field);
        Assert.Equal(2, inner.Number);
        Assert.Equal(1, Assert.Single(discarded).Number);
    }

    /// <summary>
    /// Threads that race through a slow creation all get the same instance; every other one created is discarded, each once.
    /// </summary>
    /// <returns>A task completing when the test is done.</returns>
    [Fact]
    public async Task RacingThreads_GetOneInstance_AndTheOthersAreDiscarded()
    {
        const int Racers = 8;
        Instance? field = null;
        int created = 0;
        var discarded = new System.Collections.Concurrent.ConcurrentBag<Instance>();
        using var start = new ManualResetEventSlim();
        using var allCreating = new CountdownEvent(Racers);

        var racers = Enumerable.Range(0, Racers).Select(_ => Task.Run(() =>
        {
            start.Wait(TestContext.Current.CancellationToken);
            return CreateOnce.Get(
                ref field,
                () =>
                {
                    // Every racer is inside its creation before any of them stores: the store is the race.
                    allCreating.Signal();
                    allCreating.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                    return new Instance(Interlocked.Increment(ref created));
                },
                discarded.Add);
        }, TestContext.Current.CancellationToken)).ToArray();

        start.Set();
        var results = await Task.WhenAll(racers).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotNull(field);
        Assert.All(results, result => Assert.Same(field, result));
        Assert.Equal(Racers, created);
        Assert.Equal(Racers - 1, discarded.Count);
        Assert.DoesNotContain(field, discarded);
        Assert.Equal(Racers - 1, discarded.Select(instance => instance.Number).Distinct().Count());
    }

    /// <summary>
    /// A creation that throws reaches the caller and leaves the field empty, so the next call tries again; nothing is
    /// discarded.
    /// </summary>
    [Fact]
    public void AFailedCreation_LeavesTheFieldEmpty_ForTheNextCall()
    {
        Instance? field = null;
        var discarded = new List<Instance>();

        Assert.Throws<InvalidOperationException>(() => CreateOnce.Get<Instance>(ref field, () => throw new InvalidOperationException("no window"), discarded.Add));
        Assert.Null(field);

        var later = CreateOnce.Get(ref field, () => new Instance(7), discarded.Add);
        Assert.Same(later, field);
        Assert.Empty(discarded);
    }

    /// <summary>Missing delegates, and a creation that returns nothing, are refused before anything is stored.</summary>
    [Fact]
    public void RefusesMissingDelegates_AndANullCreation()
    {
        Instance? field = null;
        Assert.Throws<ArgumentNullException>(() => CreateOnce.Get(ref field, null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => CreateOnce.Get(ref field, () => new Instance(1), null!));
        Assert.Throws<InvalidOperationException>(() => CreateOnce.Get<Instance>(ref field, () => null!, _ => { }));
        Assert.Null(field);
    }

    /// <summary>
    /// A stand-in for an object with a costly constructor, numbered so each creation can be told apart; a class, so two
    /// instances are never equal by value (the tests ask which instance, not which number).
    /// </summary>
    /// <param name="number">Which creation made it.</param>
    private sealed class Instance(int number)
    {
        /// <summary>Which creation made it.</summary>
        public int Number { get; } = number;
    }
}
