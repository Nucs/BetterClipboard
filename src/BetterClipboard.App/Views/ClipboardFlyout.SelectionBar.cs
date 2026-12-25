using BetterClipboard.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Foundation;
using Windows.System;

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
        if (!cardSelection.IsEmpty)
        {
            barMessage = null;
        }

        CountSelection();
        ApplyBottomBar();
    }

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
    private void PasteSelectedButton_Click(object sender, RoutedEventArgs e) => _ = PasteSelectedCardsAsync(plainText: IsKeyDown(VirtualKey.Shift));

    /// <summary><em>Copy</em>: all selected cards to the clipboard, without pasting; with Shift as text.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void CopySelectedButton_Click(object sender, RoutedEventArgs e) => _ = PasteSelectedCardsAsync(plainText: IsKeyDown(VirtualKey.Shift), paste: false);

    /// <summary>The bar's ×: selects nothing any more, as Esc does.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="e">Click data.</param>
    private void ClearSelectionButton_Click(object sender, RoutedEventArgs e) => GiveUpSelection();
}
