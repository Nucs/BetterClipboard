using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>Input arriving before WinUI has presented a panel must belong to exactly one summon.</summary>
public sealed class PanelTypeAheadTests
{
    /// <summary>A printable key that distinguishes the requested item from a newer partial match.</summary>
    private static readonly PanelKey Prefix = new(0x51, HotkeyModifiers.None, false, "q", 0);

    /// <summary>A shortcut, its search prefix and an early Enter must remain ordered and be delivered once.</summary>
    [Fact]
    public void EarlyPrefixPrecedesEnterAndCannotBeReadTwice()
    {
        var input = new PanelTypeAhead(10, 100);
        Assert.True(input.Accepts(10, 101));
        Assert.False(input.TryAdd(new PanelKey(0x09, HotkeyModifiers.Alt, false, null, 0)));
        Assert.True(input.TryAdd(Prefix));
        var enter = new PanelKey(0x0D, HotkeyModifiers.None, false, null, 0);
        Assert.True(input.TryAdd(enter));
        Assert.Equal([Prefix, enter], input.Take(10, 110));
        Assert.Empty(input.Take(10, 111));
        Assert.False(input.TryAdd(Prefix));
    }

    /// <summary>The old hook may finish a key after the new hook was installed, but before its first callback.</summary>
    [Fact]
    public void FirstKeyAlreadyInFlight_GoesToThePanelUntilHandoffIsConfirmed()
    {
        var input = new PanelTypeAhead(10, 100);
        Assert.True(input.Accepts(10, 101));
        var delivered = new List<PanelKey>();
        Assert.Empty(input.Take(10, 102, delivered.Add));
        Assert.True(input.TryAdd(Prefix));
        input.Cancel();
        Assert.False(input.TryAdd(Prefix));
        Assert.Equal(Prefix, Assert.Single(delivered));
    }

    /// <summary>Queued characters must never move into a different application or a later summon.</summary>
    /// <param name="target">The original window or its replacement.</param>
    /// <param name="elapsed">Milliseconds since the accepted shortcut.</param>
    [Theory]
    [InlineData(20, 1)]
    [InlineData(10, PanelTypeAhead.LifetimeMilliseconds)]
    public void SwitchOrTimeout_DiscardsPendingInput(int target, int elapsed)
    {
        var input = new PanelTypeAhead(10, 0);
        Assert.True(input.TryAdd(Prefix));
        Assert.False(input.Accepts(target, elapsed));
        Assert.Empty(input.Take(target, elapsed));
        Assert.False(input.TryAdd(Prefix));
    }
}
