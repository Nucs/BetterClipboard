using BetterClipboard.Core.Localization;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;

namespace BetterClipboard.App.Views;

/// <summary>
/// The bar of the selected cards (CLAUDE.md §2.94): how many there are, how many of them the list does not show, <em>Paste</em>,
/// <em>Copy</em> and ×, in place of the bottom bar's key hints and count for as long as cards are selected, also while Settings
/// hides that bar. And what a screen reader hears of a change.
/// </summary>
/// <remarks>
/// <para>
/// <b>Its buttons take no keyboard</b>, like all of the panel's (ClipboardFlyout.SearchFocus.cs): the user goes on typing a search
/// or pressing arrow keys after a click on one.
/// </para>
/// <para>
/// <b>Narrow panels.</b> The words of the two buttons give way to their glyphs as soon as the count and the words do not fit side
/// by side: the count is what the user looks for, and the longest language decides, not a width written down here.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>Tells the announcements of the selection from others, so that of a burst of them only the last is read out.</summary>
    private const string SelectionAnnouncement = "BetterClipboard.SelectedCards";

    /// <summary>Whether <see cref="CountSelection"/> is queued: a load changes the list row by row, and the count is wanted once.</summary>
    private bool selectionCountQueued;

    /// <summary>
    /// Wires what the bar follows (constructor, once): the panel's width, and which cards the list shows, by which a selected card
    /// counts as shown or not.
    /// </summary>
    private void InitializeSelectionBar()
    {
        BottomBar.SizeChanged += (_, _) => FitSelectionBar();
        ViewModel.Items.CollectionChanged += (_, _) =>
        {
            if (!cardSelection.IsEmpty && !selectionCountQueued)
            {
                selectionCountQueued = DispatcherQueue.TryEnqueueGuarded(() =>
                {
                    selectionCountQueued = false;
                    CountSelection();
                });
            }
        };
    }

    /// <summary>
    /// Puts the selection's bar in the place of the hints and the count, or gives them their place back (part of
    /// <see cref="ApplyBottomBar"/>). A message in the bar (<see cref="ShowInBar"/>) shows over either.
    /// </summary>
    private void PutSelectionInBar()
    {
        bool selecting = !cardSelection.IsEmpty && barMessage is null;
        SelectionBar.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        BarHint.Visibility = BarStatus.Visibility = selecting ? Visibility.Collapsed : Visibility.Visible;
        FitSelectionBar();
    }

    /// <summary>
    /// The selection changed: the bar comes, goes, or counts anew. A message it carried has been read by now: the user did
    /// something since.
    /// </summary>
    private void ShowSelectionInBar()
    {
        if (!cardSelection.IsEmpty && (barMessage ?? pasteMessage?.Message) is not null)
        {
            // What the last paste had to say, too: it would come back once these cards are pasted, and seem to be about them. So the
            // place behind the selection's bar gets the list's own words back.
            barMessage = null;
            pasteMessage = null;
            _ = ViewModel.UpdateStatusAsync();
        }

        CountSelection();
        ApplyBottomBar();
    }

    /// <summary>
    /// Where the mouse stood when the bar came up under it (<see cref="KeepBarOutOfClick"/>); <see langword="null"/> while the bar takes
    /// clicks.
    /// </summary>
    private ScreenPoint? barCameUnder;

    /// <summary>
    /// The bar has come up in a panel whose bottom bar is hidden (part of <see cref="ApplyBottomBar"/>), where the last cards of the
    /// list stood until now, for a card the user has just clicked. That card comes back into view above it, and the bar takes no
    /// click before the mouse has moved: the same click again, to take the card out, hit <em>Paste</em> (4 of 6 in the QA of
    /// 2026-12-25).
    /// </summary>
    private void KeepBarOutOfClick()
    {
        if (cardSelection.IsEmpty || pressWithKeys is not { IsMouse: true } || ScreenPointer.Cursor() is not { } at)
        {
            return;
        }

        barCameUnder = at;
        BottomBar.IsHitTestVisible = false;

        // Once the list has its new height, and the click is dealt with: the clicked card is the current one then.
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            if (!cardSelection.IsEmpty && Selected is { } card)
            {
                ItemsList.ScrollIntoView(card);
            }
        });
    }

    /// <summary>The mouse has moved, or the bar is gone: a bar that came up under the mouse takes clicks again.</summary>
    /// <param name="anyway">Whether it does wherever the mouse is; otherwise only once it has really left its place, for WinUI also raises moves at a still mouse.</param>
    private void LetBarTakeClicks(bool anyway = false)
    {
        if (barCameUnder is { } spot
            && (anyway || ScreenPointer.Cursor() is not { } at || Math.Abs(at.X - spot.X) + Math.Abs(at.Y - spot.Y) > BarMoveThresholdPx))
        {
            barCameUnder = null;
            BottomBar.IsHitTestVisible = true;
        }
    }

    /// <summary>How far the mouse goes, in pixels, before a bar that came up under it takes its clicks: a clicking hand is not quite still.</summary>
    private const int BarMoveThresholdPx = 4;

    /// <summary>
    /// Counts the selected cards for the bar, and those among them that the list does not show: whatever is done with all of them
    /// is done with these too.
    /// </summary>
    private void CountSelection()
    {
        if (cardSelection.IsEmpty)
        {
            return;
        }

        int notShown = cardSelection.CountOutside(ViewModel.Items.Select(item => item.Key));
        string count = UiText.Format($"{cardSelection.Count:N0} selected");
        SelectionCount.Text = notShown == 0 ? count : UiText.JoinLine(" · ", [count, UiText.Format($"{notShown:N0} not shown")]);
        FitSelectionBar();
    }

    /// <summary>
    /// Shows the buttons' words while the whole bar fits the panel with them, else their glyphs. Called for everything that makes
    /// the bar longer or the panel narrower, and when the bar comes: hidden, it measures nothing and would seem to fit anywhere.
    /// </summary>
    private void FitSelectionBar()
    {
        double room = BottomBar.ActualWidth;
        if (SelectionBar.Visibility == Visibility.Collapsed || room <= 0)
        {
            return;
        }

        ShowWords(true);
        SelectionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (SelectionBar.DesiredSize.Width > room)
        {
            ShowWords(false);
        }

        // Measured without a limit just now, the count would be laid out at its full length and never cut off.
        SelectionBar.InvalidateMeasure();

        void ShowWords(bool words)
        {
            PasteSelectedWord.Visibility = CopySelectedWord.Visibility = words ? Visibility.Visible : Visibility.Collapsed;
            PasteSelectedGlyph.Visibility = CopySelectedGlyph.Visibility = words ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>
    /// Says a change of the selection the user made, for screen readers: the keyboard focus stays in the search box, so nothing
    /// else tells them. Costs next to nothing while none listens.
    /// </summary>
    private void AnnounceSelection()
    {
        // The list's, which is there whatever the bar does.
        var peer = FrameworkElementAutomationPeer.FromElement(ItemsList) ?? FrameworkElementAutomationPeer.CreatePeerForElement(ItemsList);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, cardSelection.IsEmpty ? UiText.Translate("Nothing selected") : SelectionCount.Text, SelectionAnnouncement);
    }

    /// <summary><em>Paste</em>: all selected cards, as Enter does; with Shift as text, as Shift+Enter does.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void PasteSelectedButton_Click(object sender, RoutedEventArgs e) => _ = PasteSelectedCardsAsync(plainText: KeysOfClick().Shift);

    /// <summary><em>Copy</em>: all selected cards to the clipboard, without pasting; with Shift as text.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void CopySelectedButton_Click(object sender, RoutedEventArgs e) => _ = PasteSelectedCardsAsync(plainText: KeysOfClick().Shift, paste: false);

    /// <summary>
    /// The bar's ×: selects nothing any more, as Esc does. A pinned panel's keys go back to the app (<see cref="LeaveKeysAgain"/>),
    /// which Esc, pressed in the panel, leaves where they are.
    /// </summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void ClearSelectionButton_Click(object sender, RoutedEventArgs e)
    {
        GiveUpSelection();
        LeaveKeysAgain();
    }
}
