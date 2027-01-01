using System.Diagnostics;

namespace BetterClipboard.Core.Presentation;

/// <summary>One of the two keys that change what a click on a card does (<see cref="CardClick.ActionFor"/>).</summary>
public enum ClickKey
{
    /// <summary>Ctrl, on either side.</summary>
    Ctrl = 0,

    /// <summary>Shift, on either side.</summary>
    Shift = 1,
}

/// <summary>
/// When Ctrl and Shift last went down and up, so that a click counts with the keys held when it was made and not with those held
/// when the panel gets to it (CLAUDE.md §2.94).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> The panel's thread handles a click a moment after it was made: a hundredth of a second as a rule, tenths while a
/// list or a picture keeps it busy. A quick user has let go of Ctrl by then, and whatever the thread can ask says so: the event's
/// own modifiers, its key state, the keyboard. The card they meant to select would be pasted into their document, and the panel
/// gone (seen on 2026-12-25: Ctrl let go 45 ms after the click).
/// </para>
/// <para>
/// <b>How.</b> Only what changed after the click matters. The first change of a key after it says how the key was before, and
/// without one it still is as it was. So nothing has to be complete: a change nobody saw, because the key went up while another
/// window had the keyboard, leaves the answer to the keyboard as it is now, never to a state remembered from long ago.
/// </para>
/// <para>
/// <b>Threads.</b> The thread that sees the keys notes them, the panel's hook or the panel itself; the panel asks. The list is
/// never changed, only replaced by a longer one, so neither ever waits for the other.
/// </para>
/// </remarks>
public sealed class ClickKeyChanges
{
    /// <summary>How many changes are kept: more than a hand makes while a click waits, and few enough to copy at every one.</summary>
    private const int Kept = 16;

    /// <summary>The longest a key event is believed to have waited (one minute, in microseconds); see <see cref="MomentOfKey"/>.</summary>
    private const uint LongestWait = 60_000_000;

    /// <summary>The changes, oldest first. Replaced as a whole.</summary>
    private Change[] changes = [];

    /// <summary>
    /// The present moment on the clock that pointer events carry (WinUI's <c>PointerPoint.Timestamp</c>): the performance counter,
    /// in microseconds.
    /// </summary>
    public static long Now => Stopwatch.GetElapsedTime(0).Ticks / TimeSpan.TicksPerMicrosecond;

    /// <summary>
    /// When a key event happened, on the clock of <see cref="Now"/>. WinUI stamps keys by another clock than pointers, Windows'
    /// tick count, and cuts the stamp to 32 bits (an <c>int</c> of microseconds, which starts over every 71 minutes): all it can
    /// tell is how long ago the key was pressed.
    /// </summary>
    /// <param name="stamp">The event's <c>KeyEventArgs.Timestamp</c>.</param>
    /// <param name="tickCount">The tick count now (<see cref="Environment.TickCount64"/>), in milliseconds.</param>
    /// <param name="now">The present moment (<see cref="Now"/>).</param>
    /// <returns>
    /// The moment, exact to the 16 ms of the tick count; <paramref name="now"/> for a stamp that makes no sense, which is right for
    /// every key that did not have to wait.
    /// </returns>
    public static long MomentOfKey(ulong stamp, long tickCount, long now)
    {
        uint age = unchecked((uint)(tickCount * 1000) - (uint)stamp);
        return age <= LongestWait ? now - age : now;
    }

    /// <summary>
    /// Notes that a key went down or up. Not for the repeats of a key that is held: a click before one would seem to have been
    /// made without the key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="down">Whether it went down.</param>
    /// <param name="at">When, on the clock of <see cref="Now"/>.</param>
    public void Note(ClickKey key, bool down, long at)
    {
        while (true)
        {
            var known = Volatile.Read(ref changes);
            Change[] next = [.. known.Skip(known.Length - Kept + 1), new Change(key, down, at)];
            if (ReferenceEquals(Interlocked.CompareExchange(ref changes, next, known), known))
            {
                return;
            }
        }
    }

    /// <summary>Whether a key was held at a moment that has passed.</summary>
    /// <param name="key">The key.</param>
    /// <param name="at">The moment, on the clock of <see cref="Now"/>: the click's.</param>
    /// <param name="heldNow">Whether the key is held now, by the keyboard: the answer when it has not changed since.</param>
    /// <returns><see langword="true"/> when it was held.</returns>
    public bool WasHeld(ClickKey key, long at, bool heldNow)
    {
        foreach (var change in Volatile.Read(ref changes))
        {
            if (change.Key == key && change.At > at)
            {
                // What it became first after the click it was not at the click.
                return !change.Down;
            }
        }

        return heldNow;
    }

    /// <summary>A key went down or up.</summary>
    /// <param name="Key">The key.</param>
    /// <param name="Down">Whether it went down.</param>
    /// <param name="At">When.</param>
    private readonly record struct Change(ClickKey Key, bool Down, long At);
}
