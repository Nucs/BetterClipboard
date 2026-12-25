using System.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The pastes of several cards into one window, one after the other (CLAUDE.md §2.94): the later ones go to the very window
/// that took the first, or nowhere.
/// </summary>
/// <remarks>
/// <para>
/// A paste of one card brings its target to the front when something else is there. Between two cards that would take the
/// keyboard from a user who went elsewhere, or push a dialog of the target aside and paste behind it. So nothing is brought to
/// the front here, with one exception: BetterClipboard's own window (the pinned panel, clicked meanwhile) gives the keyboard
/// back, as it does before every paste.
/// </para>
/// <para>One object belongs to one paste of several cards, which uses it for one Ctrl+V after the other.</para>
/// </remarks>
public sealed class PasteSeries
{
    /// <summary>
    /// How long something else may be in front before the series ends: a switch Windows has not finished, or a window that
    /// flashes up while the target takes what it got.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(600);

    /// <summary>The window that was in front when the first Ctrl+V was sent; 0 before that.</summary>
    private nint window;

    /// <summary>
    /// When the series gave the keyboard back to its window, a <see cref="Stopwatch.GetTimestamp"/> value: the window's settle
    /// time counts from then. 0 when it never had to.
    /// </summary>
    internal long ActivatedAt { get; private set; }

    /// <summary>Waits until the series' window has the keyboard.</summary>
    /// <param name="target">The window the paste goes to; for the first Ctrl+V a popup of it counts as the window itself.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="false"/> when something else stayed in front.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    internal Task<bool> WaitForWindowAsync(nint target, CancellationToken cancellationToken) =>
        WaitForWindowAsync(
            GetForegroundWindow,
            front => IsWanted(front, target),
            IsOurs,
            () =>
            {
                ForegroundHelper.Activate(window == 0 ? target : window);
                ActivatedAt = Stopwatch.GetTimestamp();
            },
            Patience,
            cancellationToken);

    /// <summary>The rule of <see cref="WaitForWindowAsync(nint, CancellationToken)"/> over seams, so that a test needs no windows.</summary>
    /// <param name="foreground">The window in front, 0 for none.</param>
    /// <param name="isWanted">Whether that is the window the series goes to.</param>
    /// <param name="isOurs">Whether it is BetterClipboard's own.</param>
    /// <param name="giveBack">Brings the series' window to the front; called once at most, for a window that refuses is not fought for.</param>
    /// <param name="patience">How long something else may be in front.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>Whether the window has the keyboard.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    internal static async Task<bool> WaitForWindowAsync(
        Func<nint> foreground, Func<nint, bool> isWanted, Func<nint, bool> isOurs, Action giveBack, TimeSpan patience, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        bool gaveBack = false;
        while (true)
        {
            nint front = foreground();
            if (front != 0 && isWanted(front))
            {
                return true;
            }

            if (front != 0 && !gaveBack && isOurs(front))
            {
                gaveBack = true;
                giveBack();
                continue;
            }

            if (Stopwatch.GetElapsedTime(start) >= patience)
            {
                return false;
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
