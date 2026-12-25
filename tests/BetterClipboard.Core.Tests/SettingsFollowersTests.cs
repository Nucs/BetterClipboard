using System.Text.RegularExpressions;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// How the app follows changed settings (<see cref="SettingsFollowers"/>): the newest ones always win, a slow step holds up
/// nobody, and a failing one takes nobody with it.
/// </summary>
public sealed class SettingsFollowersTests
{
    /// <summary>How long a test waits for what must happen by itself before it fails.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>The settings now, as the store holds them.</summary>
    private volatile AppSettings current = new();

    /// <summary>Whether the app exits.</summary>
    private volatile bool exiting;

    /// <summary>
    /// The finding: a lowered limit deletes for seconds, and <c>bclip</c> is switched off meanwhile. It goes off at once and
    /// stays off; it used to come back on as the first pass went on with the settings it had begun with.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SwitchedOffDuringASlowStep_StaysOff()
    {
        var pruning = new Gate();
        bool pipeOn = true;
        var followers = New()
            .Add("limits", _ => pruning.PassAsync())
            .Add("command line", s => pipeOn = s.EnableCommandLine);

        current = current with { EnableCommandLine = true, MaxItems = 10 };
        var first = followers.FollowAsync();
        await pruning.Entered.WaitAsync(Soon, TestContext.Current.CancellationToken);

        current = current with { EnableCommandLine = false };
        var second = followers.FollowAsync();
        Assert.False(pipeOn);

        pruning.Open();
        await Task.WhenAll(first, second).WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.False(pipeOn);
    }

    /// <summary>
    /// The step that takes its time is the one whose switch is flipped: it never overlaps itself, and ends on the newest
    /// value, whichever of its runs is slower.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SlowStep_NeverOverlapsItself_AndEndsOnTheNewest()
    {
        var gate = new Gate();
        int running = 0, most = 0;
        var applied = new List<bool>();
        var followers = New().Add("tab", async s =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await gate.PassAsync();
            applied.Add(s.ShowCmdTab);
            Interlocked.Decrement(ref running);
        });

        current = current with { ShowCmdTab = true };
        var first = followers.FollowAsync();
        await gate.Entered.WaitAsync(Soon, TestContext.Current.CancellationToken);

        // Off, on and off again while the first run is under way: one more run, with what is in effect at its start.
        foreach (bool on in new[] { false, true, false })
        {
            current = current with { ShowCmdTab = on };
            _ = followers.FollowAsync();
        }

