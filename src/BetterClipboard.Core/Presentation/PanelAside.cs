namespace BetterClipboard.Core.Presentation;

/// <summary>
/// How the panel gets out of the way of cards the user drags out of it (CLAUDE.md §2.95): when they have left it for good, and how much
/// of it still shows from then on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it goes.</b> The panel opens next to where the user types, so it covers what the cards are meant for as often as not, and a drop
/// made there would only end on the panel.
/// </para>
/// <para>
/// <b>Why it turns see-through first.</b> From that moment on there is no way back to a group's icon in the same drag. The owner asked that
/// the panel says so: it fades at once to where the windows behind it show, and then goes.
/// </para>
/// <para>One object belongs to one drag, which feeds it with looks at the mouse; one thread, the panel's.</para>
/// </remarks>
public sealed class PanelAside
{
    /// <summary>
    /// How far outside the panel, in device-independent pixels, the cards still count as in it: a hand on its way to a group's icon, which
    /// stand at the panel's very edge, overshoots by about an icon's half.
    /// </summary>
    public const double LeaveMargin = 24;

    /// <summary>
    /// How long the cards must be farther out than that. Nothing is lost by the wait, for the panel is in the way only of what lies behind
    /// it, and a hand that overshot is back sooner.
    /// </summary>
    public static readonly TimeSpan LeaveTime = TimeSpan.FromMilliseconds(120);

    /// <summary>What shows of the panel, of 1, when it has turned see-through: enough to know it by, and the windows behind it are plain.</summary>
    public const double SeeThrough = 0.35;

    /// <summary>How long it takes to turn see-through: quick enough to be the answer to the cards leaving.</summary>
    public static readonly TimeSpan SeeThroughAfter = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// What shows of it for the rest of the drag, of 1: nothing. With <see cref="SeeThrough"/> here it would stay faintly in sight
    /// until the cards are let go.
    /// </summary>
    public const double AtRest = 0;

    /// <summary>How long after the cards left it there is no more of it than <see cref="AtRest"/>.</summary>
    public static readonly TimeSpan AtRestAfter = TimeSpan.FromMilliseconds(450);

    /// <summary>Since when the cards are outside the margin without having come back; <see langword="null"/> while they are not.</summary>
    private TimeSpan? outsideSince;

    /// <summary>When they left for good; <see langword="null"/> until then.</summary>
    private TimeSpan? leftAt;

    /// <summary>
    /// Whether the cards have left the panel for good: it lets the mouse through from then on, and takes nothing back, also when the
    /// pointer comes over it again. Stays <see langword="true"/> to the end of the drag.
    /// </summary>
    public bool HasLeft => leftAt is not null;

    /// <summary>How far a place lies outside a rectangle, on the axis on which it is farther.</summary>
    /// <param name="left">The rectangle's left edge, in pixels of the screen.</param>
    /// <param name="top">Its top edge.</param>
    /// <param name="right">Its right edge.</param>
    /// <param name="bottom">Its bottom edge.</param>
    /// <param name="x">The place, in pixels of the screen.</param>
    /// <param name="y">The place, in pixels of the screen.</param>
    /// <param name="scale">Pixels per device-independent pixel; anything not above 0 counts as 1.</param>
    /// <returns>The way in device-independent pixels; 0 inside and on the edge.</returns>
    public static double Outside(int left, int top, int right, int bottom, int x, int y, double scale)
    {
        // In long: a pointer far off on one side of a desktop of several screens must not wrap around.
        long across = Math.Max((long)left - x, (long)x - right);
        long along = Math.Max((long)top - y, (long)y - bottom);
        return Math.Max(0, Math.Max(across, along)) / (scale > 0 ? scale : 1);
    }

    /// <summary>Takes a look at the cards, held or already let go: the panel's way out goes on while a program still works on the drop.</summary>
    /// <param name="outside">How far outside the panel they are (<see cref="Outside"/>).</param>
    /// <param name="now">The moment, on any clock that only goes forward.</param>
    /// <param name="animates">Whether windows may move and fade on this PC; if not, the panel takes the two steps of its way at once.</param>
    /// <returns>How much of the panel shows, from 1, all of it, down to <see cref="AtRest"/>.</returns>
    public double Look(double outside, TimeSpan now, bool animates)
    {
        if (leftAt is null)
        {
            outsideSince = outside > LeaveMargin ? outsideSince ?? now : null;
            if (outsideSince is not { } since || now - since < LeaveTime)
            {
                return 1;
            }

            leftAt = now;
        }

        return Shows(now - leftAt.Value, animates);
    }

    /// <summary>How much of the panel shows so long after the cards left it.</summary>
    /// <param name="gone">The time since.</param>
    /// <param name="animates">Whether it fades or takes its steps at once.</param>
    /// <returns>From 1 quickly down to <see cref="SeeThrough"/>, and slowly on to <see cref="AtRest"/>.</returns>
    private static double Shows(TimeSpan gone, bool animates)
    {
        if (gone >= AtRestAfter)
        {
            return AtRest;
        }

        if (!animates)
        {
            return SeeThrough;
        }

        return gone < SeeThroughAfter
            ? 1 - ((1 - SeeThrough) * (gone / SeeThroughAfter))
            : SeeThrough - ((SeeThrough - AtRest) * ((gone - SeeThroughAfter) / (AtRestAfter - SeeThroughAfter)));
    }
}
