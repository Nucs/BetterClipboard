using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>Whose Ctrl it was at a click: a paste's or the user's (<see cref="PasteCtrlTimes"/>).</summary>
public class PasteCtrlTimesTests
{
    /// <summary>A paste answers for the Ctrl from the moment it presses it until a little after it is up, and for no other moment.</summary>
    [Fact]
    public void ThePaste_AnswersForItsOwnCtrlOnly()
    {
        var times = new PasteCtrlTimes();
        Assert.False(times.Covers(1_000_000));

        times.Begin(1_000_000);
        Assert.False(times.Covers(999_999));
        Assert.True(times.Covers(1_000_000));
        Assert.True(times.Covers(5_000_000));

        times.End(1_200_000);
        Assert.True(times.Covers(1_100_000));

        // The key's own event tells its moment only to 16 ms.
        Assert.True(times.Covers(1_216_000));
        Assert.False(times.Covers(1_250_000));
    }

    /// <summary>
    /// The panel gets to a click late, when the next paste may hold its Ctrl already: the times of the last pastes are all known. And
    /// a release without a press, which a paste sends to be safe, changes nothing.
    /// </summary>
    [Fact]
    public void EarlierPastes_AreRemembered()
    {
        var times = new PasteCtrlTimes();
        times.End(500);
        Assert.False(times.Covers(400));
        for (long paste = 1; paste <= 20; paste++)
        {
            times.Begin(paste * 1_000_000);
            times.End((paste * 1_000_000) + 100_000);
        }

        times.End(30_000_000);
        Assert.True(times.Covers(20_050_000));
        Assert.True(times.Covers(18_050_000));
        Assert.False(times.Covers(18_500_000));
        Assert.False(times.Covers(29_000_000));
    }

    /// <summary>
    /// Together with the changes of Ctrl the panel notes: a click made while a paste held Ctrl is a plain click although the panel is
    /// told of a Ctrl that went up after it, and a click of the user's own Ctrl later stays a Ctrl+click.
    /// </summary>
    [Fact]
    public void AClickDuringAPaste_IsAPlainClick()
    {
        var paste = new PasteCtrlTimes();
        var changes = new ClickKeyChanges();
        paste.Begin(1_000_000);
        paste.End(1_300_000);
        changes.Note(ClickKey.Ctrl, down: false, at: 1_300_000);

        Assert.True(changes.WasHeld(ClickKey.Ctrl, 1_150_000, heldNow: false));
        Assert.True(paste.Covers(1_150_000));

        changes.Note(ClickKey.Ctrl, down: true, at: 2_000_000);
        changes.Note(ClickKey.Ctrl, down: false, at: 2_200_000);
        Assert.True(changes.WasHeld(ClickKey.Ctrl, 2_100_000, heldNow: false));
        Assert.False(paste.Covers(2_100_000));
    }
}
