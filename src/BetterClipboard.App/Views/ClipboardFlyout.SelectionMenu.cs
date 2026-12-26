using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace BetterClipboard.App.Views;

/// <summary>
/// The menu of several selected cards, and the item that selects a card in its own menu (CLAUDE.md §2.94): the way in by touch,
/// by pen and with the Menu key, where no Ctrl is at hand.
/// </summary>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// The menu for all selected cards, opened on any of them. Only what has a meaning for several: what opens, shows, runs or
    /// edits one thing is in the menu of a card that is not selected.
    /// </summary>
    /// <param name="target">Placement target.</param>
    /// <param name="position">Position relative to <paramref name="target"/>.</param>
    /// <returns>The menu, already opening.</returns>
    private MenuFlyout ShowSelectionMenu(FrameworkElement target, global::Windows.Foundation.Point position)
    {
        bool pinned = AllPinned(SelectedCards);
        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem(UiText.Translate("Paste"), "\uE77F", "Enter", () => _ = PasteSelectedCardsAsync(plainText: false)));
        menu.Items.Add(MenuItem(UiText.Translate("Paste as text"), "\uE8D2", "Shift+Enter", () => _ = PasteSelectedCardsAsync(plainText: true)));
        menu.Items.Add(MenuItem(UiText.Translate("Copy only"), "\uE8C8", "Ctrl+C", () => _ = PasteSelectedCardsAsync(plainText: false, paste: false)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(pinned ? UiText.Translate("Unpin") : UiText.Translate("Pin"), pinned ? "\uE77A" : "\uE718", "Ctrl+P", () => _ = PinSelectedCardsAsync()));
        menu.Items.Add(BuildGroupsSubMenu(SelectedCards));
        menu.Items.Add(new MenuFlyoutSeparator());

        // Queued like a card menu's follow-ups: the question opens after this menu has closed.
        menu.Items.Add(MenuItem(UiText.Translate("Delete"), "\uE74D", "Del", () => DispatcherQueue.TryEnqueueGuarded(DeleteSelectedCards)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem(UiText.Translate("Clear selection"), "\uE8E6", "Esc", () =>
        {
            GiveUpSelection();
            LeaveKeysAgain();
        }));
        menu.Opened += Popup_Opened;
        menu.Closed += Popup_Closed;
        menu.ShowAt(target, new FlyoutShowOptions { Position = position });
        return menu;
    }

    /// <summary>
    /// The "Groups" submenu of several cards: one toggle per group, checked when all of them are in it. Checking adds those that
    /// are missing, unchecking takes all of them out.
    /// </summary>
    /// <param name="cards">The cards, as they are when the menu opens.</param>
    /// <returns>The submenu.</returns>
    private MenuFlyoutSubItem BuildGroupsSubMenu(IReadOnlyList<ChosenCard> cards)
    {
        var submenu = new MenuFlyoutSubItem { Text = UiText.Translate("Groups"), Icon = new FontIcon { Glyph = "\uE8EC" } };
        if (ViewModel.Groups.Count == 0)
        {
            submenu.Items.Add(new MenuFlyoutItem { Text = UiText.Translate("No groups yet: open the groups column (Ctrl+G) and press +"), IsEnabled = false });
            return submenu;
        }

        foreach (var group in ViewModel.Groups)
        {
            var toggle = new ToggleMenuFlyoutItem
            {
                Text = group.Name,
                IsChecked = cards.All(card => card.IsStored && card.Entry.GroupIds.Contains(group.Id)),
                Icon = new FontIcon { Glyph = group.Glyph },
            };

            // IsChecked has already flipped when Click arrives: it is the requested state (as in a card's own submenu).
            toggle.Click += (_, _) => _ = toggle.IsChecked ? AddCardsToGroupAsync(cards, group) : RemoveCardsFromGroupAsync(cards, group);
            submenu.Items.Add(toggle);
        }

        return submenu;
    }

    /// <summary>
    /// Adds <em>Select</em> to a card's own menu, or <em>Deselect</em> when the card is selected. Not to a viewer's menu: it stands
    /// over the list, where nobody sees what they select.
    /// </summary>
    /// <param name="menu">The card menu.</param>
    /// <param name="item">The card.</param>
    /// <param name="leading">The items a viewer puts first, or <see langword="null"/> for the menu of a card in the list.</param>
    private void AddSelectItem(MenuFlyout menu, ClipItemViewModel item, IReadOnlyList<MenuFlyoutItemBase>? leading = null)
    {
        if (leading is null)
        {
            menu.Items.Add(MenuItem(cardSelection.Contains(item.Key) ? UiText.Translate("Deselect") : UiText.Translate("Select"), "\uE762", "Ctrl+Space", () =>
            {
                SelectByUser(cardSelection.Toggle(item.Chosen));
                LeaveKeysAgain();
            }));
            menu.Opening += (_, _) => HideKeysOfOtherCards(menu, item);
        }
    }

    /// <summary>The keys that act on the selected cards, as a card's menu writes them.</summary>
    private static readonly HashSet<string> KeysOfTheSelection = ["Enter", "Shift+Enter", "Ctrl+Enter", "Ctrl+Shift+Enter", "Ctrl+P", "Del"];

    /// <summary>
    /// Takes the names of keys out of the menu of a card that is not selected while others are: pressed, those keys would paste, pin or
    /// delete the selected cards, not this one.
    /// </summary>
    /// <param name="menu">The card's menu, about to open with all its items.</param>
    /// <param name="item">The card.</param>
    private void HideKeysOfOtherCards(MenuFlyout menu, ClipItemViewModel item)
    {
        if (cardSelection.IsEmpty || cardSelection.Contains(item.Key))
        {
            return;
        }

        foreach (var entry in menu.Items.OfType<MenuFlyoutItem>().Where(entry => KeysOfTheSelection.Contains(entry.KeyboardAcceleratorTextOverride)))
        {
            entry.KeyboardAcceleratorTextOverride = string.Empty;
        }
    }
}
