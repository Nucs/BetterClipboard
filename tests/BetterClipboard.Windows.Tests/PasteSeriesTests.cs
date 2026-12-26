using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Where the pastes after the first go when several cards are pasted (<see cref="PasteSeries"/>, CLAUDE.md §2.94): into the same
/// window or nowhere, and it is brought back only from behind BetterClipboard itself.
/// </summary>
public sealed class PasteSeriesTests
{
    /// <summary>What can be in front.</summary>
    private enum Front
    {
        /// <summary>The window the paste goes to.</summary>
        Target,

        /// <summary>A window of BetterClipboard: the pinned panel.</summary>
        Ours,

        /// <summary>Another program's window, or a dialog of the target.</summary>
        Other,

        /// <summary>None: Windows is between two windows.</summary>
        Nothing,
    }

    /// <summary>The wait under test.</summary>
    private readonly SeriesWait wait = new();

    /// <summary>A window that is still in front gets the next Ctrl+V at once.</summary>
    [Fact]
    public void TheSameWindow_IsReadyAtOnce() => Assert.Equal(SeriesStep.Go, Look(0, Front.Target));

    /// <summary>Windows names no window during a switch, and a window can flash up for a moment: neither ends the paste.</summary>
    [Fact]
    public void AMomentWithoutIt_IsWaitedOut()
    {
        Assert.Equal(SeriesStep.Wait, Look(0, Front.Nothing));
        Assert.Equal(SeriesStep.Wait, Look(200, Front.Other));
        Assert.Equal(SeriesStep.Wait, Look(599, Front.Nothing));
        Assert.Equal(SeriesStep.Go, Look(600, Front.Target));
    }

    /// <summary>
    /// Another program's window that stays in front ends it, and so does a dialog of the target: the window behind is not
    /// brought back, for the user or the target itself moved on.
    /// </summary>
    [Fact]
    public void AnotherWindow_EndsIt()
    {
        for (int now = 0; now < 600; now += 15)
        {
            Assert.Equal(SeriesStep.Wait, Look(now, Front.Other));
        }

        Assert.Equal(SeriesStep.GiveUp, Look(600, Front.Other));
    }

    /// <summary>
    /// The pinned panel, clicked while the cards go in, gives the keyboard back once the click has reached it: at once, the click
    /// would be lost, and with it the card the user clicked (found in the live check, 2026-12-25). It tries again when the panel
    /// comes back to the front, as it does while it handles the click, but not for ever.
    /// </summary>
    [Fact]
    public void OurOwnWindow_GivesTheKeyboardBackAfterTheClick()
    {
        Assert.Equal(SeriesStep.Wait, Look(0, Front.Ours));
        Assert.Equal(SeriesStep.Wait, Look(199, Front.Ours));
        Assert.Equal(SeriesStep.GiveBack, Look(200, Front.Ours));
        Assert.Equal(SeriesStep.Wait, Look(215, Front.Ours));
        Assert.Equal(SeriesStep.GiveBack, Look(400, Front.Ours));
        Assert.Equal(SeriesStep.Wait, Look(585, Front.Ours));
        Assert.Equal(SeriesStep.GiveUp, Look(600, Front.Ours));
    }

    /// <summary>
    /// A mouse button that is down in the panel is a click or a drag that is not over: the paste waits for its end however long
    /// it takes, and then still leaves the click its time.
    /// </summary>
    [Fact]
    public void APressInOurOwnWindow_IsWaitedOut()
    {
        for (int now = 0; now <= 3000; now += 15)
        {
            Assert.Equal(SeriesStep.Wait, Look(now, Front.Ours, pressed: true));
        }

        Assert.Equal(SeriesStep.Wait, Look(3150, Front.Ours));
        Assert.Equal(SeriesStep.GiveBack, Look(3200, Front.Ours));
        Assert.Equal(SeriesStep.Go, Look(3201, Front.Target));
    }

    /// <summary>
    /// The mouse in another program's window buys no time: the user is at work there. And after such a window the panel's own
    /// time begins anew.
    /// </summary>
    [Fact]
    public void APressElsewhere_ChangesNothing()
    {
        Assert.Equal(SeriesStep.Wait, Look(0, Front.Ours));
        Assert.Equal(SeriesStep.Wait, Look(150, Front.Other, pressed: true));
        Assert.Equal(SeriesStep.Wait, Look(300, Front.Ours));
        Assert.Equal(SeriesStep.Wait, Look(450, Front.Ours));
        Assert.Equal(SeriesStep.GiveBack, Look(500, Front.Ours));
        Assert.Equal(SeriesStep.GiveUp, Look(600, Front.Other, pressed: true));
    }

    /// <summary>
    /// What a browser's window is called: Edge's and Chrome's, that of a program built on them, a web view's inside another
    /// program, Firefox's. An editor, a console and Explorer are none.
    /// </summary>
    /// <param name="name">The window class.</param>
    /// <param name="isBrowser">Whether it is one.</param>
    [Theory]
    [InlineData("Chrome_WidgetWin_1", true)]
    [InlineData("Chrome_RenderWidgetHostHWND", true)]
    [InlineData("MozillaWindowClass", true)]
    [InlineData("Notepad", false)]
    [InlineData("ConsoleWindowClass", false)]
    [InlineData("CabinetWClass", false)]
    [InlineData("", false)]
    public void ABrowser_IsKnownByItsWindow(string name, bool isBrowser) => Assert.Equal(isBrowser, PasteHands.IsBrowserClass(name));

    /// <summary>
    /// What a terminal's window is called: Windows Terminal's, the classic console's, ConEmu's and WezTerm's. Editors with a terminal
    /// inside have a browser's window or their own, and nobody can tell where in them the keyboard is; "Window Class" is what every
    /// program made with winit has, Alacritty among them; mintty takes a list of files whole and writes it better itself.
    /// </summary>
    /// <param name="name">The window class.</param>
    /// <param name="isTerminal">Whether it is one.</param>
    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS", true)]
    [InlineData("ConsoleWindowClass", true)]
    [InlineData("VirtualConsoleClass", true)]
    [InlineData("org.wezfurlong.wezterm", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("SunAwtFrame", false)]
    [InlineData("Window Class", false)]
    [InlineData("mintty", false)]
    [InlineData("Notepad", false)]
    [InlineData("CabinetWClass", false)]
    [InlineData("ConsoleWindowClassic", false)]
    [InlineData("", false)]
    public void ATerminal_IsKnownByItsWindow(string name, bool isTerminal) => Assert.Equal(isTerminal, PasteHands.IsTerminalClass(name));

    /// <summary>No window, and one that is gone, is no terminal: the paste then goes as into any other.</summary>
    [Fact]
    public void NoWindow_IsNoTerminal()
    {
        Assert.False(PasteHands.IntoATerminal(0));
        Assert.False(PasteHands.IntoATerminal(0x7FFFFFF0));
    }

    /// <summary>One look of the wait.</summary>
    /// <param name="milliseconds">When, from its start.</param>
    /// <param name="front">What is in front.</param>
    /// <param name="pressed">Whether a mouse button is down.</param>
    /// <returns>What the paste does.</returns>
    private SeriesStep Look(int milliseconds, Front front, bool pressed = false) =>
        wait.Next(TimeSpan.FromMilliseconds(milliseconds), front == Front.Target, front == Front.Ours, pressed);
}
