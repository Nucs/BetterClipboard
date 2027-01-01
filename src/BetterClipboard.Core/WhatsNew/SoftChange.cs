namespace BetterClipboard.Core.WhatsNew;

/// <summary>What a turn of the wheel did at the end (or the top) of a version's page.</summary>
/// <param name="IsTaken">Whether the turn was spent on the change, so the page must not scroll by it.</param>
/// <param name="Pull">How far the change has come, -1 (up, to the newer version) to 1 (down, to the older one); the ring and the page's give.</param>
/// <param name="Change">1 to change to the older version now, -1 to the newer one, 0 to stay.</param>
public readonly record struct SoftChangeTurn(bool IsTaken, double Pull, int Change);

/// <summary>
/// The soft change from one version's page to the next (CLAUDE.md §2.96; the owner, 2026-12-29: "if i keep scrolling reaching
/// the end, it will soft-change-page when i keep scrolling at the bottom"): turns of the wheel past the end add up, a ring
/// fills, and at three notches the older version glides in; the same upward from the top of an older one.
/// </summary>
/// <remarks>
/// <para>
/// <b>A page never changes under a wheel that is only running out.</b> A quick spin through the fixes reaches the end with
/// turns to spare. Those do not count: the change begins with a turn that comes after a short rest
/// (<see cref="FreshAfter"/>), or once an ordinary wheel has gone on at the end for <see cref="SettleTime"/>. The many small turns
/// of a touchpad or a free-spinning wheel run out by themselves for a second and more after the fingers are gone, so there only
/// the rest counts: the next stroke begins the change.
/// </para>
/// <para>What was collected is forgotten after <see cref="ForgetAfter"/> without a turn, and at once by a turn the other way.</para>
/// <para>
/// <b>A finger sends no turns.</b> WinUI scrolls by touch, and by most touchpads, without telling the wheel's event. There a whole
/// stroke that began at the end and moved nothing counts (<see cref="Stroke"/>), and two of them change the page.
/// </para>
/// </remarks>
public sealed class SoftChange
{
    /// <summary>How much turning changes the page: three notches of an ordinary wheel (120 each).</summary>
    public const double Needed = 360;

    /// <summary>
    /// The most one event counts, so that a free-spinning wheel's burst is still several turns. Also one notch: an event below it
    /// comes from a touchpad or a finely resolved wheel.
    /// </summary>
    private const double MostPerTurn = 120;

    /// <summary>A turn this long after the one before is a new one, not the rest of a spin.</summary>
    public static readonly TimeSpan FreshAfter = TimeSpan.FromMilliseconds(160);

    /// <summary>How long a spin of whole notches that reached the end must go on before it counts.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(300);

    /// <summary>After this long without a turn everything collected is forgotten.</summary>
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromMilliseconds(900);

    /// <summary>The same after a stroke: the next one ends only when the finger has gone all the way again and the page has sprung back.</summary>
    public static readonly TimeSpan ForgetStrokeAfter = TimeSpan.FromMilliseconds(2200);

    /// <summary>How long what was collected last is kept: a turn's or a stroke's time.</summary>
    private TimeSpan keptFor = ForgetAfter;

    private double collected;
    private TimeSpan? edgeSince;
    private TimeSpan? lastTurn;

    /// <summary>How far the change has come, as <see cref="SoftChangeTurn.Pull"/>.</summary>
    public double Pull => Math.Clamp(collected / Needed, -1, 1);

