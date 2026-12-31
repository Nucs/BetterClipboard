using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>The height of a dialog's list (<see cref="DialogListRoom"/>, CLAUDE.md §2.97), with the numbers of the reset's dialog.</summary>
public sealed class DialogListRoomTests
{
    /// <summary>The least height of the reset's list.</summary>
    private const double Least = 72;

    /// <summary>The most height of the reset's list.</summary>
    private const double Most = 294;

    /// <summary>The height of all lines, what the rest of the dialog leaves, and the list's height.</summary>
    public static TheoryData<double, double, double> Dialogs => new()
    {
        // Short: whole. Longer than it should be by a hair, or by one or two lines: whole all the same. Longer than that: it scrolls.
        { 100, 500, 100 },
        { 294, 500, 294 },
        { 295, 500, 295 },
        { 358, 500, 358 },
        { 359, 500, 294 },
        { 1500, 500, 294 },

        // Nine settings, two or three of them on two lines: with the last one out of sight, the button would count one more than anybody sees.
        { 327, 500, 327 },
        { 346, 500, 346 },

        // Before the dialog says how much there is.
        { 1500, double.PositiveInfinity, 294 },
        { 100, double.PositiveInfinity, 100 },

        // Less room: all of it but the rounding; the line more does not fit.
        { 1500, 200, 199 },
        { 300, 300, 294 },
        { 290, 290, 289 },

        // Hardly any room, or none: a few lines, and all of the dialog scrolls. A list shorter than those is not made longer.
        { 1500, 40, 72 },
        { 1500, -200, 72 },
        { 50, 40, 50 },
    };

    /// <summary>The list in dialogs with much room and with little.</summary>
    /// <param name="whole">The height of all its lines.</param>
    /// <param name="room">What the rest of the dialog leaves.</param>
    /// <param name="expected">Its height.</param>
    [Theory]
    [MemberData(nameof(Dialogs))]
    public void Height_IsWhatFits(double whole, double room, double expected) =>
        Assert.Equal(expected, DialogListRoom.Height(whole, room, Least, Most));

    /// <summary>
    /// Whatever the numbers: never taller than its lines, never a gap below it, and taller than the room only where the least height
    /// asks for it.
    /// </summary>
    [Fact]
    public void Height_NeverPushesTheRestOut()
    {
        for (double whole = 0; whole <= 700; whole += 7)
        {
            for (double room = -100; room <= 700; room += 9)
            {
                double height = DialogListRoom.Height(whole, room, Least, Most);
                Assert.True(height <= whole, $"{height} for {whole}");
                Assert.True(height <= room - DialogListRoom.Rounding || height == Math.Min(whole, Least), $"{height} of {whole} with room for {room}");
                Assert.True(height <= Most + DialogListRoom.Slack, $"{height} for {whole}");
            }
        }
    }
}
