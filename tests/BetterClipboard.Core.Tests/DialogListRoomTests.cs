using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>The height of a dialog's list (<see cref="DialogListRoom"/>, CLAUDE.md §2.97), with the numbers of the reset's dialog.</summary>
public sealed class DialogListRoomTests
{
    /// <summary>The least height of the reset's list.</summary>
    private const double Least = 84;

    /// <summary>The most height of the reset's list.</summary>
    private const double Most = 294;

    /// <summary>
    /// The middle of every row's first line in the English dialog with ten settings: two rows of 50 that take two lines, seven of 31, and one
    /// of 50 again. All of it is 377 high.
    /// </summary>
    private static readonly double[] Ends = [21, 71, 121, 152, 183, 214, 245, 276, 307, 338];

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
        { 1500, 40, 84 },
        { 1500, -200, 84 },
        { 50, 40, 50 },
    };

    /// <summary>The height of all lines, what the rest of the dialog leaves, and the height of a list whose lines are known.</summary>
    public static TheoryData<double, double, double> Lists => new()
    {
        // It scrolls: 294 lies between the eighth row and the ninth, and looked like the end of the list. The words of the eighth say it.
        { 377, 500, 276 },
        { 377, 290, 276 },
        { 377, 276, 245 },
        { 377, 150, 121 },

        // It does not: whole, wherever its rows are.
        { 346, 500, 346 },
        { 60, 40, 60 },

        // Hardly any room: a row and a half, and all of the dialog scrolls.
        { 377, 40, 71 },
    };

    /// <summary>The list in dialogs with much room and with little.</summary>
    /// <param name="whole">The height of all its lines.</param>
    /// <param name="room">What the rest of the dialog leaves.</param>
    /// <param name="expected">Its height.</param>
    [Theory]
    [MemberData(nameof(Dialogs))]
    public void Height_IsWhatFits(double whole, double room, double expected) =>
        Assert.Equal(expected, DialogListRoom.Height(whole, room, Least, Most, []));

    /// <summary>
    /// A list that scrolls ends in the words of a line. WinUI shows a scroll bar only under the mouse: cut between two lines, a list of ten
    /// settings showed eight and looked complete (seen on the test desktop, 2026-12-31).
    /// </summary>
    /// <param name="whole">The height of all its lines.</param>
    /// <param name="room">What the rest of the dialog leaves.</param>
    /// <param name="expected">Its height.</param>
    [Theory]
    [MemberData(nameof(Lists))]
    public void Height_EndsInTheWordsOfALine(double whole, double room, double expected) =>
        Assert.Equal(expected, DialogListRoom.Height(whole, room, Least, Most, Ends));

    /// <summary>A line taller than half of what fits (a very narrow window, very large text): cut where it falls, or hardly any list is left.</summary>
    [Fact]
    public void Height_GivesNoMoreThanHalfAway()
    {
        Assert.Equal(Most, DialogListRoom.Height(900, 500, Least, Most, [21, 321, 621]));
        Assert.Equal(147, DialogListRoom.Height(900, 500, Least, Most, [21, 147, 621]));
        Assert.Throws<ArgumentNullException>(() => DialogListRoom.Height(900, 500, Least, Most, null!));
    }

    /// <summary>
    /// Whatever the numbers: never taller than its lines, and taller than the room only where the least height asks for it. While it
    /// scrolls it ends in the words of a line.
    /// </summary>
    [Fact]
    public void Height_NeverPushesTheRestOut()
    {
        for (double whole = 0; whole <= 700; whole += 7)
        {
            for (double room = -100; room <= 700; room += 9)
            {
                double height = DialogListRoom.Height(whole, room, Least, Most, Ends);
                Assert.True(height <= whole, $"{height} for {whole}");
                Assert.True(height <= room - DialogListRoom.Rounding || height <= Least, $"{height} of {whole} with room for {room}");
                Assert.True(height <= Most + DialogListRoom.Slack, $"{height} for {whole}");
                Assert.True(height == whole || Ends.Contains(height), $"{height} of {whole} with room for {room}");
            }
        }
    }
}
