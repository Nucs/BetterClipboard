using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Where the button of a drag came up (CLAUDE.md §2.95), told by a thread that has nothing else to do. With a mouse of the test's own: nobody's real one is moved, or looked at.
/// </summary>
public sealed class MouseTrailTests
{
    /// <summary>The hand of a test: where it is and whether it holds the button, changed together as Windows does it.</summary>
    private sealed class Mouse
    {
        /// <summary>One moment of it.</summary>
        /// <param name="Down">Whether the button is down.</param>
        /// <param name="At">Where it is; <see langword="null"/> while another desktop has it.</param>
        private sealed record Moment(bool Down, ScreenPoint? At);

        /// <summary>The present moment.</summary>
        private volatile Moment moment = new(true, new ScreenPoint(10, 10));

        /// <summary>How often it was asked for its place.</summary>
        private int looks;

        /// <summary>How often it was asked for its place.</summary>
        public int Looks => Volatile.Read(ref looks);

        /// <summary>Whether the button is down.</summary>
        /// <returns>Whether it is.</returns>
        public bool IsDown() => moment.Down;

        /// <summary>Where it is.</summary>
        /// <returns>The place.</returns>
        public ScreenPoint? Cursor()
        {
            Interlocked.Increment(ref looks);
            return moment.At;
        }

        /// <summary>Goes somewhere.</summary>
        /// <param name="down">With the button down or up.</param>
        /// <param name="at">Where to.</param>
        public void Go(bool down, ScreenPoint? at) => moment = new Moment(down, at);

        /// <summary>Rests until it was looked at twice more: then the place it has now is known.</summary>
        public void RestUntilSeen()
        {
            int before = Looks;
            Assert.True(SpinWait.SpinUntil(() => Looks >= before + 2, TimeSpan.FromSeconds(20)), "Nobody looked at the mouse.");
        }
    }

    /// <summary>
    /// The last place with the button down counts, not the one the hand has gone on to; also when nobody asks before the hand is far away, and however often it is asked.
    /// </summary>
    [Fact]
    public void TheLastPlaceWithTheButtonDown_Counts()
    {
        var mouse = new Mouse();
        using var trail = new MouseTrail(mouse.IsDown, mouse.Cursor);
        mouse.RestUntilSeen();
        mouse.Go(down: true, new ScreenPoint(300, 200));
        mouse.RestUntilSeen();
        mouse.Go(down: false, new ScreenPoint(450, 275));
        Assert.Equal(new ScreenPoint(300, 200), trail.WhereLetGo());

        // A new press is another drag's.
        mouse.Go(down: true, new ScreenPoint(5, 5));
        Assert.Equal(new ScreenPoint(300, 200), trail.WhereLetGo());
        int looks = mouse.Looks;
        Thread.Sleep(20);
        Assert.Equal(looks, mouse.Looks);
    }

    /// <summary>
    /// Nobody knows while the button is down, and the question is answered all the same, soon enough for the panel's thread; nor when it was up before the first look.
    /// </summary>
    [Fact]
    public void WhereNobodyKnows_ItSaysSo()
    {
        var held = new Mouse();
        using var trail = new MouseTrail(held.IsDown, held.Cursor);
        held.RestUntilSeen();
        Assert.Null(trail.WhereLetGo());

        var gone = new Mouse();
        gone.Go(down: false, new ScreenPoint(300, 200));
        using var late = new MouseTrail(gone.IsDown, gone.Cursor);
        Assert.Null(late.WhereLetGo());
    }

    /// <summary>
    /// A moment in which the mouse cannot be read, as another desktop has it, does not lose the place known before; and a mouse that fails altogether ends the trail, not the process.
    /// </summary>
    [Fact]
    public void AMouseThatCannotBeRead_LosesNothing()
    {
        var mouse = new Mouse();
        using var trail = new MouseTrail(mouse.IsDown, mouse.Cursor);
        mouse.RestUntilSeen();
        mouse.Go(down: true, null);
        mouse.RestUntilSeen();
        mouse.Go(down: false, null);
        Assert.Equal(new ScreenPoint(10, 10), trail.WhereLetGo());

        using var failed = new MouseTrail(Fail, () => new ScreenPoint(1, 1));
        Assert.Null(failed.WhereLetGo());
    }

    /// <summary>A mouse button that cannot be asked.</summary>
    /// <returns>Nothing.</returns>
    /// <exception cref="InvalidOperationException">Always.</exception>
    private static bool Fail() => throw new InvalidOperationException("BC-TEST");

    /// <summary>A drag that is over ends the trail, although the button is still down: Esc gave it up, or the panel is gone.</summary>
    [Fact]
    public void ADragThatIsOver_IsNotFollowed()
    {
        var mouse = new Mouse();
        var trail = new MouseTrail(mouse.IsDown, mouse.Cursor);
        mouse.RestUntilSeen();
        trail.Dispose();
        Assert.True(SpinWait.SpinUntil(() => { int looks = mouse.Looks; Thread.Sleep(20); return looks == mouse.Looks; }, TimeSpan.FromSeconds(20)), "It went on looking.");
        mouse.Go(down: false, new ScreenPoint(300, 200));
        Assert.Null(trail.WhereLetGo());
        trail.Dispose();
    }
}
