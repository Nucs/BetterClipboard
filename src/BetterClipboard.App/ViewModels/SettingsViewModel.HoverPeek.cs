using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Settings › Panel › Peek on hover (CLAUDE.md §2.77): <i>Pictures</i> and <i>Long texts</i> switch each hover peek on or off,
/// the slider sets how long the mouse rests before one opens, and <i>Only when Shift is held</i> makes a peek wait for Shift.
/// The rules are <see cref="HoverPeek"/>'s; the panel reads the settings whenever a hover asks (ClipboardFlyout.HoverPeek.cs).
/// </summary>
/// <remarks>
/// The slider saves as the other sliders of Settings do: its words follow the thumb at once, and the delay is saved once the
/// slider rested for <see cref="BackgroundTransparencySaveDelay"/> (each save reloads Settings, which would stutter a drag), or
/// when Settings closes (<see cref="CloseHoverPeek"/>). The delay and the Shift box are off while both peeks are
/// (<see cref="AnyHoverPeekOn"/>): they would change nothing.
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>The delay the slider shows and has not saved yet, in milliseconds; <see langword="null"/> when saved.</summary>
    private int? pendingHoverPeekDelay;

    /// <summary>Saves the hover delay once the slider rested; created at its first move.</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? hoverPeekDelayTimer;

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Pictures</i> (<see cref="AppSettings.PeekPicturesOnHover"/>): resting the mouse on
    /// an image card's picture shows it big until the mouse moves. On by default.
    /// </summary>
    [ObservableProperty]
    public partial bool PeekPicturesOnHover { get; set; } = true;

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Long texts</i> (<see cref="AppSettings.PeekTextsOnHover"/>): resting the mouse on
    /// the text of a card that shows less than its text shows all of it until the mouse moves. On by default.
    /// </summary>
    [ObservableProperty]
    public partial bool PeekTextsOnHover { get; set; } = true;

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Only when Shift is held</i> (<see cref="AppSettings.PeekOnlyWithShift"/>): a peek
    /// opens after the rest only with Shift held, or once Shift goes down while the mouse still rests. Off by default.
    /// </summary>
    [ObservableProperty]
    public partial bool PeekOnlyWithShift { get; set; }

    /// <summary>
    /// Settings › Panel › Peek on hover's slider: the hover delay in milliseconds (<see cref="AppSettings.HoverPeekDelayMs"/>,
    /// <see cref="HoverPeek.MinDelayMs"/> to <see cref="HoverPeek.MaxDelayMs"/> in steps of <see cref="HoverPeek.DelayStepMs"/>).
    /// A double, as a slider's value is. Its words show under it at once (<see cref="HoverPeekDelayText"/>); it is saved once
    /// the slider rests (<see cref="OnHoverPeekDelayChanged(double)"/>).
    /// </summary>
    [ObservableProperty]
    public partial double HoverPeekDelay { get; set; } = HoverPeek.DefaultDelayMs;

    /// <summary>
    /// The slider's delay in words, under it and as its help text for screen readers ("After 0.45 s"); follows the thumb
    /// before the delay is saved.
    /// </summary>
    [ObservableProperty]
    public partial string HoverPeekDelayText { get; set; } = HoverPeek.DescribeDelay(HoverPeek.DefaultDelayMs);

    /// <summary>
    /// Whether either hover peek is on: the delay slider and <i>Only when Shift is held</i> are enabled only then (with both
    /// peeks off they would change nothing).
    /// </summary>
    [ObservableProperty]
    public partial bool AnyHoverPeekOn { get; set; } = true;

    /// <summary>
    /// Copies the peeks' settings of a snapshot into the card (called by <see cref="Load"/>, which mutes saving). Not over a
    /// delay the slider holds and has not saved yet: another setting saved meanwhile would put the thumb back for a moment.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void LoadHoverPeek(AppSettings settings)
    {
        PeekPicturesOnHover = settings.PeekPicturesOnHover;
        PeekTextsOnHover = settings.PeekTextsOnHover;
        PeekOnlyWithShift = settings.PeekOnlyWithShift;
        AnyHoverPeekOn = settings.PeekPicturesOnHover || settings.PeekTextsOnHover;
        if (pendingHoverPeekDelay is null)
        {
            HoverPeekDelay = HoverPeek.NormalizeDelay(settings.HoverPeekDelayMs);
        }
    }

    /// <summary>Persists <i>Pictures</i>; the delay and the Shift box follow whether any peek is still on.</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekPicturesOnHoverChanged(bool value)
    {
        AnyHoverPeekOn = value || PeekTextsOnHover;
        Update(s => s with { PeekPicturesOnHover = value });
    }

    /// <summary>Persists <i>Long texts</i>; the delay and the Shift box follow whether any peek is still on.</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekTextsOnHoverChanged(bool value)
    {
        AnyHoverPeekOn = PeekPicturesOnHover || value;
        Update(s => s with { PeekTextsOnHover = value });
    }

    /// <summary>Persists <i>Only when Shift is held</i>; the panel reads it at the next rest.</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekOnlyWithShiftChanged(bool value) => Update(s => s with { PeekOnlyWithShift = value });

    /// <summary>
    /// The delay slider moved (a drag's step, an arrow key, a click on the track): its words follow at once
    /// (<see cref="HoverPeekDelayText"/>), and the delay is saved once the slider rested, as the other sliders' values are.
    /// Loading sets the words and saves nothing.
    /// </summary>
    /// <param name="value">The slider's value in milliseconds; NaN is ignored, anything else is put on a step within range.</param>
    partial void OnHoverPeekDelayChanged(double value)
    {
        if (double.IsNaN(value))
        {
            return;
        }

        // Rounded in double first: a value past int's range (never from the slider) must not overflow the cast.
        int delay = HoverPeek.NormalizeDelay((int)Math.Clamp(Math.Round(value), HoverPeek.MinDelayMs, HoverPeek.MaxDelayMs));
        HoverPeekDelayText = HoverPeek.DescribeDelay(delay);
        if (loading)
        {
            return;
        }

        pendingHoverPeekDelay = delay;
        if (hoverPeekDelayTimer is null)
        {
            hoverPeekDelayTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            hoverPeekDelayTimer.Interval = BackgroundTransparencySaveDelay;
            hoverPeekDelayTimer.IsRepeating = false;
            hoverPeekDelayTimer.Tick += HoverPeekDelayTimer_Tick;
        }

        hoverPeekDelayTimer.Stop();
        hoverPeekDelayTimer.Start();
    }

    /// <summary>The delay slider rested: saves the delay it shows.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void HoverPeekDelayTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => SaveHoverPeekDelay();

    /// <summary>
    /// Saves the delay the slider shows when it has not been saved yet (<see cref="AppSettings.HoverPeekDelayMs"/>); the panel
    /// reads it at the next rest. Nothing to do otherwise.
    /// </summary>
    private void SaveHoverPeekDelay()
    {
        hoverPeekDelayTimer?.Stop();
        if (pendingHoverPeekDelay is not { } delay)
        {
            return;
        }

        pendingHoverPeekDelay = null;
        Update(s => s with { HoverPeekDelayMs = delay });
    }

    /// <summary>
    /// The window is closing (<see cref="Close"/>): saves a delay the slider shows and has not saved yet, and lets go of its
    /// timer (a handler on a timer that refers to this object would keep it, and the window with it, in memory: CLAUDE.md §4).
    /// </summary>
    private void CloseHoverPeek()
    {
        SaveHoverPeekDelay();
        if (hoverPeekDelayTimer is not null)
        {
            hoverPeekDelayTimer.Tick -= HoverPeekDelayTimer_Tick;
            hoverPeekDelayTimer = null;
        }
    }
}
