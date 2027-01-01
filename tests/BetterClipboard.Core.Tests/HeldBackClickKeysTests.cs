using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>Ctrl and Shift of a click made while a paste holds the user's keys back (<see cref="HeldBackClickKeys"/>).</summary>
public class HeldBackClickKeysTests
{
    /// <summary>
    /// The user picks the next cards while the last ones still go in: their Ctrl is known for exactly the clicks made with it, however
    /// late the panel asks.
    /// </summary>
    [Fact]
    public void ACtrlNobodyElseSees_IsKnown()
    {
        var keys = new HeldBackClickKeys();
        keys.Begin(1_000, ctrl: false, shift: false);
        keys.Note(ClickKey.Ctrl, down: true, 2_000);
        keys.Note(ClickKey.Ctrl, down: false, 3_000);
        keys.Note(ClickKey.Shift, down: true, 4_000);
        Assert.Equal((false, false), keys.At(1_500));
        Assert.Equal((true, false), keys.At(2_000));
        Assert.Equal((true, false), keys.At(2_999));
        Assert.Equal((false, false), keys.At(3_500));
        Assert.Equal((false, true), keys.At(9_000));
    }

    /// <summary>A key that was down already when the paste began (Shift of Shift+Enter) counts until it goes up.</summary>
    [Fact]
    public void AKeyHeldFromBefore_CountsUntilItGoesUp()
    {
        var keys = new HeldBackClickKeys();
        keys.Begin(1_000, ctrl: true, shift: true);
        keys.Note(ClickKey.Shift, down: false, 2_000);
        Assert.Equal((true, true), keys.At(1_999));
        Assert.Equal((true, false), keys.At(2_000));
    }

    /// <summary>
    /// Before the paste, after it and between two of them nothing is held back, and nothing is claimed: the keyboard has the answer.
    /// Also for a key that is told although nothing is held back.
    /// </summary>
    [Fact]
    public void OutsideAPaste_NothingIsClaimed()
    {
        var keys = new HeldBackClickKeys();
        keys.End(100);
        keys.Note(ClickKey.Ctrl, down: true, 200);
        Assert.Null(keys.At(300));

        keys.Begin(1_000, ctrl: false, shift: false);
        keys.Note(ClickKey.Ctrl, down: true, 1_500);
        keys.End(2_000);
        keys.Note(ClickKey.Ctrl, down: false, 2_500);
        Assert.Null(keys.At(999));
        Assert.Equal((true, false), keys.At(1_999));
        Assert.Null(keys.At(2_000));

        // The next paste starts from what it is told, not from the last one's keys.
        keys.Begin(3_000, ctrl: false, shift: false);
        Assert.Null(keys.At(2_999));
        Assert.Equal((false, false), keys.At(3_000));
    }

    /// <summary>
    /// A held key repeats thirty times a second: its repeats push no real change out, so a click made before a long hold still finds
    /// its keys.
    /// </summary>
    [Fact]
    public void Repeats_PushNothingOut()
    {
        var keys = new HeldBackClickKeys();
        keys.Begin(1_000, ctrl: false, shift: false);
        keys.Note(ClickKey.Shift, down: true, 2_000);
        keys.Note(ClickKey.Shift, down: false, 3_000);
        for (int repeat = 0; repeat < 500; repeat++)
        {
            keys.Note(ClickKey.Ctrl, down: true, 4_000 + repeat);
        }

        Assert.Equal((false, true), keys.At(2_500));
        Assert.Equal((true, false), keys.At(4_000));
    }

    /// <summary>The list stays short: of a very long paste, the last changes are known, and a moment before them claims nothing.</summary>
    [Fact]
    public void OnlyTheLastChanges_AreKept()
    {
        var keys = new HeldBackClickKeys();
        keys.Begin(0, ctrl: false, shift: false);
        for (int press = 1; press <= 200; press++)
        {
            keys.Note(ClickKey.Ctrl, down: press % 2 == 1, press * 1_000);
        }

        Assert.Null(keys.At(1_500));
        Assert.Equal((true, false), keys.At(199_500));
        Assert.Equal((false, false), keys.At(200_500));
    }
}
