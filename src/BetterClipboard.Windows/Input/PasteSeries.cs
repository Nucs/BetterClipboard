using System.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>What a paste of several cards does about the window that is in front (<see cref="SeriesWait"/>).</summary>
internal enum SeriesStep
{
    /// <summary>It is the window the cards go to: the next Ctrl+V may go.</summary>
    Go,

    /// <summary>Something else is, for the moment: look again.</summary>
    Wait,

    /// <summary>BetterClipboard's own window is, and has had its click: it gives the keyboard back.</summary>
    GiveBack,

    /// <summary>Something else stays there: the paste ends here.</summary>
    GiveUp,
}

/// <summary>
/// One wait of a paste of several cards for its window, look after look. Without a clock and without windows, so that tests give
/// it both.
/// </summary>
internal sealed class SeriesWait
{
    /// <summary>
    /// How long something else may be in front before the paste ends: a switch Windows has not finished, or a window that
    /// flashes up while the target takes what it got.
    /// </summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// How long BetterClipboard's own window stays in front before it gives the keyboard back, and from one time to the next:
    /// the click that brought it there has to reach it first. Taken from under a press, it is no click any more, and the card the
    /// user clicked is never pasted. Longer than a tap with a finger, which no mouse button tells of.
    /// </summary>
    internal static readonly TimeSpan ClickTime = TimeSpan.FromMilliseconds(200);

    /// <summary>From when on the patience counts.</summary>
    private TimeSpan since;

    /// <summary>
    /// Since when BetterClipboard's own window is in front without a mouse button down, or since it last gave the keyboard back;
    /// <see langword="null"/> while something else is there.
    /// </summary>
    private TimeSpan? quiet;

    /// <summary>One look.</summary>
    /// <param name="now">When, from the start of the wait.</param>
    /// <param name="isWanted">Whether the window in front is the one the cards go to.</param>
    /// <param name="isOurs">Whether it is BetterClipboard's own.</param>
    /// <param name="isPressed">Whether a mouse button is down.</param>
    /// <returns>What to do.</returns>
    public SeriesStep Next(TimeSpan now, bool isWanted, bool isOurs, bool isPressed)
    {
        if (isWanted)
        {
            return SeriesStep.Go;
        }

        if (!isOurs)
        {
            // Another program's window, a dialog of the target, or none at all: nothing is brought back from behind those.
            quiet = null;
        }
        else if (isPressed)
        {
            // The user clicks a card in the pinned panel or drags its scroll bar: that takes as long as it takes.
            since = now;
            quiet = now;
        }
        else if (now - (quiet ??= now) >= ClickTime && now - since < Patience)
        {
            quiet = now;
            return SeriesStep.GiveBack;
        }

        return now - since >= Patience ? SeriesStep.GiveUp : SeriesStep.Wait;
    }
}

/// <summary>
/// The pastes of several cards into one window, one after the other (CLAUDE.md §2.94): the later ones go to the very window
/// that took the first, or nowhere.
/// </summary>
/// <remarks>
/// <para>
/// A paste of one card brings its target to the front when something else is there. Between two cards that would take the
/// keyboard from a user who went elsewhere, or push a dialog of the target aside and paste behind it. So nothing is brought to
/// the front here, with one exception: BetterClipboard's own window (the pinned panel, clicked meanwhile) gives the keyboard
/// back, as it does before every paste. What was clicked there waits for its turn (<c>AppController.SeveralCards.cs</c>).
/// </para>
/// <para>One object belongs to one paste of several cards, which uses it for one Ctrl+V after the other.</para>
/// </remarks>
public sealed class PasteSeries
{
    /// <summary>
    /// How often one Ctrl+V looks for its window again because that lost the keyboard in the last moment before the keys went
    /// (<see cref="HasLostWindow"/>): a click in the pinned panel does that. Bounded, so that two windows that take turns in
    /// front cannot keep a paste, and the user's keys with it, for ever.
    /// </summary>
    internal const int MaximumLooks = 5;

    /// <summary>The window that was in front when the first Ctrl+V was sent; 0 before that.</summary>
    private nint window;

    /// <summary>
    /// When the series gave the keyboard back to its window, a <see cref="Stopwatch.GetTimestamp"/> value: the window's settle
    /// time counts from then. 0 when it never had to.
    /// </summary>
    internal long ActivatedAt { get; private set; }

    /// <summary>Waits until the series' window has the keyboard (<see cref="SeriesWait"/>).</summary>
    /// <param name="target">The window the paste goes to; for the first Ctrl+V a popup of it counts as the window itself.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="false"/> when something else stayed in front.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    internal async Task<bool> WaitForWindowAsync(nint target, CancellationToken cancellationToken)
    {
        var wait = new SeriesWait();
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            nint front = GetForegroundWindow();
            switch (wait.Next(Stopwatch.GetElapsedTime(start), front != 0 && IsWanted(front, target), front != 0 && IsOurs(front), UserActivity.AnyButtonHeld()))
            {
                case SeriesStep.Go:
                    return true;
                case SeriesStep.GiveUp:
                    return false;
                case SeriesStep.GiveBack:
                    ForegroundHelper.Activate(window == 0 ? target : window);
                    ActivatedAt = Stopwatch.GetTimestamp();
                    break;
            }

            await Task.Delay(15, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether something else came to the front while the paste waited for its window; not in the moments in which Windows names
    /// no window at all (<see cref="ForegroundHelper.IsAnotherWindowInForeground"/> says why).
    /// </summary>
    /// <param name="target">The window the paste goes to.</param>
    /// <returns><see langword="true"/> when the keys would go elsewhere.</returns>
    internal bool HasLostWindow(nint target) => GetForegroundWindow() is var front && front != 0 && !IsWanted(front, target);

    /// <summary>Remembers the window that gets the first Ctrl+V, right before it is sent; does nothing for the later ones.</summary>
    /// <param name="target">The window the paste goes to, for a moment in which Windows names none.</param>
    internal void NoteWindow(nint target)
    {
        if (window == 0)
        {
            window = GetForegroundWindow() is var front && front != 0 ? front : target;
        }
    }

    /// <summary>
    /// Whether the window in front is the one the series goes to: before the first Ctrl+V the target or a popup of it, from then
    /// on exactly the window that took it. A dialog the target opened over itself would swallow the next card.
    /// </summary>
    /// <param name="front">The window in front, not 0.</param>
    /// <param name="target">The window the paste goes to.</param>
    /// <returns>Whether it is.</returns>
    private bool IsWanted(nint front, nint target) => window == 0 ? front == target || GetAncestor(front, GA_ROOTOWNER) == target : front == window;

    /// <summary>Whether a window is BetterClipboard's own.</summary>
    /// <param name="front">The window.</param>
    /// <returns><see langword="true"/> for a window of this process.</returns>
    private static bool IsOurs(nint front) => GetWindowThreadProcessId(front, out uint process) != 0 && process == (uint)Environment.ProcessId;
}
