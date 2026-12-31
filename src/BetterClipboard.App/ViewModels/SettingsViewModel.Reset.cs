using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Settings › App › Reset all settings (CLAUDE.md §2.97), the page's side of it: what the page holds and has not saved must neither be
/// missing from the archive nor come back after the reset.
/// </summary>
/// <remarks>
/// <b>What the page saves late</b> is the trap here. A limit typed into its box applies when Settings closes and deletes then
/// (<see cref="pendingLimits"/>); a slider's value is saved when the slider rests. Left alone, a limit typed before the reset would
/// delete copies after it, minutes after the user was told that everything they copied stays.
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>
    /// The line on the card: what the last reset did and where the settings from before are, or that there is nothing to reset. Empty
    /// until the button was pressed.
    /// </summary>
    [ObservableProperty]
    public partial string ResetStatus { get; set; } = string.Empty;

    /// <summary>
    /// The button was pressed: makes the dialog's model from the settings as the page shows them. When there is nothing to reset it
    /// says so on the card, and puts typed limits that never applied back to what applies, which is a reset's end result.
    /// </summary>
    /// <returns>The model; no dialog is needed when it <see cref="ResetSettingsViewModel.IsEmpty"/>.</returns>
    public ResetSettingsViewModel PrepareReset()
    {
        // A slider moved a moment ago shows a value that is not saved yet: it belongs into the archive and the dialog's list.
        SaveBackgroundTransparency();
        SavePanelMemory();
        SaveHoverPeekDelays();

        ResetStatus = string.Empty;
        var reset = new ResetSettingsViewModel(controller);
        if (reset.IsEmpty || controller.Settings.HasUnreadFile)
        {
            ForgetWhatWaits();
            Load(controller.Settings.Current);
            ResetStatus = SettingsResetText.NothingToReset(controller.Settings.HasUnreadFile);
        }

        return reset;
    }

    /// <summary>
    /// The settings were reset: the page shows them, with the limits the user agreed to in the dialog as the only ones that wait until
    /// it closes, each announced under its box like a typed one.
    /// </summary>
    /// <param name="result">What the reset did.</param>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <see langword="null"/>.</exception>
    public void FinishReset(SettingsResetResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // Before the page loads the settings, which keeps whatever still waits.
        ForgetWhatWaits();
        pendingLimits = result.Later;
        lookHistory.Note(result.Before, controller.Settings.Current);
        Load(controller.Settings.Current);
        ResetStatus = SettingsResetText.Done(result.Count, Path.GetFileName(result.ArchivePath));
    }

    /// <summary>
    /// Drops everything the page holds back and would save later, by its timers or when it closes. A new value of that kind joins here:
    /// <c>SettingsResetSourceTests</c> look for every field of the view model that is called pending.
    /// </summary>
    private void ForgetWhatWaits()
    {
        pendingLimits = PendingLimits.None;
        backgroundTransparencyTimer?.Stop();
        pendingBackgroundTransparency = null;
        panelMemoryTimer?.Stop();
        pendingPanelMemoryPosition = null;
        hoverPeekDelayTimer?.Stop();
        pendingPicturePeekDelay = null;
        pendingLongTextPeekDelay = null;
    }
}