        gate.Open();
        await first.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Equal([true, false], applied);
        Assert.Equal(1, most);
    }

    /// <summary>A step that takes minutes holds up neither the ones after it nor a later change of theirs.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SlowStep_HoldsUpNobody()
    {
        var gate = new Gate();
        var seen = new List<int>();
        var followers = New()
            .Add("limits", _ => gate.PassAsync())
            .Add("cards", s => seen.Add(s.LinesPerCard));

        current = current with { LinesPerCard = 7 };
        var all = followers.FollowAsync();
        Assert.Equal([7], seen);

        current = current with { LinesPerCard = 8 };
        _ = followers.FollowAsync();
        Assert.Equal([7, 8], seen);
        Assert.False(all.IsCompleted);

        gate.Open();
        await all.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A step that fails, at once or after an await, is logged and left behind: the later ones ("Don't send" among them) still
    /// follow, and the step itself tries again with the next change.
    /// </summary>
    /// <param name="late">Whether it fails after an await.</param>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="InvalidOperationException">Never out of the test: the failure under test.</exception>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailingStep_StopsNobodyElse(bool late)
    {
        int tried = 0;
        string? reports = null;
        var followers = New()
            .Add("snipping", async _ =>
            {
                tried++;
                if (late)
                {
                    await Task.Yield();
                }

                throw new InvalidOperationException("BC-TEST");
            })
            .Add("error reports", s => reports = s.ErrorReports);

        current = current with { ErrorReports = "off" };
        await followers.FollowAsync().WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Equal("off", reports);

        current = current with { ErrorReports = "ask" };
        await followers.FollowAsync().WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Equal("ask", reports);
        Assert.Equal(2, tried);
    }

    /// <summary>Without anything in the way: every step runs once per change, in the order it was added.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task EveryStep_RunsOncePerChange_InOrder()
    {
        var order = new List<string>();
        var followers = New()
            .Add("one", s => order.Add($"one {s.LinesPerCard}"))
            .Add("two", async s =>
            {
                order.Add($"two {s.LinesPerCard}");
                await Task.Yield();
            })
            .Add("three", s => order.Add($"three {s.LinesPerCard}"));

        foreach (int lines in new[] { 5, 6 })
        {
            current = current with { LinesPerCard = lines };
            await followers.FollowAsync().WaitAsync(Soon, TestContext.Current.CancellationToken);
        }

        Assert.Equal(["one 5", "two 5", "three 5", "one 6", "two 6", "three 6"], order);
    }

    /// <summary>
    /// A step that changes a setting itself (an id made on first use) is followed like any change and comes to rest: no step
    /// is entered from within itself.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task StepThatChangesASetting_ComesToRest()
    {
        SettingsFollowers? followers = null;
        int depth = 0, runs = 0;
        followers = New().Add("id", s =>
        {
            Assert.Equal(1, ++depth);
            runs++;
            if (s.ErrorReportsInstallId is null)
            {
                current = s with { ErrorReportsInstallId = "0123456789abcdef" };
                _ = followers!.FollowAsync();
            }

            depth--;
        });

        await followers.FollowAsync().WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Equal(2, runs);
    }

    /// <summary>An exit: nothing begins any more, neither the steps still to come nor another run of the one under way.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Exit_BeginsNothingMore()
    {
        var gate = new Gate();
        int slow = 0, quick = 0;
        var followers = New()
            .Add("limits", async _ =>
            {
                slow++;
                await gate.PassAsync();
            })
            .Add("stops the app", _ => exiting = true)
            .Add("tab", _ => quick++);

        var all = followers.FollowAsync();
        _ = followers.FollowAsync();
        gate.Open();
        await all.WaitAsync(Soon, TestContext.Current.CancellationToken);

        Assert.Equal(1, slow);
        Assert.Equal(0, quick);
        await followers.FollowAsync().WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Equal(1, slow);
    }

    /// <summary>
    /// The app follows changes only through its steps: the handler that hears of them awaits nothing and hands none of them
    /// the snapshot it was given, which is how an older pass undid a newer one.
    /// </summary>
    [Fact]
    public void App_FollowsThroughItsStepsOnly()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BetterClipboard.App", "AppController.cs"));
        var handler = Regex.Match(source, @"private void OnSettingsChanged\(object\? sender, AppSettings \w+\)\s*\{(?<body>.*?)\n    \}", RegexOptions.Singleline);
        Assert.True(handler.Success, "OnSettingsChanged was not found: adapt this test to where the app follows its settings now.");
        string body = handler.Groups["body"].Value;
        Assert.DoesNotContain("await ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("next", body, StringComparison.Ordinal);
        Assert.Contains("FollowAsync", body, StringComparison.Ordinal);

        // And every step takes the settings it is handed: one that read a captured snapshot would be the old fault again.
        Assert.DoesNotMatch(@"\.Add\(""[^""]+"", (async )?\(\) =>", source);
    }

    /// <summary>Followers over this test's settings and exit.</summary>
    /// <returns>The followers, without steps.</returns>
    private SettingsFollowers New() => new(() => current, () => exiting);

    /// <summary>The repository's root: the folder above the test binaries that holds the solution.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repository was not found above the test binaries.");
    }

    /// <summary>A place a step waits at until the test lets it go on.</summary>
    private sealed class Gate
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once a step waits here.</summary>
        public Task Entered => entered.Task;

        /// <summary>Waits here; at once when the gate is open already.</summary>
        /// <returns>A task completing when the gate opens.</returns>
        public Task PassAsync()
        {
            entered.TrySetResult();
            return open.Task;
        }

        /// <summary>Lets everyone go on, also those who come later.</summary>
        public void Open() => open.TrySetResult();
    }
}
