namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Which of Ctrl and Shift the user held while a paste kept their keys from every program, the panel among them (CLAUDE.md §2.94):
/// the only thing that knows it for a click made meanwhile.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> From the key that asks for a paste until its last Ctrl is up again, what a person types is held back and typed
/// afterwards (CLAUDE.md §2.54). With several cards that can take seconds, and a quick user picks the next ones in a pinned panel
/// by then. Their clicks arrive and their Ctrl does not: neither the keyboard nor any event of the panel knows of it, and the
/// cards they meant to select were pasted one after the other (found in the QA of 2026-12-25).
/// </para>
/// <para>
/// <b>Threads.</b> The thread that holds the keys back notes; any thread asks. The list is never changed, only replaced.
/// </para>
/// </remarks>
public sealed class HeldBackClickKeys
{
    /// <summary>How many states are kept: more than two hands make while a click waits, and few enough to copy at every one.</summary>
    private const int Kept = 32;

    /// <summary>What was true from which moment on, oldest first. Replaced as a whole.</summary>
    private State[] states = [];

    /// <summary>The user's keys are held back from now on.</summary>
    /// <param name="at">The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    /// <param name="ctrl">Whether Ctrl was down already: its key-down reached the programs, and only its key-up will be held back.</param>
    /// <param name="shift">Whether Shift was down already.</param>
    public void Begin(long at, bool ctrl, bool shift) => Add(new State(at, IsHeldBack: true, ctrl, shift));

    /// <summary>
    /// A key that is held back went down or up. The repeats of a held key may be told as well: they change nothing. Without a
    /// <see cref="Begin"/> before, nothing is noted.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="down">Whether it is down now, on either side of the keyboard.</param>
    /// <param name="at">The moment, on the same clock.</param>
    public void Note(ClickKey key, bool down, long at)
    {
        if (Volatile.Read(ref states) is not [.., { IsHeldBack: true } last])
        {
            return;
        }

        var next = key == ClickKey.Ctrl ? last with { Ctrl = down } : last with { Shift = down };
        if (next != last)
        {
            Add(next with { At = at });
        }
    }

    /// <summary>The keys reach the programs again, those held back among them: who asks for a later moment asks the keyboard.</summary>
    /// <param name="at">The moment, on the same clock.</param>
    public void End(long at)
    {
        if (Volatile.Read(ref states) is [.., { IsHeldBack: true }])
        {
            Add(new State(at, IsHeldBack: false, Ctrl: false, Shift: false));
        }
    }

    /// <summary>The keys the user held at a moment at which their keys were held back.</summary>
    /// <param name="moment">The moment, on the same clock: the click's.</param>
    /// <returns>Both keys; <see langword="null"/> when nothing was held back then, and the keyboard or its events have the answer.</returns>
    public (bool Ctrl, bool Shift)? At(long moment) =>
        Volatile.Read(ref states).LastOrDefault(state => state.At <= moment) is { IsHeldBack: true } then ? (then.Ctrl, then.Shift) : null;

    /// <summary>Appends a state and lets the oldest go. Only ever called by the one thread that holds the keys back.</summary>
    /// <param name="state">The state.</param>
    private void Add(State state)
    {
        var known = Volatile.Read(ref states);
        Volatile.Write(ref states, [.. known.Skip(Math.Max(0, known.Length - Kept + 1)), state]);
    }

    /// <summary>What was true from a moment on.</summary>
    /// <param name="At">The moment.</param>
    /// <param name="IsHeldBack">Whether the user's keys were held back.</param>
    /// <param name="Ctrl">Whether the user held Ctrl; means nothing while nothing is held back.</param>
    /// <param name="Shift">Whether the user held Shift; as above.</param>
    private readonly record struct State(long At, bool IsHeldBack, bool Ctrl, bool Shift);
}
