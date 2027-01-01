using System.ComponentModel;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings › App › <em>Reset all settings</em> (CLAUDE.md §2.97; the owner, 2026-12-31: "plan the reset and build one that also never
/// deletes or breaks and if it has to the it warns and asks in the dialog"): the dialog around <see cref="ResetSettingsView"/>, and the
/// line on the card that says what was done.
/// </summary>
public sealed partial class SettingsWindow
{
    /// <summary>Whether the reset's dialog is open: a second click while it shows does nothing (WinUI allows one dialog per window).</summary>
    private bool resetOpen;

    /// <summary>
    /// Takes the card's line off until there is something to say (from the constructor): an empty footer would still keep its place
    /// under the button.
    /// </summary>
    private void InitializeReset() => ShowResetStatus();

    /// <summary><em>Reset…</em>: opens the dialog, or says on the card that there is nothing to reset.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private async void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        if (resetOpen)
        {
            return;
        }

        resetOpen = true;
        try
        {
            await ShowResetSettingsAsync();
        }
        catch (Exception ex)
        {
            // async void's caller has nothing to catch it: a failure here must not crash the app.
            AppLog.Warn($"The dialog that resets the settings failed: {ex.Message}");
        }
        finally
        {
            resetOpen = false;
        }
    }

    /// <summary>
    /// Shows what a reset changes, and resets when the user confirms. A reset that failed keeps the dialog open with the reason; one
    /// that worked leaves the page where it is, with the new settings on it and a line on the card.
    /// </summary>
    /// <returns>A task completing when the dialog closed.</returns>
    private async Task ShowResetSettingsAsync()
    {
        var model = ViewModel.PrepareReset();
        ShowResetStatus();
        if (ViewModel.ResetStatus.Length > 0)
        {
            return;
        }

        var view = new ResetSettingsView(model);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = UiText.Translate("Reset all settings?"),
            Content = view,
            PrimaryButtonText = model.PrimaryText,
            IsPrimaryButtonEnabled = model.CanReset,
            CloseButtonText = UiText.Translate("Cancel"),

            // Cancel is what Enter and Esc do: a reset is never one stray key away.
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = Root.ActualTheme,
            Language = Root.Language,
        };

        // Wider than WinUI's 548 DIPs, like the Delete stored dialog: three columns of words need it. Set before the dialog's
        // template is applied, which reads it.
        dialog.Resources["ContentDialogMaxWidth"] = 640.0;
        var plainButton = dialog.PrimaryButtonStyle;

        void OnModelChanged(object? sender, PropertyChangedEventArgs args)
        {
            switch (args.PropertyName)
            {
                case nameof(ResetSettingsViewModel.PrimaryText):
                    dialog.PrimaryButtonText = model.PrimaryText;
                    break;
                case nameof(ResetSettingsViewModel.CanReset):
                    dialog.IsPrimaryButtonEnabled = model.CanReset;
                    break;
                case nameof(ResetSettingsViewModel.DeleteToo):
                    // Red as soon as the user agrees to a loss, whether something goes at once or later.
                    dialog.PrimaryButtonStyle = model.DeleteToo ? (Style)Application.Current.Resources["DangerButtonStyle"] : plainButton;
                    break;
                case nameof(ResetSettingsViewModel.Note):
                    view.Announce(error: false);
                    if (model.DeleteToo)
                    {
                        // Queued: the view gets the new words by this same event, after us.
                        DispatcherQueue.TryEnqueueGuarded(view.ShowNote);
                    }

                    break;
                case nameof(ResetSettingsViewModel.Error):
                    view.Announce(error: true);
                    break;
            }
        }

        model.PropertyChanged += OnModelChanged;

        // The keyboard starts on Cancel: a Space still on its way from "Reset…" must not tick the box that deletes. WinUI gives the
        // keyboard to the first control of the content, the list or that very box, and does so before Opened or after it; so until
        // the user goes there by Tab or with a click, nobody else puts it into the content.
        bool entered = false;
        Button? CancelButton() => FindNamedDescendant<Button>(dialog, "CloseButton");
        view.GettingFocus += (_, args) => UiCallbacks.Run(() =>
        {
            entered |= args.FocusState != FocusState.Programmatic;
            if (!entered && (CancelButton() is not { } cancel || !args.TrySetNewFocusedElement(cancel)))
            {
                args.TryCancel();
            }
        });
        dialog.Opened += (_, _) => UiCallbacks.Run(() => CancelButton()?.Focus(FocusState.Programmatic));
        dialog.PrimaryButtonClick += (_, args) => UiCallbacks.Run(() =>
        {
            args.Cancel = !model.Reset();
            if (model.Result is { } result)
            {
                // Now, not once the dialog has faded out: until then a limit typed before would still wait on the page, and
                // whoever closed Settings in that moment would have it delete. The examples of the Panel section, far above, change
                // their heights with the settings; the card with the button stays where it is on screen all the same.
                KeepInPlace(() => ViewModel.FinishReset(result), ResetSettingsCard);
            }
        });

        var counting = model.CountAsync();
        await dialog.ShowAsync();
        await counting; // never throws: CountAsync reports its own failures
        model.PropertyChanged -= OnModelChanged;

        // Only now: a screen reader says nothing of what changes behind a dialog. Not when Settings was closed with it open.
        if (!closed)
        {
            ShowResetStatus();
        }
    }

    /// <summary>
    /// Shows the card's line about the last reset, brings it into view and has a screen reader say it; takes it off while it is empty.
    /// </summary>
    private void ShowResetStatus()
    {
        bool shows = ViewModel.ResetStatus.Length > 0;
        ResetSettingsCard.Footer = shows ? ResetStatusLine : null;
        if (!shows)
        {
            return;
        }

        // The card often stands at the window's lower edge, where the line under its button would come up unseen. The page goes on by
        // what is hidden and a small gap, never so far that the card's own first line leaves at the top.
        Scroller.UpdateLayout();
        double top = TopInScroller(ResetSettingsCard);
        double hidden = Math.Min(top, top + ResetSettingsCard.ActualHeight + 8 - Scroller.ViewportHeight);
        if (hidden > 0)
        {
            Scroller.ChangeView(null, Math.Min(Scroller.VerticalOffset + hidden, Scroller.ScrollableHeight), null);
        }

        if ((FrameworkElementAutomationPeer.FromElement(ResetStatusLine) ?? FrameworkElementAutomationPeer.CreatePeerForElement(ResetStatusLine)) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
