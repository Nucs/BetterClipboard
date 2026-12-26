namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The last times a paste held its own Ctrl down, so that a click counts by whose Ctrl it was at the moment it was made (CLAUDE.md
/// §2.94).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not only "now".</b> Ctrl of a paste stays down until the window took the V, up to a second. A click on a card of the pinned
/// panel meanwhile brings the panel to the front, and the Ctrl that goes up a moment later is told to the panel, which then
/// knows of a Ctrl that was down at the click (<see cref="ClickKeyChanges"/>) and not whose it was. The card would be selected
/// instead of pasted.
/// </para>
/// <para><b>Threads.</b> The thread that pastes notes, one paste at a time; any thread asks. The list is only ever replaced.</para>
/// </remarks>
public sealed class PasteCtrlTimes
{
    /// <summary>How many times are kept: more pastes than fit between a click and its handling.</summary>
    private const int Kept = 8;

    /// <summary>
    /// How long after its Ctrl went up a paste still answers for it, in microseconds. A key event that reaches the panel tells its
    /// moment only to the 16 ms of the tick count, and nobody presses Ctrl and clicks as quickly as that after a paste, which
    /// holds the user's keys back until then.
    /// </summary>
    private const long Slack = 20_000;

    /// <summary>The times, oldest first; the last one ends with <see cref="long.MaxValue"/> while Ctrl is down. Replaced as a whole.</summary>
    private (long Down, long Up)[] times = [];

    /// <summary>A paste is about to press its Ctrl: call it before the key goes down, so that nobody sees the key without its owner.</summary>
    /// <param name="at">The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    public void Begin(long at)
    {
        var known = Volatile.Read(ref times);
        Volatile.Write(ref times, [.. known.Skip(Math.Max(0, known.Length - Kept + 1)), (at, long.MaxValue)]);
    }

    /// <summary>The paste's Ctrl is up: call it after the key went up. Harmless without a <see cref="Begin"/> before.</summary>
    /// <param name="at">The moment, on the same clock.</param>
    public void End(long at)
    {
        var known = Volatile.Read(ref times);
        if (known is [.., (var down, long.MaxValue)])
        {
            Volatile.Write(ref times, [.. known.Take(known.Length - 1), (down, at + Slack)]);
        }
    }

    /// <summary>Whether a Ctrl that was down at a moment was a paste's.</summary>
    /// <param name="at">The moment, on the same clock.</param>
    /// <returns><see langword="true"/> when a paste held it then.</returns>
    public bool Covers(long at) => Volatile.Read(ref times).Any(time => at >= time.Down && at <= time.Up);
}
