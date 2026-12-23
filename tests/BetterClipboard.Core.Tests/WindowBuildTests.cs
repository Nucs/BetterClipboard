using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// <see cref="WindowBuild"/>: one window however often it is asked for, also when the requests arrive while its constructor
/// runs (WinUI lets queued work in there). The owner's report of 2026-12-23: a Win+V while the panel was being prepared after
/// an update left two panels, and the next Win+V put both on screen.
/// </summary>
public sealed class WindowBuildTests
{
    /// <summary>The first request builds and stores the window; every later one gets that window, and nothing is built again.</summary>
    [Fact]
    public void TheFirstRequestBuilds_LaterOnesGetTheSameWindow()
    {
        var app = new FakeApp();

        app.Show("first");
        app.Show("second");

        Assert.Equal(1, app.Built);
        Assert.Equal(["first", "second"], app.Shown);
        Assert.False(app.Build.IsRunning);
    }

    /// <summary>
    /// The report itself: the warm-up builds the panel, and a press comes out of its constructor. One window is built, the
    /// press shows it as soon as it is complete, and the warm-up has nothing left to do. The old <c>??=</c> built a second
    /// window for the press and then forgot it.
    /// </summary>
    [Fact]
    public void APressWhileTheWarmUpBuilds_OpensTheOneWindow_OnceItIsComplete()
    {
        var app = new FakeApp();
        app.DuringConstruction = () => app.Show("press");

        app.WarmUp();

        Assert.Equal(1, app.Built);
        Assert.Equal(["press"], app.Shown);
        Assert.Equal(0, app.WarmedUp);
        Assert.All(app.ShownWindows, window => Assert.Same(app.Window, window));
    }

    /// <summary>
    /// The next press then finds the window the first one opened, whichever request built it: with two windows it opened the
    /// second one beside the first, which is what the owner saw.
    /// </summary>
    [Fact]
    public void ThePressAfterThat_FindsTheWindowThatIsOpen()
    {
        var app = new FakeApp();
        app.DuringConstruction = () => app.Show("press");
        app.WarmUp();

        app.Show("next press");

        Assert.Equal(1, app.Built);
        Assert.Equal(2, app.ShownWindows.Count);
        Assert.Same(app.ShownWindows[0], app.ShownWindows[1]);
    }

    /// <summary>
    /// Two presses, the second while the first one builds the panel (before the warm-up): the panel opens once, where the
    /// user was at the newer press.
    /// </summary>
    [Fact]
    public void APressWhileAnotherPressBuilds_TakesItsPlace()
    {
        var app = new FakeApp();
        app.DuringConstruction = () => app.Show("second press");

        app.Show("first press");

        Assert.Equal(1, app.Built);
        Assert.Equal(["second press"], app.Shown);
    }

    /// <summary>
    /// Several presses during one build (an impatient user; six panels in the live check of the old build): the newest one
    /// opens the panel, once.
    /// </summary>
    [Fact]
    public void SeveralPressesDuringTheBuild_OnlyTheNewestCounts()
    {
        var app = new FakeApp();
        app.DuringConstruction = () =>
        {
            app.Show("1");
            app.Show("2");
            app.Show("3");
        };

        app.WarmUp();

        Assert.Equal(1, app.Built);
        Assert.Equal(["3"], app.Shown);
    }

    /// <summary>
    /// The warm-up asks for nothing of its own: one that comes due while a press builds the panel builds nothing, warms
    /// nothing, and does not take the place of a press that waits.
    /// </summary>
    [Fact]
    public void AWarmUpDuringTheBuild_NeitherBuildsNorReplacesAWaitingPress()
    {
        var app = new FakeApp();
        app.DuringConstruction = () =>
        {
            app.Show("second press");
            app.WarmUp();
        };

        app.Show("first press");

        Assert.Equal(1, app.Built);
        Assert.Equal(0, app.WarmedUp);
        Assert.Equal(["second press"], app.Shown);
    }

    /// <summary>
    /// The waiting request runs only once the window is stored and the build is over: it asks for the window like any
    /// request, and must get it, not wait for itself.
    /// </summary>
    [Fact]
    public void TheWaitingRequest_RunsAfterTheWindowIsStored()
    {
        var build = new WindowBuild();
        object? field = null;
        var seen = new List<(bool Stored, bool Running)>();

        bool goOn = build.TryGet(
            ref field,
            () =>
            {
                Assert.True(build.IsRunning);
                Assert.False(build.TryGet(ref field, () => new object(), () => seen.Add((field is not null, build.IsRunning)), out var early));
                Assert.Null(early);
                return new object();
            },
            request: null,
            out var window);

        Assert.False(goOn);
        Assert.Null(window);
        Assert.Equal([(true, false)], seen);
    }

