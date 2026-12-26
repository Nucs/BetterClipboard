using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The keys of a click the panel handles late (<see cref="ClickKeyChanges"/>, CLAUDE.md §2.94): as they were when it was made. The
/// clicks here are made at the moment 1000.
/// </summary>
public sealed class ClickKeyChangesTests
{
    /// <summary>When the click under test was made.</summary>
    private const long Click = 1000;

    /// <summary>
    /// What Ctrl did (a moment and whether it went down), whether it is held when the click is handled, and whether it belongs to
    /// the click.
    /// </summary>
    public static TheoryData<(long At, bool Down)[], bool, bool> Ctrl => new()
    {
        // Nothing known: as the keyboard is now.
        { [], true, true },
        { [], false, false },

        // Held from before the click until now, and let go before the click.
        { [(900, true)], true, true },
        { [(800, true), (900, false)], false, false },

        // Let go after the click, before the panel got to it: the case it is for.
        { [(900, true), (1045, false)], false, true },

        // Pressed only after the click, and pressed and let go after it.
        { [(1045, true)], true, false },
        { [(1045, true), (1090, false)], false, false },

        // Let go and pressed again for the next click, while the first still waits.
        { [(900, true), (1045, false), (1200, true)], true, true },

        // Down before anyone looked: only its end is known.
        { [(1045, false)], false, true },

        // Its end was not seen, another window had the keyboard: the keyboard says how it is, not a press from long ago.
        { [(100, true)], false, false },

        // At the very moment of the click counts as before it.
        { [(1000, true)], true, true },
    };

    /// <summary>A click counts with Ctrl exactly when Ctrl was held as it was made.</summary>
    /// <param name="changes">What Ctrl did, in order.</param>
    /// <param name="heldNow">Whether it is held when the click is handled.</param>
    /// <param name="expected">Whether it was held at the click.</param>
    [Theory]
    [MemberData(nameof(Ctrl))]
    public void Click_CountsWithTheKeyItWasMadeWith((long At, bool Down)[] changes, bool heldNow, bool expected)
    {
        var keys = new ClickKeyChanges();
        foreach (var (at, down) in changes)
        {
            keys.Note(ClickKey.Ctrl, down, at);
        }

        Assert.Equal(expected, keys.WasHeld(ClickKey.Ctrl, Click, heldNow));

        // Shift has done nothing.
        Assert.False(keys.WasHeld(ClickKey.Shift, Click, heldNow: false));
        Assert.True(keys.WasHeld(ClickKey.Shift, Click, heldNow: true));
    }

    /// <summary>Ctrl and Shift are told apart, however their changes mix.</summary>
    [Fact]
    public void Keys_AreToldApart()
    {
        var keys = new ClickKeyChanges();
        keys.Note(ClickKey.Ctrl, down: true, 900);
        keys.Note(ClickKey.Shift, down: true, 1010);
        keys.Note(ClickKey.Ctrl, down: false, 1020);
        keys.Note(ClickKey.Shift, down: false, 1030);
        Assert.True(keys.WasHeld(ClickKey.Ctrl, Click, heldNow: false));
        Assert.False(keys.WasHeld(ClickKey.Shift, Click, heldNow: false));
    }

    /// <summary>
    /// The list stays short through a day of typing, and still knows the last changes: a user who selects card after card with
    /// Ctrl pressed anew for each is told right for the click that waits.
    /// </summary>
    [Fact]
    public void Changes_OldOnesAreForgotten_NewOnesKept()
    {
        var keys = new ClickKeyChanges();
        for (int i = 0; i < 1000; i++)
        {
            keys.Note(ClickKey.Shift, down: i % 2 == 0, i);
        }

        keys.Note(ClickKey.Ctrl, down: true, 990);
        keys.Note(ClickKey.Ctrl, down: false, 1040);
        for (int i = 0; i < 14; i++)
        {
            keys.Note(ClickKey.Shift, down: i % 2 == 0, 1100 + i);
        }

        Assert.True(keys.WasHeld(ClickKey.Ctrl, Click, heldNow: false));
        Assert.False(keys.WasHeld(ClickKey.Shift, Click, heldNow: false));
    }

    /// <summary>
    /// A key's stamp is Windows' tick count in microseconds, cut to an <c>int</c>: its age is right also where the stamp has
    /// started over or become negative, which it is half of the time. A stamp that is no such thing counts as now.
    /// </summary>
    /// <param name="tickCount">The tick count now, in milliseconds.</param>
    /// <param name="keyTick">The tick count at the key.</param>
    /// <param name="age">How long ago that was, in microseconds.</param>
    [Theory]
    [InlineData(3_350_843L, 3_350_453L, 390_000L)]
    [InlineData(1_000L, 1_000L, 0L)]
    [InlineData(4_294_968L, 4_294_900L, 68_000L)]
    [InlineData(900_000_123L, 900_000_000L, 123_000L)]
    [InlineData(1_000L, 1_016L, 0L)]
    [InlineData(900_000L, 100_000L, 0L)]
    public void MomentOfKey_TellsItsAge(long tickCount, long keyTick, long age)
    {
        ulong stamp = unchecked((ulong)(long)(int)(keyTick * 1000));
        Assert.Equal(5_000_000_000L - age, ClickKeyChanges.MomentOfKey(stamp, tickCount, 5_000_000_000L));
    }

    /// <summary>The clock runs forward, in microseconds.</summary>
    [Fact]
    public void Now_IsTheRunningClock()
    {
        long first = ClickKeyChanges.Now;
        Thread.Sleep(20);
        Assert.InRange(ClickKeyChanges.Now - first, 15_000, 20_000_000);
    }
}