    /// <summary>Takes a turn of the wheel.</summary>
    /// <param name="delta">The wheel's delta as Windows gives it: positive away from the user (up), 120 a notch.</param>
    /// <param name="atTop">Whether the page is scrolled to its top.</param>
    /// <param name="atEnd">Whether it is scrolled to its end; a page that fits is at both.</param>
    /// <param name="hasNewer">Whether a newer version's page exists.</param>
    /// <param name="hasOlder">Whether an older version's page exists.</param>
    /// <param name="now">A clock that only goes forward.</param>
    /// <returns>What to do.</returns>
    public SoftChangeTurn Turn(double delta, bool atTop, bool atEnd, bool hasNewer, bool hasOlder, TimeSpan now)
    {
        bool fresh = lastTurn is not { } last || now - last > FreshAfter;
        if (lastTurn is { } before && now - before > keptFor)
        {
            collected = 0;
        }

        lastTurn = now;
        keptFor = ForgetAfter;
        bool down = delta < 0;
        if (delta == 0 || !(down ? atEnd && hasOlder : atTop && hasNewer))
        {
            Reset();
            return new SoftChangeTurn(false, 0, 0);
        }

        if (edgeSince is null)
        {
            edgeSince = now;
            if (!fresh)
            {
                return new SoftChangeTurn(false, 0, 0);
            }
        }
        else if (!fresh && collected == 0 && (Math.Abs(delta) < MostPerTurn || now - edgeSince < SettleTime))
        {
            // Still the spin that brought the page to its end, or a touchpad running out.
            return new SoftChangeTurn(true, 0, 0);
        }

        double turned = Math.Clamp(-delta, -MostPerTurn, MostPerTurn);
        collected = Math.Sign(turned) == Math.Sign(collected) ? collected + turned : turned;
        if (Math.Abs(collected) < Needed)
        {
            return new SoftChangeTurn(true, Pull, 0);
        }

        int change = Math.Sign(collected);
        Reset();
        return new SoftChangeTurn(true, change, change);
    }

    /// <summary>
    /// Takes a stroke of a finger (or of a touchpad that scrolls like one) that began with the page at its end or top and moved
    /// nothing: the user pushed on. One stroke alone may be a mistake, the second is meant.
    /// </summary>
    /// <param name="down">Whether the stroke went on past the end, <see langword="false"/> for past the top.</param>
    /// <param name="hasNewer">Whether a newer version's page exists.</param>
    /// <param name="hasOlder">Whether an older version's page exists.</param>
    /// <param name="now">The same clock as <see cref="Turn"/>'s.</param>
    /// <returns>What to do, as after a turn.</returns>
    public SoftChangeTurn Stroke(bool down, bool hasNewer, bool hasOlder, TimeSpan now)
    {
        if (!(down ? hasOlder : hasNewer))
        {
            Reset();
            return default;
        }

        if (lastTurn is { } before && now - before > keptFor)
        {
            collected = 0;
        }

        lastTurn = now;
        keptFor = ForgetStrokeAfter;
        double stroke = down ? Needed / 2 : -Needed / 2;
        collected = Math.Sign(stroke) == Math.Sign(collected) ? collected + stroke : stroke;
        if (Math.Abs(collected) < Needed)
        {
            return new SoftChangeTurn(true, Pull, 0);
        }

        int change = Math.Sign(collected);
        Reset();
        return new SoftChangeTurn(true, change, change);
    }

    /// <summary>
    /// Notes a turn that came while one page gives way to the next. It is lost on purpose; noted, it keeps the same spin from
    /// counting as a new one on the page that comes, which would leaf through all versions at once.
    /// </summary>
    /// <param name="now">The same clock as <see cref="Turn"/>'s.</param>
    public void Ignore(TimeSpan now)
    {
        Reset();
        lastTurn = now;
    }

    /// <summary>
    /// Whether what was collected is to be forgotten now: the view asks while the ring shows something, and lets the page
    /// slide back.
    /// </summary>
    /// <param name="now">The same clock as <see cref="Turn"/>'s.</param>
    /// <returns><see langword="true"/> once, when the last turn is too long ago.</returns>
    public bool ForgetIfIdle(TimeSpan now)
    {
        if (collected == 0 || lastTurn is not { } last || now - last <= keptFor)
        {
            return false;
        }

        Reset();
        return true;
    }

    /// <summary>Starts over: another page shows, or the wheel went back into the page.</summary>
    public void Reset()
    {
        collected = 0;
        edgeSince = null;
    }
}
