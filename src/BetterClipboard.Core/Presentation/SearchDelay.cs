namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What a key that needs the search's results does first (<see cref="SearchDelay.Settle"/>): Enter before it pastes, and
/// Up, Down, Page Up and Page Down before they move the selection (CLAUDE.md §2.76).
/// </summary>
public enum SearchSettle
{
    /// <summary>
    /// Await the latest load and act once it is in. Either the list shows the search box's text already — a load that runs
    /// anyway (a tab switch, a history change) finishes first — or the latest load is searching that very text right now.
    /// No second search starts: one started here would cancel the running one and query the store again for nothing.
    /// </summary>
    AwaitLatestLoad,

    /// <summary>
    /// Search now: the text still waits out <see cref="SearchDelay.AfterTyping"/> (the wait is cut short, the key would
    /// otherwise wait up to 0.4 s for nothing), or nothing searched it yet (the latest load searched an older text, or failed
    /// without showing anything).
    /// </summary>
    SearchNow,
}

/// <summary>
/// When the panel's search runs: 0.4 s after the last change of the search text, every change starting the wait again —
/// and what a key that needs the results does while the wait or the search is under way (CLAUDE.md §2.76). The owner's
/// request, 2026-12-04: "The search bar should not search instantly, instead wait 0.4s with no input to activate. each
/// input resetting the 0.4s postpone. this way we can type and search"; asked, they chose the panel and Settings both.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who waits:</b> a change typed into the search box (a character, Backspace, Ctrl+Backspace, a paste into the box, Delete
/// after Ctrl+A). Commands that empty the box — Esc, the box's × button — do not wait: they are no typing, and the whole list
/// comes back at once, as a search toggle re-runs the search at once.
/// </para>
/// <para>
/// <b>Keys that need the results:</b> Enter pastes the best match of what was typed, so it cuts the wait short and pastes
/// once the list is in (since 2026-10-09). Up, Down, Page Up and Page Down do the same since 2026-12-04: pressed during the
/// wait, they used to move the selection through the old list, and the reload that followed armed its first match again,
/// undoing them (rare at 120 ms, common at 400 ms: "type, Down, Enter" pasted the first match instead of the second).
/// Ctrl+1…9, the menu key, Delete, Ctrl+P, F2, F3, Ctrl+T and clicks act on what is shown, as before.
/// </para>
/// <para>
/// Pure, so the rules are unit-tested; <c>FlyoutViewModel</c> keeps the state they read, and <c>ClipboardFlyout.SearchDelay.cs</c>
/// queues the moves (<see cref="PendingSelectionMoves"/>).
/// </para>
/// </remarks>
public static class SearchDelay
{
    /// <summary>
    /// How long the search text must stay unchanged before it is searched: 400 ms. Every change starts the wait again, so the
    /// list stays as it is while the user types and changes once, to the results of what they typed. Settings' search box
    /// waits as long before it filters the page.
    /// </summary>
    /// <remarks>
    /// It was 120 ms from 2026-09-25 to 2026-12-04: a pause between two keys of an ordinary typist outlasts that, so the list
    /// reloaded between most keystrokes (each reload arms its first card again and redraws the cards). The cost of the longer
    /// wait: results come 0.28 s later after the last key; Enter and the arrow keys do not pay it (they cut the wait short).
    /// </remarks>
    public static readonly TimeSpan AfterTyping = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Whether the list does not show the results of the search box's text yet: a typed change waits out
    /// <see cref="AfterTyping"/>, or the text was not searched yet (its load runs, or failed).
    /// </summary>
    /// <param name="waitingForTyping">Whether the latest load still waits out <see cref="AfterTyping"/>.</param>
    /// <param name="shownText">
    /// The search text whose results the list shows — or whose search problem it shows (an invalid or too slow regular
    /// expression) — or <see langword="null"/> before the first load.
    /// </param>
    /// <param name="currentText">The search box's text.</param>
    /// <returns>
    /// <see langword="true"/> while a typed change waits, or while <paramref name="shownText"/> differs from
    /// <paramref name="currentText"/> (ordinal: the search box's text as typed); <see langword="false"/> once the list shows
    /// <paramref name="currentText"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="currentText"/> is <see langword="null"/>.</exception>
    public static bool IsPending(bool waitingForTyping, string? shownText, string currentText)
    {
        ArgumentNullException.ThrowIfNull(currentText);
        return waitingForTyping || !string.Equals(shownText, currentText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Decides how a key that needs the search's results gets them: by awaiting the latest load, or by searching now.
    /// </summary>
    /// <param name="waitingForTyping">Whether the latest load still waits out <see cref="AfterTyping"/>.</param>
    /// <param name="shownText">The search text whose results (or search problem) the list shows; <see langword="null"/> before the first load.</param>
    /// <param name="searchingText">
    /// The search text the latest load searches, set once its wait is over (at once for a load that does not wait) and kept
    /// after it finished; <see langword="null"/> while it waits, or before it got that far.
    /// </param>
    /// <param name="latestLoadRunning">Whether the latest load has not finished yet.</param>
    /// <param name="currentText">The search box's text.</param>
    /// <returns>
    /// <see cref="SearchSettle.SearchNow"/> while a typed change waits; <see cref="SearchSettle.AwaitLatestLoad"/> when the
    /// list shows <paramref name="currentText"/> already, or the running latest load searches it; otherwise
    /// <see cref="SearchSettle.SearchNow"/> (a finished load that did not show it failed: searching again is what Enter has
    /// always done then).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="currentText"/> is <see langword="null"/>.</exception>
    public static SearchSettle Settle(bool waitingForTyping, string? shownText, string? searchingText, bool latestLoadRunning, string currentText)
    {
        ArgumentNullException.ThrowIfNull(currentText);

        // The wait is cut short: the key wants the results now, and nothing searches the text yet.
        if (waitingForTyping)
        {
            return SearchSettle.SearchNow;
        }

        // Shown already: whatever the latest load is (a tab switch keeps the text), its end is when the list is final.
        if (string.Equals(shownText, currentText, StringComparison.Ordinal))
        {
            return SearchSettle.AwaitLatestLoad;
        }

        // Being searched right now: a second search would cancel this one and query the store again for the same text.
        return latestLoadRunning && string.Equals(searchingText, currentText, StringComparison.Ordinal)
            ? SearchSettle.AwaitLatestLoad
            : SearchSettle.SearchNow;
    }
}
