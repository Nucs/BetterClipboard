using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace BetterClipboard.App.Views;

/// <summary>
/// Deleting, pinning and grouping several cards at once (CLAUDE.md §2.94). Each does for every card what it does for that card
/// alone: a stored one is changed in the history, a live one (a file opened in Everything, a command, a prompt) is hidden, or kept
/// in the history first.
/// </summary>
/// <remarks>
/// Stored cards are changed in one step of the history (<c>ClipHistoryService.DeleteEachAsync</c>, <c>SetPinnedEachAsync</c>): one
/// by one, every card would wait for the drive on its own, and a new copy behind all of them.
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// Del with cards selected, and the menu's <em>Delete</em>: the one card the user sees goes at once, as it always did; several,
    /// and one the list does not show, ask first (<see cref="CardSelection.AsksBeforeDeleting"/>).
    /// </summary>
    private void DeleteSelectedCards()
    {
        var cards = SelectedCards;
        int notShown = cardSelection.CountOutside(ViewModel.Items.Select(item => item.Key));
        if (CardSelection.AsksBeforeDeleting(cards.Count, notShown))
        {
            AskBeforeDeleting(cards, notShown);
        }
        else if (cards.Count == 1)
        {
            DeleteCards(cards);
        }
    }

    /// <summary>
    /// The question before selected cards are deleted: how many, and what is easy to miss about them (<see cref="SeveralCardsText.DeleteNotes"/>).
    /// It opens over the bar that counts them, with the keyboard on its one button; Esc or a click beside it keeps the cards and their
    /// selection.
    /// </summary>
    /// <param name="cards">The cards. These are deleted then, also when the history changes the selection meanwhile.</param>
    /// <param name="notShown">How many of them the list does not show.</param>
    private void AskBeforeDeleting(IReadOnlyList<ChosenCard> cards, int notShown)
    {
        var delete = new Button
        {
            Content = UiText.Translate("Delete"),
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)Application.Current.Resources["DangerButtonStyle"],
        };
        var panel = new StackPanel { MaxWidth = 280, Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = UiText.Plural(cards.Count, $"Delete {cards.Count:N0} item?", $"Delete {cards.Count:N0} items?"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
        });
        var notes = new StackPanel { Spacing = 4 };
        foreach (string note in SeveralCardsText.DeleteNotes(cards.Count, notShown, cards.Count(card => card.IsPinned)))
        {
            notes.Children.Add(new TextBlock { Text = note, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
        }

        // Without a note there is no panel for them either: empty, it would still take the space between two children.
        if (notes.Children.Count > 0)
        {
            panel.Children.Add(notes);
        }

        panel.Children.Add(delete);
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Top };
        delete.Click += (_, _) =>
        {
            flyout.Hide();
            DeleteCards(cards);
        };
        flyout.Opened += (s, e) =>
        {
            // Answered with a key: a panel shown without the keyboard takes it now (ClipboardFlyout.Focusless.cs).
            Popup_Opened(s, e);
            TakeKeyboard("the question before several cards are deleted");
            delete.Focus(FocusState.Programmatic);
        };
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(SelectionBar);
    }

    /// <summary>
    /// Deletes cards, shown or not, as <see cref="DeleteItem"/> deletes one: the current card moves to the nearest one that
    /// stays, and the cards leave the selection.
    /// </summary>
    /// <param name="cards">The cards.</param>
    private void DeleteCards(IReadOnlyList<ChosenCard> cards)
    {
        var leaving = cards.Select(card => card.Key).ToHashSet();
        int current = ItemsList.SelectedIndex;
        int next = PanelNavigation.NearestRowThatStays(current, ViewModel.Items.Count, row => leaving.Contains(ViewModel.Items[row].Key));
        if (next >= 0 && next != current)
        {
            var gone = ViewModel.Items[current];
            var held = HeldNow();
            SelectIndex(next);
            HoldNeighborOf(held, gone);
        }

        // All at once, before the history says so card by card: each of its changes would number the cards that are left anew.
        SelectByUser(cardSelection.Without(leaving));

        // Nothing announces that a live card is gone (DeleteItem), so its row is taken out here. A list of its own: the rows change.
        foreach (var row in ViewModel.Items.Where(row => !row.Chosen.IsStored && leaving.Contains(row.Key)).ToList())
        {
            ViewModel.RemoveItem(row);
        }

        var stored = new List<long>(cards.Count);
        foreach (var card in cards)
        {
            if (DeleteApartFromHistory(card))
            {
                stored.Add(card.Entry.Id);
            }
        }

        _ = DeleteEntriesAsync(stored);
    }

    /// <summary>Deletes entries of the history in one step.</summary>
    /// <param name="ids">The entries' ids; none is fine.</param>
    /// <returns>A task completing when deleted; a failure is logged, and the cards then stay in the list.</returns>
    private async Task DeleteEntriesAsync(IReadOnlyList<long> ids)
    {
        try
        {
            if (ids.Count > 0)
            {
                AppLog.Info($"Deleted {await controller.History.DeleteEachAsync(ids)} of {ids.Count} selected entries.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Deleting {ids.Count} selected entries failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Whether every one of these cards is pinned, so that Ctrl+P and the menu take the pins away; otherwise they pin the rest.
    /// </summary>
    /// <param name="cards">The cards; a live card is never pinned.</param>
    /// <returns><see langword="true"/> when nothing is left to pin.</returns>
    private static bool AllPinned(IReadOnlyList<ChosenCard> cards) => cards.All(card => card.IsPinned);

    /// <summary>
    /// Pins the selected cards, or unpins them when all of them are pinned. They stay selected: pinning is a use of the panel, not
    /// of the cards, and a paste may follow.
    /// </summary>
    /// <returns>A task completing when stored; failures are logged, never thrown.</returns>
    private async Task PinSelectedCardsAsync()
    {
        var cards = SelectedCards;
        bool pin = !AllPinned(cards);
        try
        {
            var stored = new List<long>(cards.Count);

            // In this order those that are stored only now keep the one they have in their tab.
            foreach (var card in cards.OldestFirst(card => card))
            {
                if (!card.IsStored)
                {
                    // Only ever here to pin: with a live card among them, not all are pinned.
                    await KeepCardAsync(card, pin: true);
                }
                else if (card.Entry.IsPinned != pin)
                {
                    // Those that are pinned already keep the time of their pin.
                    stored.Add(card.Entry.Id);
                }
            }

            if (stored.Count > 0)
            {
                await controller.History.SetPinnedEachAsync(stored, pin);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Pinning {cards.Count} selected cards failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Adds cards to a group in one step. One that is not stored is kept in the history first, and left out when it cannot be
    /// (paused, an ignored app, forgotten forever), as when it is added alone.
    /// </summary>
    /// <param name="cards">The cards.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored; failures are logged, never thrown.</returns>
    private async Task AddCardsToGroupAsync(IReadOnlyList<ChosenCard> cards, ClipGroup group)
    {
        try
        {
            var ids = new List<long>(cards.Count);

            // As above: a card that is stored on its way into the group goes to the top of its tab.
            foreach (var card in cards.OldestFirst(card => card))
            {
                if ((card.IsStored ? card.Entry : await KeepCardAsync(card, pin: false)) is { } entry)
                {
                    ids.Add(entry.Id);
                }
            }

            if (ids.Count > 0)
            {
                await AddToGroupAsync(ids, group);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Adding {cards.Count} selected cards to group {group.Id} failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>Takes cards out of a group, one after the other, as each leaves it alone (its retention clock may start then).</summary>
    /// <param name="cards">The cards; those that are not in the group are left alone.</param>
    /// <param name="group">The group.</param>
    /// <returns>A task completing when stored; a failure is logged, and the rest still run.</returns>
    private async Task RemoveCardsFromGroupAsync(IReadOnlyList<ChosenCard> cards, ClipGroup group)
    {
        foreach (var card in cards.Where(card => card.IsStored && card.Entry.GroupIds.Contains(group.Id)))
        {
            try
            {
                await controller.History.RemoveFromGroupAsync(card.Entry.Id, group.Id);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Removing entry {card.Entry.Id} from group {group.Id} failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Keeps a live card in the history, for a pin or a group. Selected, the entry takes its place with its number at once: the
    /// tab may not be the one shown, and what is done next must find a stored card (Ctrl+P again takes the pin away).
    /// </summary>
    /// <param name="card">A card that is not stored.</param>
    /// <param name="pin">Pin the entry.</param>
    /// <returns>The entry, or <see langword="null"/> when it was not kept (paused, ignored, forgotten, failed: logged by the controller).</returns>
    private async Task<ClipEntry?> KeepCardAsync(ChosenCard card, bool pin)
    {
        var kept = card.Pick is { } pick ? await controller.KeepPickAsync(pick, pin)
            : card.Command is { } command ? await controller.KeepCommandAsync(command, pin)
            : card.Prompt is { } prompt ? await controller.KeepPromptAsync(prompt, pin)
            : null;
        if (kept is not null)
        {
            SetCardSelection(cardSelection.Replace(card.Key, new ChosenCard(kept)));
        }

        return kept;
    }
}
