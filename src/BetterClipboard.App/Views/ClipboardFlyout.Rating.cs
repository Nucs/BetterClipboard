using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Views;

/// <summary>
/// The rating banner at the top of the panel (CLAUDE.md §2.75): the Microsoft Store edition asks once 100 pastes were
/// counted over at least two weeks (<see cref="RatingPrompt"/>, counted by <c>AppController.Rating.cs</c>). "Rate it" opens
/// Windows' own Store rating dialog over the panel; "Another time" asks again after 100 more pastes; "Nah, let's not"
/// never again.
/// </summary>
/// <remarks>
/// <para>
/// <b>Shown or hidden only while the panel is off the screen</b> (<see cref="ApplyRatingBanner"/>, from
/// <see cref="PrepareForNextSummon"/> and from <see cref="ShowAt"/> before the panel is presented): a banner that appeared
/// in a panel on screen — a pinned one, while the user clicks item after item — would push every card down by its height
/// under the mouse. Only the user's own answer takes it away while the panel shows, and the list stays where it stood
/// (<see cref="CollapseRatingBannerOnScreen"/>).
/// </para>
/// <para>
/// It sits in the header grid's second row (<c>ClipboardFlyout.xaml</c>), so the panel's own rows keep their numbers; the
/// list positions it computes while concealed (<see cref="ResetListPosition"/>) already know the banner's height.
/// </para>
/// <para>
/// <b>Windows' dialog is modal to the panel's window</b> (<see cref="RateItButton_Click"/>): the panel takes the keyboard and
/// stays on screen, as it is, while the dialog shows (<see cref="ratingDialogOpen"/>, <see cref="OnActivated"/>), and looks
/// who is in front once it closed.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// Whether Windows' Microsoft Store rating dialog, opened by "Rate it", is open over the panel. Meanwhile a deactivation
    /// of the panel (the dialog took the keyboard) changes nothing: concealing the panel would close the dialog
    /// (<see cref="RateItButton_Click"/>'s remarks). UI thread only.
    /// </summary>
    private bool ratingDialogOpen;

    /// <summary>
    /// Shows the rating banner when the controller says it is due (<see cref="AppController.IsRatingPromptDue"/>: only the
    /// Store edition, and only once its counts are reached), hides it otherwise. Does nothing while the panel is on screen
    /// (see the class remarks). Cheap and idempotent.
    /// </summary>
    private void ApplyRatingBanner()
    {
        if (IsOpen)
        {
            return;
        }

        var wanted = controller.IsRatingPromptDue ? Visibility.Visible : Visibility.Collapsed;
        if (RatingBanner.Visibility != wanted)
        {
            RatingBanner.Visibility = wanted;
        }
    }

    /// <summary>
    /// Tells the controller that the panel is on screen with the banner, for its log line (once a session). Called right
    /// after the panel was presented.
    /// </summary>
    private void NoteRatingBannerOnScreen()
    {
        if (RatingBanner.Visibility == Visibility.Visible)
        {
            controller.NoteRatingPromptShown();
        }
    }

    /// <summary>
    /// "Rate it": the banner goes, the answer is recorded (the question does not come back), and Windows' Microsoft Store
    /// rating dialog opens over the panel. When Windows cannot show it, the panel goes away and the app's review page opens
    /// in the Microsoft Store app instead.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    /// <remarks>
    /// <para>
    /// <b>The panel stays on screen, as it is, while the dialog shows.</b> Watched in a test desktop (2026-12-02): Windows
    /// puts an empty modal proxy window (Explorer's <c>ProxyModalWindow</c>) under the window it is handed
    /// (<see cref="AppController.ShowStoreRatingDialogAsync"/>), owned by it, then shows the dialog in a frame of its own
    /// (an <c>ApplicationFrameWindow</c>, always on top, owned by nothing) centered over the panel. Put away before the
    /// call (the first version), the panel cloaked the proxy with it, and Windows answered "canceled" within one to three
    /// seconds with nothing on screen; put away when the frame took the keyboard (the panel's usual answer to a
    /// deactivation), it closed the dialog 0.2 s after it appeared, "aborted". So the panel takes the keyboard first when it
    /// shows without it (<see cref="TakeKeyboardBeforeLaunchAsync"/>: the click is input this process received, which lets
    /// it come to the front, and Windows' dialog after it), and a deactivation changes nothing while the dialog shows.
    /// </para>
    /// <para>
    /// When the dialog closed, the panel stays as it is if it is in front again, for the user to go on, as after the other
    /// two answers; if the user went to another window meanwhile, it goes away (<see cref="ConcealIfUserLeft"/>).
    /// </para>
    /// <para>
    /// <c>async void</c>: an event handler; everything is caught and logged here.
    /// </para>
    /// </remarks>
    private async void RateItButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CollapseRatingBannerOnScreen();
            controller.AnswerRatingPrompt(RatingAnswer.Rate);
            await TakeKeyboardBeforeLaunchAsync("Rate it opens the Microsoft Store's rating dialog");

            // Put away meanwhile (closing Start first can take a moment, CLAUDE.md §2.61): no window of the panel's is on
            // screen to own the dialog, so the Store app's own page opens instead.
            bool shown = false;
            if (IsOpen)
            {
                ratingDialogOpen = true;
                try
                {
                    shown = await AppController.ShowStoreRatingDialogAsync(hwnd);
                }
                finally
                {
                    ratingDialogOpen = false;
                }
            }

            if (!shown)
            {
                // The Store app's window must not open under the always-on-top panel.
                if (IsOpen)
                {
                    CloseByUser(restoreFocus: false);
                }

                await AppController.OpenStoreReviewPageAsync();
                return;
            }

            // As when the last popup closes: the user may have gone to another window while the dialog showed.
            if (IsOpen && openPopups == 0)
            {
                ConcealIfUserLeft("the Microsoft Store's rating dialog showed (asked again as it closed)");
            }
        }
        catch (Exception ex)
        {
            // async void: nothing may escape into the dispatcher.
            AppLog.Warn($"Opening the Microsoft Store's rating dialog failed: {ex.Message}");
        }
    }

    /// <summary>
    /// "Another time": the banner goes, and the panel stays as it is for the user to go on; the controller starts the count
    /// of 100 pastes again.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    private void AnotherTimeButton_Click(object sender, RoutedEventArgs e)
    {
        CollapseRatingBannerOnScreen();
        controller.AnswerRatingPrompt(RatingAnswer.Later);
    }

    /// <summary>
    /// "Nah, let's not": the banner goes for good, and the panel stays as it is for the user to go on.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    private void NeverAskButton_Click(object sender, RoutedEventArgs e)
    {
        CollapseRatingBannerOnScreen();
        controller.AnswerRatingPrompt(RatingAnswer.Never);
    }

    /// <summary>
    /// Takes the banner away from the panel on screen and keeps the list where it stood: the row at the top of the view stays
    /// at the top, now drawn higher, with the selection as it was.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Collapsing the banner gives its height back to the list, and the list's scroll viewer then went back to its top
    /// (measured 2026-12-02 in a test desktop: 2.9 % → 0 %), which brought the pinned cards into view above the newest copy
    /// that a summon puts at the top (CLAUDE.md §2.28). Setting the old offset again after one layout pass did not hold
    /// either (the same 0 %). So the row is measured, as <see cref="ScrollPinsOutOfView"/> measures the armed card: its top
    /// in the scroll viewer's content before, the same row's top after, and the offset that puts it where it was, in up to
    /// three passes, with the room below the last card a taller view needs (<see cref="PanelNavigation.RoomBelowRows"/>).
    /// </para>
    /// <para>
    /// Without a scroll viewer, or with no row on screen, the banner just goes.
    /// </para>
    /// </remarks>
    private void CollapseRatingBannerOnScreen()
    {
        // The row at the top of the view (the first visible one, ListView's own panel knows it) and how far into the view it
        // starts: negative for a row whose top is scrolled past.
        int index = ItemsList.ItemsPanelRoot is ItemsStackPanel panel ? panel.FirstVisibleIndex : -1;
        if (scrollViewer is not { } viewer || viewer.Content is not UIElement content || index < 0 ||
            ItemsList.ContainerFromIndex(index) is not FrameworkElement before)
        {
            RatingBanner.Visibility = Visibility.Collapsed;
            return;
        }

        double fromTop = before.TransformToVisual(content).TransformPoint(default).Y - viewer.VerticalOffset;
        RatingBanner.Visibility = Visibility.Collapsed;
        ItemsList.UpdateLayout();
        for (int pass = 0; pass < 3; pass++)
        {
            if (ItemsList.ContainerFromIndex(index) is not FrameworkElement row)
            {
                return; // no longer realized: the list stays where the layout put it
            }

            double target = Math.Max(0, row.TransformToVisual(content).TransformPoint(default).Y - fromTop);
            double room = PanelNavigation.RoomBelowRows(target, viewer.ExtentHeight, viewer.ViewportHeight, listRoom);

            // As in ScrollPinsOutOfView: within a unit counts as held (layout rounds to physical pixels).
            bool roomHolds = Math.Abs(room - listRoom) <= 1;
            if (!roomHolds)
            {
                SetListRoom(room);
                ItemsList.UpdateLayout();
            }

            viewer.ChangeView(null, target, null, disableAnimation: true);
            ItemsList.UpdateLayout();
            if (roomHolds && Math.Abs(viewer.VerticalOffset - target) <= 0.5)
            {
                return;
            }
        }
    }
}