    /// <summary>A request that waited is carried out once: a later build of a new window (the first was closed) runs nothing old.</summary>
    [Fact]
    public void AWaitingRequest_IsCarriedOutOnce()
    {
        var app = new FakeApp();
        app.DuringConstruction = () => app.Show("press");
        app.WarmUp();

        app.DuringConstruction = null;
        app.Forget();
        app.WarmUp();

        Assert.Equal(2, app.Built);
        Assert.Equal(["press"], app.Shown);
        Assert.Equal(1, app.WarmedUp);
    }

    /// <summary>
    /// A constructor that fails tells its own caller and leaves nothing behind: the field stays empty, what waited is dropped
    /// (the window it waited for never came), and the next request builds afresh.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown by the stand-in constructor; the test expects it and lets none out.</exception>
    [Fact]
    public void AFailedBuild_ReachesItsCaller_AndTheNextRequestBuildsAgain()
    {
        var app = new FakeApp();
        app.DuringConstruction = () =>
        {
            app.Show("press");
            throw new InvalidOperationException("no window");
        };

        Assert.Throws<InvalidOperationException>(app.WarmUp);
        Assert.Null(app.Window);
        Assert.False(app.Build.IsRunning);
        Assert.Empty(app.Shown);

        app.DuringConstruction = null;
        app.Show("next press");

        Assert.Equal(["next press"], app.Shown);
        Assert.NotNull(app.Window);
    }

    /// <summary>A missing constructor, and one that returns nothing, are refused; nothing is stored and nothing stays running.</summary>
    [Fact]
    public void RefusesAMissingBuild_AndABuildThatReturnsNothing()
    {
        var build = new WindowBuild();
        object? field = null;

        Assert.Throws<ArgumentNullException>(() => build.TryGet(ref field, null!, null, out _));
        Assert.Throws<InvalidOperationException>(() => build.TryGet(ref field, () => null!, null, out _));
        Assert.Null(field);
        Assert.False(build.IsRunning);
    }

    /// <summary>
    /// The app's use of the panel in miniature: a window field, a warm-up and presses that ask for it as
    /// <c>AppController.WarmUpFlyoutAsync</c> and <c>ShowFlyout</c> do, and a constructor that runs the app's queued work, as
    /// WinUI's does.
    /// </summary>
    private sealed class FakeApp
    {
        /// <summary>The one window (the controller's <c>flyout</c>).</summary>
        private FakeWindow? window;

        /// <summary>What the constructor runs before it returns: the queued presses and warm-ups; none by default.</summary>
        public Action? DuringConstruction { get; set; }

        /// <summary>The rule under test.</summary>
        public WindowBuild Build { get; } = new();

        /// <summary>The window the app holds now.</summary>
        public FakeWindow? Window => window;

        /// <summary>How many windows were built.</summary>
        public int Built { get; private set; }

        /// <summary>How often a window was warmed up.</summary>
        public int WarmedUp { get; private set; }

        /// <summary>The presses that showed a window, in order.</summary>
        public List<string> Shown { get; } = [];

        /// <summary>The window each of them showed.</summary>
        public List<FakeWindow> ShownWindows { get; } = [];

        /// <summary>A press: shows the window, or waits for it.</summary>
        /// <param name="press">Which press.</param>
        public void Show(string press)
        {
            if (Build.TryGet(ref window, Create, () => Show(press), out var got))
            {
                Shown.Add(press);
                ShownWindows.Add(got);
            }
        }

        /// <summary>The warm-up: builds the window ahead of time, unless it is there or on its way.</summary>
        public void WarmUp()
        {
            if (window is null && Build.TryGet(ref window, Create, request: null, out _))
            {
                WarmedUp++;
            }
        }

        /// <summary>The window was closed from outside: the next request builds another.</summary>
        public void Forget() => window = null;

        /// <summary>The constructor: the queued work runs before it returns.</summary>
        /// <returns>The window.</returns>
        private FakeWindow Create()
        {
            // Counted first, so a window made inside another one's construction counts too.
            Built++;
            var work = DuringConstruction;
            DuringConstruction = null;
            work?.Invoke();
            return new FakeWindow();
        }
    }

    /// <summary>A stand-in for a window; a class, so two are never equal by value.</summary>
    private sealed class FakeWindow;
}
