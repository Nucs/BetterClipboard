namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Keeps a key behind the click that was made before it (CLAUDE.md §2.94), for a panel that leaves the keyboard with the app.
/// </summary>
/// <remarks>
/// Its keys come from a hook and its clicks from WinUI, and a busy panel gets to the keys first: of three pictures chosen with
/// Ctrl+click and pasted with Enter, the last one was missing without a word (8 of 8 with the panel's thread held for a quarter of a
/// second, QA of 2026-12-25). The hook sees both in the order in which they were made, so a key knows of the click before it.
/// </remarks>
public static class KeyAfterClick
{
    /// <summary>
    /// How far the two moments of one click may lie apart, in microseconds: the hook's, and the one WinUI gives its event. Nobody
    /// lets go of a button twice within it.
    /// </summary>
    private const long SameClick = 40_000;

    /// <summary>
    /// How long a key waits at most. A click may never be told of (one that ended a drag, one on a window over the panel), and the
    /// key must not seem lost.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(250);

    /// <summary>Whether a key waits because the panel has not dealt with the click before it.</summary>
    /// <param name="clickAt">When the button came up over the panel last before the key, on the clock of <see cref="ClickKeyChanges.Now"/>; 0 for never.</param>
    /// <param name="doneAt">When the button of the last click the panel has dealt with came up, on the same clock; 0 for none.</param>
    /// <param name="waited">How long the key has waited already.</param>
    /// <returns><see langword="true"/> to look again soon.</returns>
    public static bool Waits(long clickAt, long doneAt, TimeSpan waited) => clickAt - doneAt > SameClick && waited < Patience;
}
