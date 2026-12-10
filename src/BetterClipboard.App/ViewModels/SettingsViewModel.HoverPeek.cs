using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Settings › Panel › Peek on hover (CLAUDE.md §2.77): <i>Pictures</i> and <i>Long texts</i> switch each hover peek on or off,
/// each with a slider of its own for how long the mouse rests before it opens, and <i>Only when Shift is held</i> makes a peek
/// wait for Shift. The rules are <see cref="HoverPeek"/>'s; the panel reads the settings whenever a hover asks
/// (ClipboardFlyout.HoverPeek.cs).
/// </summary>
/// <remarks>
/// <para>
/// The two delays are the owner's request of 2026-12-05: "The time it take to hover text and for it to appear should be
/// separate in settings and should be disabled by default and be 2s by default". So the picture keeps 0.45 s, the long texts
/// wait 2 s, and <i>Long texts</i> starts unticked.
/// </para>
/// <para>
/// The sliders save as the other sliders of Settings do: their words follow the thumb at once, and a delay is saved once its
/// slider rested for <see cref="BackgroundTransparencySaveDelay"/> (each save reloads Settings, which would stutter a drag), or
/// when Settings closes (<see cref="CloseHoverPeek"/>). One timer serves both sliders and saves whichever delay waits; moving
/// one slider never touches the other's value. A slider is off while its peek is (it would change nothing), and the Shift
/// box while both peeks are (<see cref="AnyHoverPeekOn"/>).
/// </para>
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>The picture delay its slider shows and has not saved yet, in milliseconds; <see langword="null"/> when saved.</summary>
    private int? pendingPicturePeekDelay;

    /// <summary>The long-text delay its slider shows and has not saved yet, in milliseconds; <see langword="null"/> when saved.</summary>
    private int? pendingLongTextPeekDelay;

    /// <summary>Saves the delays once their slider rested; created at the first move of either slider, shared by both.</summary>
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? hoverPeekDelayTimer;

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Pictures</i> (<see cref="AppSettings.PeekPicturesOnHover"/>): resting the mouse on
    /// an image card's picture shows it big until the mouse moves. On by default.
    /// </summary>
    [ObservableProperty]
    public partial bool PeekPicturesOnHover { get; set; } = true;

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Long texts</i> (<see cref="AppSettings.PeekLongTextsOnHover"/>): resting the mouse
    /// on the text of a card that shows less than its text shows all of it until the mouse moves. Off by default (the owner's
    /// choice of 2026-12-05).
    /// </summary>
    [ObservableProperty]
    public partial bool PeekLongTextsOnHover { get; set; }

    /// <summary>
    /// Settings › Panel › Peek on hover › <i>Only when Shift is held</i> (<see cref="AppSettings.PeekOnlyWithShift"/>): a peek
    /// opens after the rest only with Shift held, or once Shift goes down while the mouse still rests. Off by default.
    /// </summary>
    [ObservableProperty]
    public partial bool PeekOnlyWithShift { get; set; }

    /// <summary>
    /// The slider next to <i>Pictures</i>: how long the mouse rests on a picture before its peek opens, in milliseconds
    /// (<see cref="AppSettings.PicturePeekDelayMs"/>, <see cref="HoverPeek.MinDelayMs"/> to <see cref="HoverPeek.MaxDelayMs"/>
    /// in steps of <see cref="HoverPeek.DelayStepMs"/>). A double, as a slider's value is. Its words show next to it at once
    /// (<see cref="PicturePeekDelayText"/>); it is saved once the slider rests (<see cref="OnPicturePeekDelayChanged(double)"/>).
    /// </summary>
    [ObservableProperty]
    public partial double PicturePeekDelay { get; set; } = HoverPeek.DefaultPictureDelayMs;

    /// <summary>
    /// The picture slider's delay in words, next to it and as its help text for screen readers ("After 0.45 s"); follows the
    /// thumb before the delay is saved.
    /// </summary>
    [ObservableProperty]
    public partial string PicturePeekDelayText { get; set; } = HoverPeek.DescribeDelay(HoverPeek.DefaultPictureDelayMs);

    /// <summary>
    /// The slider next to <i>Long texts</i>: how long the mouse rests on a long text before its peek opens, in milliseconds
    /// (<see cref="AppSettings.LongTextPeekDelayMs"/>, the picture slider's range and steps, 2 s by default). Its words show
    /// next to it at once (<see cref="LongTextPeekDelayText"/>); it is saved once the slider rests
    /// (<see cref="OnLongTextPeekDelayChanged(double)"/>).
    /// </summary>
    [ObservableProperty]
    public partial double LongTextPeekDelay { get; set; } = HoverPeek.DefaultLongTextDelayMs;

    /// <summary>
    /// The long-text slider's delay in words, next to it and as its help text for screen readers ("After 2 s"); follows the
    /// thumb before the delay is saved.
    /// </summary>
    [ObservableProperty]
    public partial string LongTextPeekDelayText { get; set; } = HoverPeek.DescribeDelay(HoverPeek.DefaultLongTextDelayMs);

    /// <summary>
    /// Whether either hover peek is on: <i>Only when Shift is held</i> is enabled only then (with both peeks off it would change
    /// nothing). Each delay slider follows its own peek's box instead.
    /// </summary>
    [ObservableProperty]
    public partial bool AnyHoverPeekOn { get; set; } = true;

    /// <summary>
    /// Copies the peeks' settings of a snapshot into the card (called by <see cref="Load"/>, which mutes saving). Not over a
    /// delay a slider holds and has not saved yet: another setting saved meanwhile would put that thumb back for a moment.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void LoadHoverPeek(AppSettings settings)
    {
        PeekPicturesOnHover = settings.PeekPicturesOnHover;
        PeekLongTextsOnHover = settings.PeekLongTextsOnHover;
        PeekOnlyWithShift = settings.PeekOnlyWithShift;
        AnyHoverPeekOn = settings.PeekPicturesOnHover || settings.PeekLongTextsOnHover;
        if (pendingPicturePeekDelay is null)
        {
            PicturePeekDelay = HoverPeek.DelayMs(settings, HoverPeekKind.Picture);
        }

        if (pendingLongTextPeekDelay is null)
        {
            LongTextPeekDelay = HoverPeek.DelayMs(settings, HoverPeekKind.Text);
        }
    }

    /// <summary>Persists <i>Pictures</i>; the Shift box follows whether any peek is still on (the picture slider binds the box itself).</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekPicturesOnHoverChanged(bool value)
    {
        AnyHoverPeekOn = value || PeekLongTextsOnHover;
        Update(s => s with { PeekPicturesOnHover = value });
    }

    /// <summary>Persists <i>Long texts</i>; the Shift box follows whether any peek is still on (the long-text slider binds the box itself).</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekLongTextsOnHoverChanged(bool value)
    {
        AnyHoverPeekOn = PeekPicturesOnHover || value;
        Update(s => s with { PeekLongTextsOnHover = value });
    }

    /// <summary>Persists <i>Only when Shift is held</i>; the panel reads it at the next rest.</summary>
    /// <param name="value">New value.</param>
    partial void OnPeekOnlyWithShiftChanged(bool value) => Update(s => s with { PeekOnlyWithShift = value });

    /// <summary>
    /// The picture slider moved (a drag's step, an arrow key, a click on the track): its words follow at once
    /// (<see cref="PicturePeekDelayText"/>), and the delay is saved once a slider rested. Loading sets the words and saves
    /// nothing.
    /// </summary>
    /// <param name="value">The slider's value in milliseconds; NaN is ignored, anything else is put on a step within range.</param>
    partial void OnPicturePeekDelayChanged(double value)
    {
        if (DelayFromSlider(value) is not { } delay)
        {
            return;
        }

        PicturePeekDelayText = HoverPeek.DescribeDelay(delay);
        if (loading)
        {
            return;
        }

        pendingPicturePeekDelay = delay;
        RestartHoverPeekDelayTimer();
    }

    /// <summary>
    /// The long-text slider moved: its words follow at once (<see cref="LongTextPeekDelayText"/>), and the delay is saved once a
    /// slider rested. Loading sets the words and saves nothing.
    /// </summary>
    /// <param name="value">The slider's value in milliseconds; NaN is ignored, anything else is put on a step within range.</param>
    partial void OnLongTextPeekDelayChanged(double value)
    {
        if (DelayFromSlider(value) is not { } delay)
        {
            return;
        }

        LongTextPeekDelayText = HoverPeek.DescribeDelay(delay);
        if (loading)
        {
            return;
        }

        pendingLongTextPeekDelay = delay;
        RestartHoverPeekDelayTimer();
    }

    /// <summary>A slider's value as a delay Settings keeps: on a step within range, or <see langword="null"/> for NaN (a cleared value).</summary>
    /// <param name="value">The slider's value in milliseconds.</param>
    /// <returns>The delay, or <see langword="null"/> when there is none to show or save.</returns>
    private static int? DelayFromSlider(double value)
    {
        if (double.IsNaN(value))
        {
            return null;
        }

        // Rounded in double first: a value past int's range (never from the slider) must not overflow the cast.
        return HoverPeek.NormalizeDelay((int)Math.Clamp(Math.Round(value), HoverPeek.MinDelayMs, HoverPeek.MaxDelayMs));
    }

    /// <summary>
    /// (Re)starts the wait after which the delays the sliders show are saved: each move of either slider starts it again, so a
    /// drag saves once, when it rests.
    /// </summary>
    private void RestartHoverPeekDelayTimer()
    {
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

    /// <summary>A delay slider rested: saves the delays the sliders show.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void HoverPeekDelayTimer_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() => SaveHoverPeekDelays());

    /// <summary>
    /// Saves the delays the sliders show that have not been saved yet (<see cref="AppSettings.PicturePeekDelayMs"/>,
    /// <see cref="AppSettings.LongTextPeekDelayMs"/>) in one write; the panel reads them at the next rest. Nothing to do when
    /// neither waits.
    /// </summary>
    private void SaveHoverPeekDelays()
    {
        hoverPeekDelayTimer?.Stop();
        int? picture = pendingPicturePeekDelay;
        int? longText = pendingLongTextPeekDelay;
        if (picture is null && longText is null)
        {
            return;
        }

        // Cleared before the write: the write reloads Settings (LoadHoverPeek), which must then show the saved values.
        pendingPicturePeekDelay = null;
        pendingLongTextPeekDelay = null;
        Update(s => s with
        {
            PicturePeekDelayMs = picture ?? s.PicturePeekDelayMs,
            LongTextPeekDelayMs = longText ?? s.LongTextPeekDelayMs,
        });
    }

    /// <summary>
    /// The window is closing (<see cref="Close"/>): saves the delays the sliders show and have not saved yet, and lets go of
    /// their timer (a handler on a timer that refers to this object would keep it, and the window with it, in memory: CLAUDE.md
    /// §4).
    /// </summary>
    private void CloseHoverPeek()
    {
        SaveHoverPeekDelays();
        if (hoverPeekDelayTimer is not null)
        {
            hoverPeekDelayTimer.Tick -= HoverPeekDelayTimer_Tick;
            hoverPeekDelayTimer = null;
        }
    }
}
