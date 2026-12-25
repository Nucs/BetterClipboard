using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// The search waits for the typing to stop: the list follows the search box 0.4 s after the text's last change
/// (<see cref="SearchDelay.AfterTyping"/>, <see cref="FlyoutViewModel.ReloadAsync"/>), so it stays as it is while the user
/// types and changes once, to the results of what was typed (the owner's request, 2026-12-04: "The search bar should not
/// search instantly, instead wait 0.4s with no input to activate. each input resetting the 0.4s postpone. this way we can
/// type and search"; CLAUDE.md §2.76). This file keeps the keys right while the list does not show the box's text yet.
/// </summary>
/// <remarks>
/// <para>
/// <b>Up, Down, Page Up and Page Down wait for the search.</b> Pressed while a typed change waits or its search loads
/// (<see cref="FlyoutViewModel.IsSearchPending"/>), they used to move the selection through the old list, and the reload
/// that followed armed its own card again, undoing them: "type, Down, Enter" pasted the first match instead of the second
/// (rare while the search ran 120 ms after the last key, common at 0.4 s). Now the first such key cuts the wait short
/// (<see cref="FlyoutViewModel.SettleSearchAsync"/>, as Enter has since 2026-10-09), and the keys are kept in order
/// (<see cref="PendingSelectionMoves"/>) until the reload that shows their text's results replays them, right after it
/// armed its card (<see cref="ReplayMovesForSearch"/>, inside the <see cref="FlyoutViewModel.Reloaded"/> handler: an Enter
/// that awaits the same load pastes what they selected).
/// </para>
/// <para>
/// <b>What drops them:</b> the user typing on (they were pressed for another text); a change of tab, group or search toggle
/// (the new view's load arms its own card, as it always did over moves made before it); an Enter pressed before them (it
/// pastes the best match of what was typed, as it always has); the panel going away or opening again; and a search that
/// ends without showing their text <see cref="MoveSettleRounds"/> times (<see cref="PlayMovesAfterSearchAsync"/>). While
/// the arrow keys walk the groups column they move through it at once: the column does not follow the search.
/// </para>
/// <para>
/// <b>Esc and the box's × clear at once</b> (<see cref="FlyoutViewModel.ClearSearch"/>): they end the search, they do not
/// type, so the whole list comes back without the wait. Ctrl+1…9, Delete, Ctrl+P, F2, F3, Ctrl+T, the menu key and clicks
/// act on what is shown, as before: they name a card the user can see.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// How many loads one batch of moves waits through for its text's results before it is dropped. One is the rule: the
    /// search the first move started (or the one already searching that text) shows it. More only when a load that does not
    /// show it replaces that search first — a history change's reload of the same text, which shows it on the next round —
    /// or a search fails; a third round that still shows nothing ends the wait, so the keys never move the list long after.
    /// </summary>
    private const int MoveSettleRounds = 3;

    /// <summary>
    /// The arrow keys pressed while the list did not show the search box's text yet, until the reload that shows it replays
    /// them (<see cref="ReplayMovesForSearch"/>) or something drops them (the class remarks list what).
    /// </summary>
    private readonly PendingSelectionMoves movesForSearch = new();

    /// <summary>
    /// The × button of the search box's text box (<c>DeleteButton</c> in <c>SearchBoxTextBoxStyle</c>, App.xaml) once
    /// found and hooked (<see cref="HookSearchClearButton"/>); <see langword="null"/> before its template is applied.
    /// </summary>
    private Button? searchClearButton;

    /// <summary>
    /// Wires what the search's wait needs (constructor, once): a change of view drops the moves pressed for the old one, and
    /// the box's × clears at once.
    /// </summary>
    private void InitializeSearchDelay()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            // Another tab, group or search toggle: its load arms its own card, as it always did over moves made before it, so
            // moves meant for the old view's results must not act on the new one's. The text stays the same, so the batch
            // would otherwise be replayed by that load.
            if (e.PropertyName is nameof(FlyoutViewModel.Filter) or nameof(FlyoutViewModel.GroupSelection)
                or nameof(FlyoutViewModel.MatchCase) or nameof(FlyoutViewModel.WholeWord) or nameof(FlyoutViewModel.UseRegex)
                or nameof(FlyoutViewModel.FuzzyState))
            {
                movesForSearch.Clear();
            }
        };

        // The × belongs to the text box's template, which exists once the box loaded (looked for again at every load: a new
        // template would bring a new button), and surely once its text box has the keyboard, the only time the × shows.
        SearchBox.Loaded += (_, _) => HookSearchClearButton();
        SearchBox.GotFocus += (_, _) =>
        {
            if (searchClearButton is null)
            {
                HookSearchClearButton();
            }
        };
    }

    /// <summary>
    /// Up, Down, Page Up or Page Down while the list does not show the search box's text yet, or moves wait already: kept
    /// until the reload that shows the text's results, and — when it starts a new batch — the search is made to run now.
    /// </summary>
    /// <param name="move">The move the key asks for.</param>
    private void WaitForSearchBeforeMove(SelectionMove move)
    {
        // An Enter pressed before this key waits for the same search and pastes the best match of what was typed, as it always
        // has: replayed first, this move would change what it pastes. (A paste that runs without waiting for a search never
        // gets here: the list shows the box's text then.)
        if (enterPending)
        {
            return;
        }

        string text = ViewModel.SearchText;
        if (movesForSearch.Add(move, text))
        {
            _ = PlayMovesAfterSearchAsync(movesForSearch.Batch, text);
        }
    }

    /// <summary>
    /// Makes the search of <paramref name="text"/> run now (or awaits the load already searching it), whose reload replays the
    /// batch's moves; then drops whatever of the batch is left, so a later reload never moves the selection by surprise.
    /// </summary>
    /// <param name="batch">The batch's number (<see cref="PendingSelectionMoves.Batch"/> when it started).</param>
    /// <param name="text">The search text the batch was pressed for.</param>
    /// <returns>A task completing when the batch was replayed or dropped; it never throws.</returns>
    private async Task PlayMovesAfterSearchAsync(int batch, string text)
    {
        try
        {
            for (int round = 0; round < MoveSettleRounds; round++)
            {
                // The wait is cut short, or the load already searching this text is awaited (SearchDelay.Settle). Its reload
                // replays the moves (ReplayMovesForSearch) before this await returns.
                await ViewModel.SettleSearchAsync();

                // Replayed or dropped meanwhile, a newer batch took over, the user typed on, or the list shows the text: nothing
                // is left to wait for. Otherwise the load ended without showing this text (a history change's reload took its
                // place before it was in, or it failed): one more round.
                if (!movesForSearch.HasMoves || movesForSearch.Batch != batch || !string.Equals(ViewModel.SearchText, text, StringComparison.Ordinal))
                {
                    return;
                }

                if (!ViewModel.IsSearchPending)
                {
                    // The load told of its cards before these keys were pressed, and only its end was still to come: nothing will
                    // replay them any more. Keys that select for a tab whose load failed are dropped.
                    if (!ViewModel.ShowsAnotherView)
                    {
                        ReplayMovesForSearch();
                    }

                    return;
                }
            }
        }
        catch (Exception ex)
        {
            // SettleSearchAsync never throws (its loads log their own failures); a surprise must not fault a task nobody
            // observes, nor leave the moves waiting.
            AppLog.Error("Waiting for the search before moving the selection failed.", ex);
        }
        finally
        {
            movesForSearch.Drop(batch);
        }
    }

    /// <summary>
    /// After a reload armed its card (<see cref="FlyoutViewModel.Reloaded"/>): replays, in order, the moves pressed for the
    /// text this reload shows — from the card just armed, so "type, Down" selects the second match — and drops moves pressed
    /// for another text (the user typed on since).
    /// </summary>
    private void ReplayMovesForSearch()
    {
        if (!movesForSearch.HasMoves)
        {
            return;
        }

        if (ViewModel.ShownSearchText is not { } shown)
        {
            // Never the case inside a Reloaded handler (every load records its text first); dropped rather than guessed.
            movesForSearch.Clear();
            return;
        }

        foreach (var move in movesForSearch.TakeFor(shown))
        {
            MoveVerticalNow(move.Delta, move.IsRepeat, move.Cards);
        }
    }

    /// <summary>
    /// Finds the search box's × button and makes its click clear the search at once (<see cref="SearchClearButton_Click"/>);
    /// a button found before is let go first. Does nothing while the template is not applied yet.
    /// </summary>
    private void HookSearchClearButton()
    {
        if (FindNamedDescendant<Button>(SearchBox, "DeleteButton") is not { } button || ReferenceEquals(button, searchClearButton))
        {
            return;
        }

        if (searchClearButton is not null)
        {
            searchClearButton.Click -= SearchClearButton_Click;
        }

        searchClearButton = button;
        button.Click += SearchClearButton_Click;

        // A box behind a glass has a × of its own (ClipboardFlyout.SearchPlace.cs).
        FitSearchClearButton();
    }

    /// <summary>
    /// The search box's ×: the box empties its own text too, and that change alone would wait out
    /// <see cref="SearchDelay.AfterTyping"/>. Ending the search is no typing, so the whole list comes back at once
    /// (<see cref="FlyoutViewModel.ClearSearch"/>), whichever of the two handlers runs first.
    /// </summary>
    /// <param name="sender">The × button.</param>
    /// <param name="e">Unused.</param>
    private void SearchClearButton_Click(object sender, RoutedEventArgs e) => ViewModel.ClearSearch();

    /// <summary>Depth-first search of the visual tree for an element of a type and a name (a template part).</summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="root">Where to start.</param>
    /// <param name="name">The element's <see cref="FrameworkElement.Name"/>.</param>
    /// <returns>The first such descendant, or <see langword="null"/>.</returns>
    private static T? FindNamedDescendant<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            if (FindNamedDescendant<T>(child, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
