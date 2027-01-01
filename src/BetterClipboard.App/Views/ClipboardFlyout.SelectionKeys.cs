using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// The keys of the selected cards (CLAUDE.md §2.94), once for both ways a key reaches the panel: <see cref="Root_PreviewKeyDown"/>
/// with the keyboard in the search box, and <see cref="HandleKeyWithoutFocus"/> from the hook. Which key is theirs says
/// <see cref="CardSelectionKeys"/>; here it is done.
/// </summary>
/// <remarks>
/// Not here: Enter, because the paste looks for selected cards itself (<see cref="PasteBestMatchAsync"/>; only the repeats of an
/// Enter that pasted them are taken here), and Esc, which stands in both handlers among the other things it closes, in their order.
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// The key whose press the selected cards took last. Its repeats while it is held down are theirs as well, also when that
    /// press ended the selection; forgotten at the next press that is not theirs.
    /// </summary>
    private VirtualKey? selectionKeyHeld;

    /// <summary>
    /// Lets the selected cards take a key, before the panel gives it the meaning it has for the current card: Ctrl+Space, and
    /// while cards are selected Ctrl+C, Ctrl+P and Del.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="altOrWin">Whether Alt or the Windows key is held.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down.</param>
    /// <returns><see langword="true"/> when the key was theirs and nothing else may act on it.</returns>
    private bool TakeSelectionKey(VirtualKey key, bool ctrl, bool shift, bool altOrWin, bool isRepeat)
    {
        var text = SearchTextForKeys();
        var action = CardSelectionKeys.ActionFor(
            (int)key, ctrl, shift, altOrWin, isRepeat, repeatsTakenKey: selectionKeyHeld == key, selecting: !cardSelection.IsEmpty, groupsNavigation, text.Selected, text.AfterCaret);
        if (action == CardKeyAction.NotHandled)
        {
            // A repeat says nothing new about what is pressed; any other press ends what the last one was.
            selectionKeyHeld = isRepeat ? selectionKeyHeld : null;
            return false;
        }

        if (action == CardKeyAction.Swallow)
        {
            return true;
        }

        selectionKeyHeld = key;
        switch (action)
        {
            case CardKeyAction.Toggle:
                // A move of no rows, so that it waits for the search behind the arrow keys pressed before it.
                MoveVertical(0, isRepeat: false, MoveSelection.Toggle);
                break;
            case CardKeyAction.Copy:
                _ = PasteSelectedCardsAsync(plainText: false, paste: false);
                break;
            case CardKeyAction.Pin:
                _ = PinSelectedCardsAsync();
                break;
            case CardKeyAction.Delete:
                DeleteSelectedCards();
                break;
        }

        return true;
    }

    /// <summary>
    /// What Ctrl+C and Del would find in the search box, which has the keyboard while cards are selected: text the user marked, and
    /// text behind the caret that Del would erase.
    /// </summary>
    /// <returns>
    /// Whether text is selected, and whether the caret stands before some of it. Without the keyboard the panel draws the caret
    /// itself, always at the end, and Ctrl+A is the only way to select (ClipboardFlyout.SearchCaret.cs).
    /// </returns>
    private (bool Selected, bool AfterCaret) SearchTextForKeys() =>
        focusless ? (searchAllSelected, false)
        : SearchFocusTarget() is TextBox box ? (box.SelectionLength > 0, box.SelectionStart + box.SelectionLength < box.Text.Length)
        : (false, false);
}
