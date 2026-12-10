using System.Diagnostics;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Xaml;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings › Panel › Peek on hover for the panel's two hover peeks (the picture peek, ClipboardFlyout.ImagePreview.cs, and the
/// text peek, ClipboardFlyout.TextPreview.cs): whether each opens at all, how long the mouse rests on each first, and whether
/// a peek waits for Shift (CLAUDE.md §2.77). The rules are <see cref="HoverPeek"/>'s; this part keeps the wait for Shift.
/// </summary>
/// <remarks>
/// <para>
/// The owner's request of 2026-12-04: "Have the hover automatically show only when user hovers/points on the image, not when
/// user hovers on the entire panel row" (the picture's hit area, in the card template), and "add ability to disable
/// auto-preview, have for images, for text and suggest others"; of the extras offered, they chose the hover delay and "Hold
/// a key to peek", with "(The shift part, off by default)". And of 2026-12-05: "The time it take to hover text and for it to
/// appear should be separate in settings and should be disabled by default and be 2s by default": each kind of peek has its
/// own delay (<see cref="PeekDelay(HoverPeekKind)"/>), and the text peek is off until the user switches it on.
/// </para>
/// <para>
/// <b>Read when used.</b> The switches and the delays are read from the settings each time a hover asks (every pointer event
/// over a card, every countdown's start), so a change in Settings applies from the next rest, also while the panel shows;
/// <see cref="ApplyHoverPeekSettings"/> only ends what a change switched off, and logs it.
/// </para>
/// <para>
/// <b>The wait for Shift.</b> When a rest ends with Shift asked for and not held (<see cref="HoverPeekStep.WaitForShift"/>), a
/// 50-ms timer looks at the keyboard's state (<see cref="FocuslessPanelInput.IsPhysicallyDown"/>, Windows' own key state:
/// while the panel leaves the keyboard with the app, its hook never takes Shift, and a pinned panel waiting behind the app gets
/// no keys at all) until Shift goes down, then opens the peek through its usual path, which asks Windows' cursor once more
/// whether the mouse still rests on the card. The wait ends without a peek after <see cref="HoverPeek.ShiftWait"/>, when the
/// mouse moves (a new rest starts), leaves the card, when the list changes under it, when a key reaches the panel, or when the
/// panel goes away. At most one wait at a time: the mouse rests on one card's picture or text.
/// </para>
/// <para>
/// <b>Only a real move starts a new rest</b> (<see cref="HoverPeek.StartsNewRest"/>, <see cref="pictureRestSpot"/>): the
/// live check of 2026-12-04 found WinUI sending the picture a pointer move about a second into a rest while the mouse lay
/// still, not marked as a replay. It restarted the countdown, which ended the wait, and a Shift pressed in the next 450 ms
/// opened nothing. A pointer event at the spot the rest started at now leaves the rest alone.
/// </para>
/// <para>
/// <b>Shift's own key.</b> While Shift is asked for, the panel that has the keyboard lets Shift pass without closing a peek
/// (<see cref="IsPeekShiftKey"/>, <c>Root_PreviewKeyDown</c>): held, its key-down repeats, and each repeat closed the peek it
/// had opened. Releasing Shift closes nothing either; the mouse moving does, as always.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>Windows' virtual-key code of Shift, either key (<c>VK_SHIFT</c>), as <see cref="FocuslessPanelInput.IsPhysicallyDown"/> takes it.</summary>
    private const uint VirtualKeyShift = 0x10;

    /// <summary>
    /// The default settings' peeks as the log words them (<see cref="HoverPeek.DescribeForLog(AppSettings)"/> of
    /// a new <see cref="AppSettings"/>): a start with them writes no line. Read from the settings' own defaults,
    /// so a later change of a default needs no second place changed here.
    /// </summary>
    private static readonly string DefaultHoverPeekSettings = HoverPeek.DescribeForLog(new AppSettings());

    /// <summary>
    /// The settings as last logged (<see cref="HoverPeek.DescribeForLog(AppSettings)"/>), or
    /// <see langword="null"/> before the first <see cref="ApplyHoverPeekSettings"/>: a line is written only when they change,
    /// and at the start only when they are not the defaults (<see cref="DefaultHoverPeekSettings"/>).
    /// </summary>
    private string? loggedHoverPeekSettings;

    /// <summary>The peek whose rest waits for Shift, or <see langword="null"/> when none waits.</summary>
    private HoverPeekKind? shiftWaitKind;

    /// <summary>When the current wait for Shift began (<see cref="Stopwatch.GetTimestamp"/>), for <see cref="HoverPeek.ShiftWait"/>.</summary>
    private long shiftWaitStarted;

    /// <summary>Looks at the keyboard every <see cref="HoverPeek.ShiftPollInterval"/> while a rest waits for Shift (made on first use, reused).</summary>
    private DispatcherTimer? shiftPollTimer;

    /// <summary>
    /// Where the cursor was when the picture peek's countdown last started, or <see langword="null"/> before the first (or
    /// when Windows could not say): a pointer event at exactly this spot is no move, and leaves a rest under way alone
    /// (<see cref="HoverPeek.StartsNewRest"/>).
    /// </summary>
    private ScreenPoint? pictureRestSpot;

    /// <summary>Where the cursor was when the text peek's countdown last started (<see cref="pictureRestSpot"/>'s twin).</summary>
    private ScreenPoint? textRestSpot;

    /// <summary>
    /// How long the mouse rests before a kind of peek opens: the delay of Settings › Panel › Peek on hover's slider next to
    /// <i>Pictures</i> or <i>Long texts</i> (<see cref="HoverPeek.DelayMs"/>), read at every countdown's start.
    /// </summary>
    /// <param name="kind">The peek whose countdown starts.</param>
    /// <returns>Its delay.</returns>
    private TimeSpan PeekDelay(HoverPeekKind kind) => TimeSpan.FromMilliseconds(HoverPeek.DelayMs(controller.Settings.Current, kind));

    /// <summary>
    /// Follows a settings change for the peeks (called by the controller after every change, and once when the panel is made):
    /// a peek switched off stops its countdown and forgets its card at once, a wait for Shift no longer asked for ends, and the
    /// settings are logged when they changed (at the start only when they are not the defaults). Idempotent and cheap.
    /// </summary>
    /// <remarks>
    /// A changed delay needs nothing here: a countdown under way keeps the delay it started with, and the next rest reads the
    /// new one (<see cref="PeekDelay(HoverPeekKind)"/>).
    /// </remarks>
    public void ApplyHoverPeekSettings()
    {
        var settings = controller.Settings.Current;
        string described = HoverPeek.DescribeForLog(settings);
        bool first = loggedHoverPeekSettings is null;
        if (!string.Equals(described, loggedHoverPeekSettings, StringComparison.Ordinal) &&
            (!first || !string.Equals(described, DefaultHoverPeekSettings, StringComparison.Ordinal)))
        {
            AppLog.Info($"Peek on hover: {described}.");
        }

        loggedHoverPeekSettings = described;

        // A countdown that runs when its peek is switched off would end in nothing anyway (CanShowPeek, CanShowTextPeek ask the
        // switch); ended here, it holds no card and no wait.
        if (!settings.PeekPicturesOnHover)
        {
            StopHoverTimer();
            ForgetHover();
        }

        if (!settings.PeekLongTextsOnHover)
        {
            textHoverTimer?.Stop();
            ForgetTextHover();
        }

        // Shift no longer asked for: a rest that waited for it is over (the next move starts a rest that opens by itself).
        if (!settings.PeekOnlyWithShift)
        {
            StopShiftWait();
        }
    }

    /// <summary>
    /// Whether a kind of hover peek is on in Settings › Panel › Peek on hover (<i>Pictures</i>, on by default; <i>Long
    /// texts</i>, off by default): <see cref="HoverPeek.IsOn"/>.
    /// </summary>
    /// <param name="kind">The peek.</param>
    /// <returns><see langword="true"/> when it may open by hovering.</returns>
    private bool PeekOn(HoverPeekKind kind) => HoverPeek.IsOn(controller.Settings.Current, kind);

    /// <summary>
    /// Whether a key is Shift while Settings asks for Shift to open a peek: then it is left alone by the panel's key model, so
    /// it neither closes the peek it opened nor ends a rest that waits for it (class remarks).
    /// </summary>
    /// <param name="key">The key that went down.</param>
    /// <returns><see langword="true"/> for Shift (either key) with <i>Only when Shift is held</i> on.</returns>
    private bool IsPeekShiftKey(VirtualKey key) =>
        (key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift) && controller.Settings.Current.PeekOnlyWithShift;

    /// <summary>Whether either Shift key is down now, by Windows' own key state (whoever has the keyboard).</summary>
    /// <returns><see langword="true"/> while Shift is held.</returns>
    private static bool IsShiftDown() => FocuslessPanelInput.IsPhysicallyDown(VirtualKeyShift);

    /// <summary>
    /// Whether the cursor is exactly where a rest's countdown started: a pointer event then is no move of the mouse
    /// (<see cref="HoverPeek.StartsNewRest"/>), whatever WinUI says about it.
    /// </summary>
    /// <param name="restSpot">Where the cursor was when the countdown started (<see cref="pictureRestSpot"/>, <see cref="textRestSpot"/>).</param>
    /// <returns>
    /// <see langword="true"/> when the cursor is at that very pixel; <see langword="false"/> when it moved, no spot is known,
    /// or Windows cannot say where the cursor is (then the event counts as a move, the behavior before the rule).
    /// </returns>
    private static bool CursorStillAt(ScreenPoint? restSpot) => restSpot is { } spot && ScreenPointer.Cursor() == spot;

    /// <summary>
    /// A peek's rest ended (its countdown's tick): opens the peek, waits for Shift, or does nothing, as
    /// <see cref="HoverPeek.AfterRest"/> says.
    /// </summary>
    /// <param name="kind">The peek whose countdown ended.</param>
    private void PeekRested(HoverPeekKind kind)
    {
        StopShiftWait();
        switch (HoverPeek.AfterRest(PeekOn(kind), controller.Settings.Current.PeekOnlyWithShift, IsShiftDown()))
        {
            case HoverPeekStep.Open:
                OpenPeek(kind);
                break;
            case HoverPeekStep.WaitForShift:
                StartShiftWait(kind);
                break;

            // None: switched off since the countdown started.
        }
    }

    /// <summary>
    /// Opens a peek through its usual path, which asks once more whether the mouse still rests on the card and whether the peek
    /// may open (failures are logged there, never thrown).
    /// </summary>
    /// <param name="kind">The peek.</param>
    private void OpenPeek(HoverPeekKind kind) =>
        _ = kind == HoverPeekKind.Picture ? ShowPeekAsync() : ShowTextPeekAsync();

    /// <summary>Whether a rest of this peek waits for Shift now.</summary>
    /// <param name="kind">The peek.</param>
    /// <returns><see langword="true"/> while it waits.</returns>
    private bool WaitsForShift(HoverPeekKind kind) => shiftWaitKind == kind;

    /// <summary>Starts waiting for Shift for a peek whose rest just ended (replacing any other wait).</summary>
    /// <param name="kind">The peek.</param>
    private void StartShiftWait(HoverPeekKind kind)
    {
        shiftWaitKind = kind;
        shiftWaitStarted = Stopwatch.GetTimestamp();
        if (shiftPollTimer is null)
        {
            shiftPollTimer = new DispatcherTimer { Interval = HoverPeek.ShiftPollInterval };
            shiftPollTimer.Tick += ShiftPoll_Tick;
        }

        shiftPollTimer.Stop();
        shiftPollTimer.Start();
    }

    /// <summary>Ends a wait for Shift of this peek, if one waits (safe to call when none does).</summary>
    /// <param name="kind">The peek.</param>
    private void StopShiftWait(HoverPeekKind kind)
    {
        if (shiftWaitKind == kind)
        {
            StopShiftWait();
        }
    }

    /// <summary>Ends any wait for Shift (safe to call when none waits).</summary>
    private void StopShiftWait()
    {
        shiftWaitKind = null;
        shiftPollTimer?.Stop();
    }

    /// <summary>
    /// One look at the keyboard while a rest waits for Shift: Shift down opens the peek, <see cref="HoverPeek.ShiftWait"/> without
    /// it ends the wait, and so does anything that ended the rest without an event that said so (class remarks).
    /// </summary>
    /// <param name="sender">The poll timer.</param>
    /// <param name="e">Unused.</param>
    private void ShiftPoll_Tick(object? sender, object e) => UiCallbacks.Run(() =>
    {
        if (shiftWaitKind is not { } kind)
        {
            StopShiftWait();
            return;
        }

        ClipItemViewModel? card = kind == HoverPeekKind.Picture ? hoverCard : textHoverCard;
        FrameworkElement? element = kind == HoverPeekKind.Picture ? hoverElement : textHoverElement;
        bool canShow = kind == HoverPeekKind.Picture ? CanShowPeek() : CanShowTextPeek();

        // The rest is over without a peek: the panel went away or something opened over it, the peek was switched off, the
        // card's container now shows another card (the list reloaded under a resting mouse: a 30-s wait makes that likely
        // enough to check), or the panel changed under the mouse since it last moved (a reload arms its card and says so).
        if (!canShow || card is null || element is null || !ReferenceEquals(element.DataContext, card) || !MouseMovedSincePanelChanged())
        {
            StopShiftWait();
            return;
        }

        // The mouse left without an exit that said so (a jump out of the panel's window, ClipboardFlyout.Leaving.cs): the card
        // is forgotten, as the end of a countdown does then.
        if (!StillOverHoveredCard(element))
        {
            if (kind == HoverPeekKind.Picture)
            {
                ForgetHover();
            }
            else
            {
                ForgetTextHover();
            }

            return;
        }

        switch (HoverPeek.WhileWaitingForShift(IsShiftDown(), Stopwatch.GetElapsedTime(shiftWaitStarted)))
        {
            case HoverPeekStep.Open:
                StopShiftWait();
                OpenPeek(kind);
                break;
            case HoverPeekStep.None:
                // Given up; the card stays, and a move of the mouse starts a new rest.
                StopShiftWait();
                break;

            // WaitForShift: look again at the next tick.
        }
    });
}
