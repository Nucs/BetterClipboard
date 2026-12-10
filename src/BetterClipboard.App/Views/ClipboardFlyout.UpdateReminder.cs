using BetterClipboard.Core.Localization;
using System.Diagnostics;
using BetterClipboard.App.Interop;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BetterClipboard.App.Views;

/// <summary>
/// The update tip: while a newer release waits, a teaching tip at the update button suggests it on the series' reminder
/// days — day 1 (the first summon after the release was found), day 3, day 7 and every seventh day after — with
/// <i>Update and restart</i>, <i>What is new</i> (the release notes, unfolding in a box that scrolls) and <i>Skip this
/// version</i>, and its X for "Later" (CLAUDE.md §2.30).
/// </summary>
/// <remarks>
/// <para>
/// <b>The owner's design</b> (2026-12-10, two rounds of HTML questions): "Tip with buttons" on day 1 and on the later
/// days, a third button that skips the version, none of it while automatic update checks are off, above the gear while
/// the update button is hidden, and "Scrolling notes" for <i>What is new</i>: the whole notes in a box about 260 DIPs
/// tall that scrolls, the tip 400 DIPs wide, growing away from its tail so the buttons stay under the mouse.
/// </para>
/// <para>
/// <b>When</b> (<see cref="UpdateReminder.IsDue"/>, asked through <c>AppController.IsUpdateReminderDue</c>): an update is
/// offered that the user did not skip, this copy checks for updates by itself, it is not a development build, and today
/// is a reminder day the tip has not shown on yet; a missed day comes at the next summon, once. A summon asks once it has
/// done everything it owes the user (<see cref="ScheduleUpdateTip"/>), and the tip opens <see cref="UpdateTipDelay"/>
/// later. It never closes by itself: it stays until the user acts on it or the panel goes away.
/// </para>
/// <para>
/// <b>What counts as shown.</b> Most uses of the panel last a second or two: Win+V, Enter. A day that counted from the
/// moment the tip opened would be spent on a glimpse, so it counts once the tip has been on screen for
/// <see cref="UpdateTipCountsAfter"/> in total (<see cref="updateTipSeenFor"/> adds up the glimpses), or at once when the
/// user acts on it: a button, its X, Esc, a link in the notes. The update dialog opening counts too
/// (<c>UpdateDialog</c> notes that itself).
/// </para>
/// <para>
/// <b>Where</b> (<see cref="UpdateTipLayout.Choose"/>): above the panel, its tail on the update button (on the gear while
/// Settings hides that button), extending over the panel; with no room above, left of the button, hanging down over the
/// list, its notes unfolding downward; with no room there either (the panel at the screen's left edge), right of the
/// button the same way; only then below the button, over the search box. WinUI takes the placement of a tip in
/// a window of its own as given, so the room is measured here (<see cref="MeasureUpdateTipRoom"/>), and every move or
/// resize of the window places it again (<see cref="RepositionUpdateTip"/>), as the pin's tip does (ClipboardFlyout.KeepOpenTip.cs).
/// </para>
/// <para>
/// <b>Never in the panel's way.</b> It is not counted in <see cref="openPopups"/>, and it takes no keyboard: typing
/// searches and Enter pastes as always. Esc closes it first (as "Later"); a second Esc goes on as usual. The pin's tip,
/// which points at the header from above too, gives way to it while it waits or shows, and comes back once it ended.
/// </para>
/// <para>
/// <b>Opening and closing</b> go through one timer (<see cref="UpdateTipTimer_Tick"/>) that looks again after each change:
/// WinUI's tip turns a change of <c>IsOpen</c> down while its open or close animation plays, setting the property back a
/// frame later, and an opening waits while a menu, a flyout, a drag of the window or the pin's tip is in the way.
/// </para>
/// <para>
/// The update button's own tooltip (<see cref="updateToolTip"/>) stays a tooltip: it says the update state when the mouse
/// rests on the button, and opens under the button while the tip stands over it.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>Where the tip is in its life.</summary>
    private enum UpdateTipStage
    {
        /// <summary>Nothing is scheduled or showing (a close that WinUI may turn down can still be followed up).</summary>
        None,

        /// <summary>A summon found the tip due; it opens when the timer fires and nothing is in its way.</summary>
        Waiting,

        /// <summary>The tip was asked to open and has not been on screen long enough to count as shown.</summary>
        Unseen,

        /// <summary>The tip is open and today counted: it stays until the user acts on it or the panel goes away.</summary>
        Seen,
    }

    /// <summary>
    /// The tip's most height in DIPs: the value <c>TeachingTipMaxHeight</c> is raised to in ClipboardFlyout.xaml (WinUI's
    /// own is 520), so that the title, the buttons and a notes box of <see cref="UpdateTipLayout.NotesMaxDip"/> always fit.
    /// </summary>
    private const double UpdateTipMaxHeightDip = 720;

    /// <summary>
    /// What the tip's body adds around its text and content, in DIPs: its border (1 on each side) and the template's padding
    /// (<c>TeachingTipContentMargin</c>, 12 on each side).
    /// </summary>
    private const double UpdateTipBodyChromeDip = 2 + 24;

    /// <summary>The gap between the line under the title and the content (<c>TeachingTipMainContentPresentMargin</c>'s top).</summary>
    private const double UpdateTipContentGapDip = 12;

    /// <summary>
    /// How often an open or a close that WinUI turned down is tried again before the tip gives up for this summon: ten tries
    /// at <see cref="UpdateTipRecheckTime"/> outlast every animation of the tip by far.
    /// </summary>
    private const int UpdateTipMaxAttempts = 10;

    /// <summary>
    /// How long after a summon the tip opens. Late enough that creating its window is not part of the summon itself (which
    /// must put the panel on screen in one step) and that a tip appearing draws the eye; early enough to be seen in a use
    /// of the panel that lasts a second.
    /// </summary>
    private static readonly TimeSpan UpdateTipDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>How long the tip must have been on screen, in total, to count as shown (see the class remarks).</summary>
    private static readonly TimeSpan UpdateTipCountsAfter = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// How soon the timer looks again after a change or while something is in the tip's way: longer than a frame, in which
    /// WinUI turns a change down while the tip animates, short enough that a tip turned down while closing leaves with its panel.
    /// </summary>
    private static readonly TimeSpan UpdateTipRecheckTime = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The update button's tooltip, as an object rather than the string XAML would wrap: its placement is changed while the
    /// tip stands over the button (<see cref="SetHoverToolTipPlacement"/>), and its words follow the update state without
    /// closing it (<see cref="ApplyUpdateButton"/>). Created in <see cref="InitializeUpdateButton"/>.
    /// </summary>
    private ToolTip? updateToolTip;

    /// <summary>Drives the tip from stage to stage; created on first use, one shot per start.</summary>
    private DispatcherQueueTimer? updateTipTimer;

    private UpdateTipStage updateTipStage = UpdateTipStage.None;

    /// <summary>Stopwatch timestamp of the moment the tip was last asked to open.</summary>
    private long updateTipOpenedAt;

    /// <summary>
    /// How long tips that ended before they counted were on screen, added up since the last one that counted. Kept for the
    /// session only: after a restart the glimpses start from zero, which costs at most one more of them.
    /// </summary>
    private TimeSpan updateTipSeenFor = TimeSpan.Zero;

    /// <summary>How many times in a row an open or a close was turned down (<see cref="UpdateTipMaxAttempts"/>).</summary>
    private int updateTipAttempts;

    /// <summary>
    /// Whether <see cref="OnWindowChangedDuringUpdateTip"/> is subscribed: from the tip's opening until it is off the
    /// screen for good, so that it follows the window.
    /// </summary>
    private bool updateTipWatchingWindow;

    /// <summary>
    /// Which of two placement margins, a hundredth of a DIP apart, the tip has: each reposition switches it, so that WinUI
    /// places the tip again (<see cref="RepositionUpdateTip"/>).
    /// </summary>
    private bool updateTipMarginNudged;

    /// <summary>Whether this session logged that the tip's size limits had to be raised in code: said once, content-free.</summary>
    private bool updateTipTemplateLogged;

    /// <summary>Whether this session logged that the keyboard had to be taken back from the tip: said once, content-free.</summary>
    private bool updateTipKeyboardLogged;

    /// <summary>
    /// The element the tip points at: the update button, or the gear while Settings hides the update button (the owner's
    /// rule; the gear cannot be hidden, CLAUDE.md §2.55).
    /// </summary>
    private FrameworkElement UpdateTipTarget => UpdateButton.Visibility == Visibility.Visible ? UpdateButton : SettingsButton;

    /// <summary>
    /// Gives the update button its tooltip as an object (<see cref="updateToolTip"/>). Called once, from
    /// <see cref="InitializeUpdateButton"/>, before the first <see cref="ApplyUpdateButton"/>.
    /// </summary>
    private void InitializeUpdateToolTip()
    {
        var tip = new ToolTip { Content = UiText.Translate("Updates") };
        ToolTipService.SetToolTip(UpdateButton, tip);
        updateToolTip = tip;
    }

    /// <summary>
    /// Wires the tip's content: its buttons, its notes and their links act through the panel. Called once, from
    /// <see cref="InitializeUpdateButton"/>; <see cref="DisposeUpdateTip"/> lets go of them.
    /// </summary>
    private void InitializeUpdateTip()
    {
        UpdateTipContent.ApproveRequested += UpdateTipContent_ApproveRequested;
        UpdateTipContent.SkipRequested += UpdateTipContent_SkipRequested;
        UpdateTipContent.NotesChanged += UpdateTipContent_NotesChanged;
        UpdateTipContent.LinkRequested += UpdateTipContent_LinkRequested;
    }

    /// <summary>
    /// Asks, at the end of a summon or when a pinned panel is brought forward, whether the tip is due, and if so lets it open
    /// a moment later. Does nothing while a tip already waits or shows. The caller asks the pin's tip next
    /// (<see cref="UpdateKeepOpenTip"/>), which gives way while this one waits or shows.
    /// </summary>
    private void ScheduleUpdateTip()
    {
        if (updateTipStage != UpdateTipStage.None || !IsOpen || closingForExit || !controller.IsUpdateReminderDue)
        {
            return;
        }

        updateTipStage = UpdateTipStage.Waiting;
        updateTipAttempts = 0;
        StartUpdateTipTimer(UpdateTipDelay);
    }

    /// <summary>
    /// Ends the tip wherever it is: a waiting one never opens, an open one closes (followed up, since WinUI may turn the close
    /// down), and the pin's tip may come back. A tip that had not counted yet keeps the time it was on screen, so the next
    /// one counts sooner (<see cref="updateTipSeenFor"/>). Safe to call at any time, also when there is no tip.
    /// </summary>
    private void EndUpdateTip()
    {
        updateTipTimer?.Stop();
        var stage = updateTipStage;

        // Cleared before the tip closes: closing raises Closed, whose handler must find nothing left to end.
        updateTipStage = UpdateTipStage.None;
        if (stage == UpdateTipStage.Unseen)
        {
            updateTipSeenFor += Stopwatch.GetElapsedTime(updateTipOpenedAt);
        }

        if (UpdateTip.IsOpen)
        {
            try
            {
                // Closed from code: its Closed event says Programmatic, which UpdateTip_Closed leaves alone now.
                UpdateTip.IsOpen = false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // The window is closing under it; there is nothing left to close.
                AppLog.Info($"Closing the update tip failed ({ex.GetType().Name}).");
            }

            updateTipAttempts = 0;
            StartUpdateTipTimer(UpdateTipRecheckTime);
        }
        else
        {
            SettleUpdateTip();
        }

        // The pin's tip gave way to this one (KeepOpenTipWanted): it may show again.
        if (stage != UpdateTipStage.None)
        {
            UpdateKeepOpenTip();
        }
    }

    /// <summary>
    /// The user acted on the tip (a button, its X, Esc, a link): today counted, whatever the time on screen, and the tip ends.
    /// </summary>
    private void EndUpdateTipActedOn()
    {
        controller.NoteUpdateReminderShown(byReminder: true);
        EndUpdateTip();

        // The day counted: nothing of this tip's time on screen is a glimpse for the next one.
        updateTipSeenFor = TimeSpan.Zero;
    }

    /// <summary>
    /// Ends the tip's bookkeeping once it is off the screen: no follow-up waits, the window is no longer followed, and the
    /// hover tooltips of the update button and the gear open over their buttons again.
    /// </summary>
    private void SettleUpdateTip()
    {
        updateTipTimer?.Stop();
        WatchWindowForUpdateTip(false);
        SetHoverToolTipPlacement(UpdateButton, PlacementMode.Top);
        SetHoverToolTipPlacement(SettingsButton, PlacementMode.Top);
    }

    /// <summary>Starts (or restarts) the tip's one-shot timer.</summary>
    /// <param name="interval">When it fires; a time that already passed fires at once.</param>
    private void StartUpdateTipTimer(TimeSpan interval)
    {
        if (updateTipTimer is null)
        {
            updateTipTimer = DispatcherQueue.CreateTimer();
            updateTipTimer.IsRepeating = false;
            updateTipTimer.Tick += UpdateTipTimer_Tick;
        }

        updateTipTimer.Stop();
        updateTipTimer.Interval = interval > TimeSpan.Zero ? interval : TimeSpan.FromMilliseconds(1);
        updateTipTimer.Start();
    }

    /// <summary>
    /// The tip's next step is due, by <see cref="updateTipStage"/>: open it (<see cref="StepWaitingUpdateTip"/>), check that
    /// it opened and count it as shown (<see cref="StepUnseenUpdateTip"/>), or follow a close up
    /// (<see cref="FollowUpUpdateTipClose"/>). A tip that counted needs nothing more from the timer.
    /// </summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void UpdateTipTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        sender.Stop();
        try
        {
            switch (updateTipStage)
            {
                case UpdateTipStage.Waiting:
                    StepWaitingUpdateTip();
                    break;
                case UpdateTipStage.Unseen:
                    StepUnseenUpdateTip();
                    break;
                case UpdateTipStage.None:
                    FollowUpUpdateTipClose();
                    break;
            }
        }
        catch (Exception ex)
        {
            // A timer handler must not let anything escape into the dispatcher, and a tip is never worth a crash. The next
            // summon asks again while the day has not counted.
            AppLog.Warn($"The update tip failed: {ex.Message}");
            EndUpdateTip();
        }
    });

    /// <summary>
    /// The wait after the summon is over: the tip opens when the panel still shows and the tip is still due, once nothing of
    /// the panel's own is in its way; otherwise it looks again shortly, or gives up for this summon.
    /// </summary>
    private void StepWaitingUpdateTip()
    {
        // Asked again: the panel may have gone, and the update may have been approved, skipped or seen in the update dialog
        // since the summon.
        if (!IsOpen || closingForExit || !controller.IsUpdateReminderDue || controller.UpdateStatus is not { } snapshot)
        {
            updateTipStage = UpdateTipStage.None;
            UpdateKeepOpenTip();
            return;
        }

        // A tip still open from before: its close was turned down while it animated. Closed again before the new one opens.
        if (UpdateTip.IsOpen)
        {
            if (!RetryUpdateTip("close the tip left open"))
            {
                return;
            }

            UpdateTip.IsOpen = false;
            StartUpdateTipTimer(UpdateTipRecheckTime);
            return;
        }

        // Something of the panel's own is in the way for now — a menu, a flyout, a drag of the window, the pin's tip on its
        // way out (it closes once asked, UpdateKeepOpenTip): looked at again shortly, without a limit, while the panel shows.
        if (openPopups > 0 || drag is not null || KeepOpenTip.IsOpen)
        {
            StartUpdateTipTimer(UpdateTipRecheckTime);
            return;
        }

        OpenUpdateTip(snapshot);
    }

    /// <summary>
    /// Opens the tip for the state: its words, its content folded, its target and the side there is room on, then the open
    /// itself, checked by the timer a moment later (<see cref="StepUnseenUpdateTip"/>).
    /// </summary>
    /// <param name="snapshot">The update state; an update is offered.</param>
    private void OpenUpdateTip(UpdateSnapshot snapshot)
    {
        var target = UpdateTipTarget;

        // Folded before the words are drawn: every opening starts with the three buttons, and folded notes are not redrawn.
        UpdateTipContent.Collapse();
        ShowUpdateTipText(snapshot);
        UpdateTip.Target = target;
        var placement = ChooseUpdateTipPlacement(target);
        ApplyUpdateTipPlacement(target, placement);
        FitUpdateTipTemplate();
        WatchWindowForUpdateTip(true);

        // The stage says "open" before the tip is: whatever goes wrong while it opens, the timer's catch ends up in
        // EndUpdateTip, which then closes what did open.
        updateTipOpenedAt = Stopwatch.GetTimestamp();
        updateTipStage = UpdateTipStage.Unseen;
        UpdateTip.IsOpen = true;
        StartUpdateTipTimer(UpdateTipRecheckTime);
        AppLog.Info($"Update tip opened at the {(ReferenceEquals(target, UpdateButton) ? "update button" : "Settings button")} ({placement.Side}, notes up to {placement.NotesHeightDip:0} DIPs).");
    }

    /// <summary>
    /// A moment after the open, and again until the tip counts: an open WinUI turned down is tried again; an open tip gives
    /// the keyboard back if it took it, and once it has been on screen <see cref="UpdateTipCountsAfter"/> in total, today
    /// counts (<c>AppController.NoteUpdateReminderShown</c>). The tip stays open after that.
    /// </summary>
    private void StepUnseenUpdateTip()
    {
        if (!UpdateTip.IsOpen)
        {
            // Turned down (WinUI refuses an open while a close animation plays): back to waiting, without counting the time.
            updateTipStage = UpdateTipStage.Waiting;
            if (RetryUpdateTip("open"))
            {
                StartUpdateTipTimer(UpdateTipRecheckTime);
            }

            return;
        }

        updateTipAttempts = 0;
        GiveKeyboardBackFromUpdateTip();
        FitUpdateTipTemplate();
        var seen = updateTipSeenFor + Stopwatch.GetElapsedTime(updateTipOpenedAt);
        if (seen < UpdateTipCountsAfter)
        {
            StartUpdateTipTimer(UpdateTipCountsAfter - seen);
            return;
        }

        // On screen long enough, this time and the times before: today counts. No longer wanted (the update went meanwhile):
        // the tip ends.
        updateTipStage = UpdateTipStage.Seen;
        updateTipSeenFor = TimeSpan.Zero;
        if (!controller.NoteUpdateReminderShown(byReminder: true))
        {
            EndUpdateTip();
        }
    }

    /// <summary>
    /// After the tip was closed from code: it is off the screen (the bookkeeping settles), or WinUI turned the close down
    /// while the tip animated, and it is closed again a moment later.
    /// </summary>
    private void FollowUpUpdateTipClose()
    {
        if (!UpdateTip.IsOpen)
        {
            SettleUpdateTip();
            return;
        }

        if (++updateTipAttempts > UpdateTipMaxAttempts)
        {
            AppLog.Warn($"The update tip would not close after {UpdateTipMaxAttempts} tries; it is left as it is.");
            SettleUpdateTip();
            return;
        }

        UpdateTip.IsOpen = false;
        StartUpdateTipTimer(UpdateTipRecheckTime);
    }

    /// <summary>
    /// Counts one more try of a step WinUI turned down; past <see cref="UpdateTipMaxAttempts"/> the tip gives up for this
    /// summon (logged), and the pin's tip may show instead.
    /// </summary>
    /// <param name="what">What was turned down, for the log line ("open"); content-free.</param>
    /// <returns><see langword="true"/> to try again; <see langword="false"/> when the tip gave up.</returns>
    private bool RetryUpdateTip(string what)
    {
        if (++updateTipAttempts <= UpdateTipMaxAttempts)
        {
            return true;
        }

        AppLog.Warn($"The update tip did not {what} after {UpdateTipMaxAttempts} tries; it waits for the next summon.");
        updateTipStage = UpdateTipStage.None;
        SettleUpdateTip();
        UpdateKeepOpenTip();
        return false;
    }

    /// <summary>
    /// Puts the state's words on the tip: its title ("BetterClipboard 0.2.15 is available"), the line under it, the name a
    /// screen reader announces, and its content (the first button's words, the notes). Asks for a new placement when the
    /// words changed while it shows: they may take another number of lines.
    /// </summary>
    /// <param name="snapshot">The update state; an update is offered.</param>
    private void ShowUpdateTipText(UpdateSnapshot snapshot)
    {
        string title = UpdateText.Title(snapshot);
        string detail = UpdateText.TipDetail(snapshot);
        bool changed = !string.Equals(UpdateTip.Title, title, StringComparison.Ordinal) || !string.Equals(UpdateTip.Subtitle, detail, StringComparison.Ordinal);
        UpdateTip.Title = title;
        UpdateTip.Subtitle = detail;

        // A screen reader announces a teaching tip by its name (WinUI's OnPopupOpened): the title and the line under it.
        AutomationProperties.SetName(UpdateTip, UpdateText.TipName(snapshot));
        UpdateTipContent.Render(snapshot);
        if (changed && UpdateTip.IsOpen)
        {
            DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () => RepositionUpdateTip());
        }
    }

    /// <summary>
    /// The update state changed (<see cref="ApplyUpdateButton"/>): a tip that waits or shows ends when the update is no
    /// longer one the user can take (approved, skipped, gone, automatic checks switched off); an open one takes the new
    /// state's words (another version found, a check that ended).
    /// </summary>
    /// <param name="snapshot">The new state, or <see langword="null"/> when there is no update system.</param>
    private void RefreshUpdateTip(UpdateSnapshot? snapshot)
    {
        if (updateTipStage == UpdateTipStage.None)
        {
            return;
        }

        if (snapshot is null || !UpdateReminder.IsWanted(snapshot))
        {
            EndUpdateTip();
            return;
        }

        if (updateTipStage != UpdateTipStage.Waiting)
        {
            ShowUpdateTipText(snapshot);
        }
    }

    /// <summary>
    /// The update button was shown or hidden (Settings › Buttons in the panel, or the update system's state): an open tip
    /// moves to the element it now points at (<see cref="UpdateTipTarget"/>), once the header has been laid out again.
    /// </summary>
    private void RetargetUpdateTip()
    {
        if (!UpdateTip.IsOpen)
        {
            return;
        }

        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () => RepositionUpdateTip());
    }

    /// <summary>
    /// Places the open tip again: at its target's current place on the screen (the update button, or the gear while it is
    /// hidden), on the side there is room on, with its notes box as tall as that side allows. WinUI places its tip only
    /// when it opens or when its placement settings or its target change, so an unchanged placement is asked for through a
    /// placement margin a hundredth of a DIP away from the last one, as the pin's tip does.
    /// </summary>
    private void RepositionUpdateTip()
    {
        if (!UpdateTip.IsOpen)
        {
            return;
        }

        var target = UpdateTipTarget;
        bool retargeted = !ReferenceEquals(UpdateTip.Target, target);
        if (retargeted)
        {
            if (UpdateTip.Target is { } previous)
            {
                SetHoverToolTipPlacement(previous, PlacementMode.Top);
            }

            UpdateTip.Target = target;
        }

        var placement = ChooseUpdateTipPlacement(target);
        if (ApplyUpdateTipPlacement(target, placement) || retargeted)
        {
            // A new placement or a new target places the tip by itself.
            return;
        }

        updateTipMarginNudged = !updateTipMarginNudged;
        UpdateTip.PlacementMargin = new Thickness(updateTipMarginNudged ? 0.01 : 0);
    }

    /// <summary>The side and the notes box's height for the tip at an element (<see cref="UpdateTipLayout.Choose"/>).</summary>
    /// <param name="target">The element the tip points at.</param>
    /// <returns>Where the tip goes and how tall its notes box may be.</returns>
    private UpdateTipPlacement ChooseUpdateTipPlacement(FrameworkElement target) =>
        UpdateTipLayout.Choose(MeasureUpdateTipRoom(target), CollapsedUpdateTipBodyDip());

    /// <summary>
    /// Measures the room around an element of the panel, in DIPs, to the edges of its monitor's work area, and on which side
    /// of it the panel's center lies.
    /// </summary>
    /// <param name="target">The element (the update button or the gear).</param>
    /// <returns>The room; all zeros when it cannot be measured (the tip then opens above, extending leftward).</returns>
    private UpdateTipRoom MeasureUpdateTipRoom(FrameworkElement target)
    {
        var (workArea, scale) = MonitorLookup.FromWindow(hwnd);
        if (!(scale > 0))
        {
            return default;
        }

        Rect bounds;
        try
        {
            // In the window content's DIPs, whose origin is the client area's top-left corner.
            bounds = target.TransformToVisual(null).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Not in the live tree (the window closing): no room known.
            return default;
        }

        var (clientLeft, clientTop) = WindowInterop.GetClientOrigin(hwnd);
        double originLeft = (clientLeft - workArea.Left) / scale;
        double originTop = (clientTop - workArea.Top) / scale;
        double areaWidth = (workArea.Right - workArea.Left) / scale;
        double areaHeight = (workArea.Bottom - workArea.Top) / scale;
        return new UpdateTipRoom(
            AboveDip: originTop + bounds.Top,
            BelowDip: areaHeight - (originTop + bounds.Bottom),
            LeftDip: originLeft + bounds.Left,
            RightDip: areaWidth - (originLeft + bounds.Right),
            TargetWidthDip: bounds.Width,
            TargetHeightDip: bounds.Height,
            PanelCenterIsLeft: Root.ActualWidth / 2 <= bounds.Left + (bounds.Width / 2));
    }

    /// <summary>
    /// The height of the tip's visible body with its notes folded, in DIPs: its border and padding, the title and the line
    /// under it at the width they wrap to, the gap before the content, and the content's buttons
    /// (<see cref="UpdateTipView.FoldedHeightDip"/>). Computed from the words rather than measured on the tip: before its first
    /// opening its template is not in the live tree, and a measure there would answer nothing useful.
    /// </summary>
    /// <returns>The height in DIPs.</returns>
    private double CollapsedUpdateTipBodyDip() =>
        UpdateTipBodyChromeDip
        + MeasureUpdateTipText(UpdateTip.Title, FontWeights.SemiBold)
        + MeasureUpdateTipText(UpdateTip.Subtitle, FontWeights.Normal)
        + UpdateTipContentGapDip
        + UpdateTipContent.FoldedHeightDip(UpdateTip.FontFamily, UpdateTip.FontSize);

    /// <summary>
    /// The height a line of the tip's text takes at the width it wraps to (<see cref="UpdateTipLayout.TitleWidthDip"/>),
    /// in the tip's font, as its template draws the title and the line under it.
    /// </summary>
    /// <param name="text">The text; empty or <see langword="null"/> takes no room (the template hides it).</param>
    /// <param name="weight">The text's weight: the title is SemiBold.</param>
    /// <returns>The height in DIPs.</returns>
    private double MeasureUpdateTipText(string? text, global::Windows.UI.Text.FontWeight weight)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.WrapWholeWords,
            FontFamily = UpdateTip.FontFamily,
            FontSize = UpdateTip.FontSize,
            FontWeight = weight,
        };
        block.Measure(new Size(UpdateTipLayout.TitleWidthDip, double.PositiveInfinity));
        return block.DesiredSize.Height;
    }

    /// <summary>
    /// Applies a placement: the notes box on the side away from the tail with its height, the target's hover tooltip on the
    /// other side of the target than the tip (under it while the tip stands above), and the tip's placement.
    /// </summary>
    /// <param name="target">The element the tip points at.</param>
    /// <param name="placement">Where the tip goes.</param>
    /// <returns><see langword="true"/> when the tip's placement changed (WinUI then places it again by itself).</returns>
    private bool ApplyUpdateTipPlacement(FrameworkElement target, UpdateTipPlacement placement)
    {
        UpdateTipContent.SetNotesPlacement(placement.OpensDownward, placement.NotesHeightDip);
        bool above = placement.Side is UpdateTipSide.Top or UpdateTipSide.TopLeft or UpdateTipSide.TopRight;
        SetHoverToolTipPlacement(target, above ? PlacementMode.Bottom : PlacementMode.Top);
        var mode = ToPlacementMode(placement.Side);
        if (UpdateTip.PreferredPlacement == mode)
        {
            return false;
        }

        UpdateTip.PreferredPlacement = mode;
        return true;
    }

    /// <summary>WinUI's placement for a side of the tip; the two enumerations name the same placements.</summary>
    /// <param name="side">The side.</param>
    /// <returns>The framework's placement.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="side"/> is not a member of <see cref="UpdateTipSide"/>.</exception>
    private static TeachingTipPlacementMode ToPlacementMode(UpdateTipSide side) => side switch
    {
        UpdateTipSide.Top => TeachingTipPlacementMode.Top,
        UpdateTipSide.TopLeft => TeachingTipPlacementMode.TopLeft,
        UpdateTipSide.TopRight => TeachingTipPlacementMode.TopRight,
        UpdateTipSide.LeftBottom => TeachingTipPlacementMode.LeftBottom,
        UpdateTipSide.RightBottom => TeachingTipPlacementMode.RightBottom,
        UpdateTipSide.Bottom => TeachingTipPlacementMode.Bottom,
        UpdateTipSide.BottomLeft => TeachingTipPlacementMode.BottomLeft,
        UpdateTipSide.BottomRight => TeachingTipPlacementMode.BottomRight,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Not a side of the update tip."),
    };

    /// <summary>
    /// Sets where a header button's own tooltip opens when the mouse rests on the button. The update button's is an object
    /// (<see cref="updateToolTip"/>) whose own placement wins; the gear's is set through <see cref="ToolTipService"/>.
    /// </summary>
    /// <param name="owner">The button.</param>
    /// <param name="mode">Where its tooltip opens.</param>
    private void SetHoverToolTipPlacement(FrameworkElement owner, PlacementMode mode)
    {
        if (ReferenceEquals(owner, UpdateButton) && updateToolTip is { } tip)
        {
            tip.Placement = mode;
        }
        else
        {
            ToolTipService.SetPlacement(owner, mode);
        }
    }

    /// <summary>
    /// Makes sure the tip's template lets it be as wide and as tall as the tip needs: the template binds its size limits to
    /// <c>TeachingTipMaxWidth</c> and <c>TeachingTipMaxHeight</c>, which ClipboardFlyout.xaml raises in the tip's own
    /// resources. Should those not have taken (a WinUI that looks the resources up elsewhere), the limits found on the way
    /// from the content up to the tip are raised here, and that is logged once. Stops at the tip or at its popup, so nothing
    /// of the panel's own tree is touched.
    /// </summary>
    private void FitUpdateTipTemplate()
    {
        bool raised = false;
        for (var current = VisualTreeHelper.GetParent(UpdateTipContent); current is not null && !ReferenceEquals(current, UpdateTip) && current is not Popup; current = VisualTreeHelper.GetParent(current))
        {
            if (current is not FrameworkElement element)
            {
                continue;
            }

            if (double.IsFinite(element.MaxWidth) && element.MaxWidth < UpdateTipLayout.TipWidthDip)
            {
                element.MaxWidth = UpdateTipLayout.TipWidthDip;
                raised = true;
            }

            if (double.IsFinite(element.MaxHeight) && element.MaxHeight < UpdateTipMaxHeightDip)
            {
                element.MaxHeight = UpdateTipMaxHeightDip;
                raised = true;
            }
        }

        if (raised && !updateTipTemplateLogged)
        {
            updateTipTemplateLogged = true;
            AppLog.Info("The update tip's size limits from ClipboardFlyout.xaml did not reach its template; they were raised in code.");
        }
    }

    /// <summary>
    /// Gives the search box the keyboard back when it is found inside the tip's window although nobody went there: the panel
    /// is in front, none of its own popups is open, and the element that has the keyboard lies outside the panel's content.
    /// A tip that is not light-dismissed takes no keyboard when it opens, and nothing in its content takes it either, so this
    /// should never act; when it does, the keys typed next would go to the tip and never reach the search box. Logged once,
    /// content-free.
    /// </summary>
    private void GiveKeyboardBackFromUpdateTip()
    {
        if (!IsOpen || openPopups != 0 || drag is not null || Root.XamlRoot is not { } root || !ForegroundHelper.IsForeground(hwnd))
        {
            return;
        }

        if (FocusManager.GetFocusedElement(root) is not DependencyObject focused || IsInPanelContent(focused))
        {
            return;
        }

        SearchBox.Focus(FocusState.Programmatic);
        if (!updateTipKeyboardLogged)
        {
            updateTipKeyboardLogged = true;
            AppLog.Info("The keyboard was outside the panel while the update tip showed; the search box took it back.");
        }
    }

    /// <summary>Whether an element lies in the panel's own content (<c>Root</c>), as opposed to a popup's or the window's frame.</summary>
    /// <param name="element">The element.</param>
    /// <returns><see langword="true"/> when <c>Root</c> is the element or one of its ancestors.</returns>
    private bool IsInPanelContent(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, Root))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Starts or stops following the window's moves and resizes for the tip (<see cref="updateTipWatchingWindow"/>).
    /// </summary>
    /// <param name="watch"><see langword="true"/> to follow them, <see langword="false"/> to stop.</param>
    private void WatchWindowForUpdateTip(bool watch)
    {
        if (watch == updateTipWatchingWindow)
        {
            return;
        }

        updateTipWatchingWindow = watch;
        if (watch)
        {
            AppWindow.Changed += OnWindowChangedDuringUpdateTip;
        }
        else
        {
            AppWindow.Changed -= OnWindowChangedDuringUpdateTip;
        }
    }

    /// <summary>
    /// The window moved or changed size while the tip shows (a drag of its background or of a border, the groups column, a
    /// button shown in Settings): the tip is placed again at once, so it follows the window (<see cref="RepositionUpdateTip"/>).
    /// </summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">What changed.</param>
    private void OnWindowChangedDuringUpdateTip(AppWindow sender, AppWindowChangedEventArgs args) => UiCallbacks.Run(() =>
    {
        if (!args.DidPositionChange && !args.DidSizeChange)
        {
            return;
        }

        try
        {
            RepositionUpdateTip();
        }
        catch (Exception ex)
        {
            // A window event handler: nothing may escape into the dispatcher.
            AppLog.Warn($"Moving the update tip with its panel failed: {ex.Message}");
        }
    });

    /// <summary>The tip's first button was pressed: <see cref="ApproveUpdateTip"/>.</summary>
    /// <param name="sender">The tip's content.</param>
    /// <param name="e">Event data.</param>
    private void UpdateTipContent_ApproveRequested(object? sender, EventArgs e) => RunUpdateTipAction("first button", ApproveUpdateTip);

    /// <summary><i>Skip this version</i> was pressed: <see cref="SkipUpdateTip"/>.</summary>
    /// <param name="sender">The tip's content.</param>
    /// <param name="e">Event data.</param>
    private void UpdateTipContent_SkipRequested(object? sender, EventArgs e) => RunUpdateTipAction("Skip this version", SkipUpdateTip);

    /// <summary>
    /// The notes unfolded, folded or were drawn again: the tip is placed again once its new size is laid out (WinUI also
    /// follows its content's size by itself; this keeps the notes box's height and side current).
    /// </summary>
    /// <param name="sender">The tip's content.</param>
    /// <param name="e">Event data.</param>
    private void UpdateTipContent_NotesChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () => RepositionUpdateTip());

    /// <summary>A web link in the notes was clicked: <see cref="OpenUpdateTipLink"/>.</summary>
    /// <param name="sender">The tip's content.</param>
    /// <param name="link">The address.</param>
    private void UpdateTipContent_LinkRequested(object? sender, Uri link) => RunUpdateTipAction("link", () => OpenUpdateTipLink(link));

    /// <summary>Runs an action of the tip, raised by a click: nothing may escape into the dispatcher.</summary>
    /// <param name="what">What was pressed, for the log line; content-free.</param>
    /// <param name="action">The action.</param>
    private static void RunUpdateTipAction(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"The update tip's {what} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The first button: a copy that replaces itself installs the update (download, verify, the installer restarts it), and
    /// the update dialog opens to show the download's progress with its Cancel; any other copy opens the release's download
    /// page in the browser, as the update dialog's <i>Download page</i> does. Today counts either way.
    /// </summary>
    private void ApproveUpdateTip()
    {
        var snapshot = controller.UpdateStatus;
        EndUpdateTipActedOn();
        if (snapshot is { CanInstall: true })
        {
            AppLog.Info("Update tip: Update and restart.");
            _ = controller.InstallUpdateAsync();

            // Queued: the click that asked is still being handled, and the tip's window is on its way out.
            DispatcherQueue.TryEnqueueGuarded(() =>
            {
                if (IsOpen && !closingForExit)
                {
                    ShowUpdateDialog();
                }
            });
            return;
        }

        AppLog.Info("Update tip: Download page.");
        OpenFromUpdateTip(snapshot?.Offer?.Release.PageUrl ?? controller.ReleasesPage);
    }

    /// <summary>
    /// "Later": the tip's X, or Esc while it shows. Today counts, and the tip comes back on the series' next reminder day;
    /// the search box gets the keyboard back when the panel is in front.
    /// </summary>
    /// <param name="how">How it was closed, for the log line ("Esc"); content-free.</param>
    private void LaterUpdateTip(string how)
    {
        EndUpdateTipActedOn();
        AppLog.Info($"Update tip: Later ({how}); it comes back on the next reminder day.");

        // A click on the X put the keyboard on the button, which is gone now: typing must search again. Only while the panel
        // is in front: a panel behind the app the user types in must not take the keyboard from it.
        if (IsOpen && openPopups == 0 && ForegroundHelper.IsForeground(hwnd))
        {
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>
    /// <i>Skip this version</i>: the update button stops being highlighted for the offered version and the tip stops
    /// suggesting it; a newer version starts a new series at day 1.
    /// </summary>
    private void SkipUpdateTip()
    {
        EndUpdateTipActedOn();
        controller.SkipOfferedUpdate(true);
        AppLog.Info("Update tip: Skip this version.");
    }

    /// <summary>A web link in the notes: today counts, and the link opens in the browser (<see cref="OpenFromUpdateTip"/>).</summary>
    /// <param name="link">The address.</param>
    private void OpenUpdateTipLink(Uri link)
    {
        EndUpdateTipActedOn();
        AppLog.Info("Update tip: a link in the release notes.");
        OpenFromUpdateTip(link);
    }

    /// <summary>
    /// Opens a web page from the tip: the panel gets out of the way first (it is always on top, and would stay in front of the
    /// browser), then the link opens from the thread pool, never inside the XAML event on the UI thread (CLAUDE.md §4: a
    /// shell start there can let WinUI re-enter from inside the click). Only http and https open
    /// (<c>AppController.OpenWebLink</c>).
    /// </summary>
    /// <param name="link">The address.</param>
    private void OpenFromUpdateTip(Uri link)
    {
        Dismiss(restoreFocus: false);
        _ = Task.Run(() =>
        {
            try
            {
                controller.OpenWebLink(link);
            }
            catch (Exception ex)
            {
                // Content-free: the reason Windows gave, never the address.
                AppLog.Warn($"Opening a link from the update tip failed: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// The tip closed. By its X: "Later" (<see cref="LaterUpdateTip"/>). From code: nothing more (the stage was cleared
    /// first). For any other reason while it showed: the tip is over, and its timer must not act on a closed tip.
    /// </summary>
    /// <param name="sender">The tip.</param>
    /// <param name="args">Why it closed.</param>
    private void UpdateTip_Closed(TeachingTip sender, TeachingTipClosedEventArgs args)
    {
        try
        {
            if (args.Reason == TeachingTipCloseReason.CloseButton)
            {
                LaterUpdateTip("its close button");
            }
            else if (updateTipStage is UpdateTipStage.Unseen or UpdateTipStage.Seen)
            {
                EndUpdateTip();
            }
        }
        catch (Exception ex)
        {
            // An event handler of a XAML control: nothing may escape into the dispatcher.
            AppLog.Warn($"Closing the update tip failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The free height over the panel on its monitor: from the top of the work area to the top of the window's content,
    /// in DIPs. The pin's tip measures its room with it (ClipboardFlyout.KeepOpenTip.cs).
    /// </summary>
    /// <returns>The room in DIPs; 0 when it cannot be measured.</returns>
    private double RoomAboveWindowDip()
    {
        var (workArea, scale) = MonitorLookup.FromWindow(hwnd);
        var (_, clientTop) = WindowInterop.GetClientOrigin(hwnd);
        return scale > 0 ? (clientTop - workArea.Top) / scale : 0;
    }

    /// <summary>
    /// Whether the mouse pointer is over the update button's open tooltip, wherever that tooltip is (over the button or
    /// under it while the update tip stands above). Used to tell a click on this tooltip from a click on any other
    /// (ClipboardFlyout.ToolTipKeyboard.cs).
    /// </summary>
    /// <remarks>
    /// The tooltip's place comes from XAML (its offset from the window content's origin, negative over the window) and
    /// is turned into screen pixels like the update dialog's (<c>UpdateDialog.Arrange</c>). Measured 2026-10-10 at 100 %:
    /// computed left 787, top 256, 231 × 32, against 784–1020 × 256–287 in a screenshot.
    /// </remarks>
    /// <returns><see langword="true"/> when the tooltip is open and the pointer is inside it.</returns>
    private bool IsPointerOverUpdateToolTip()
    {
        if (updateToolTip is not { IsOpen: true } tip || Root.XamlRoot is not { } root || ScreenPointer.Cursor() is not { } cursor)
        {
            return false;
        }

        try
        {
            double scale = root.RasterizationScale > 0 ? root.RasterizationScale : 1.0;
            var (clientLeft, clientTop) = WindowInterop.GetClientOrigin(hwnd);
            var origin = tip.TransformToVisual(null).TransformPoint(default);
            double left = clientLeft + (origin.X * scale);
            double top = clientTop + (origin.Y * scale);
            return cursor.X >= left && cursor.X < left + (tip.ActualWidth * scale)
                && cursor.Y >= top && cursor.Y < top + (tip.ActualHeight * scale);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // The tooltip left the tree between the click and here: it cannot be under the pointer any more.
            return false;
        }
    }

    /// <summary>
    /// Takes the tip off the screen for good and lets go of its timer, its window event and its content's events (the window
    /// is closing for the app's exit): a handler on a timer or on the window that refers to the window keeps it alive
    /// (CLAUDE.md §4). The pin's tip is not asked to come back.
    /// </summary>
    private void DisposeUpdateTip()
    {
        updateTipTimer?.Stop();
        updateTipStage = UpdateTipStage.None;
        if (UpdateTip.IsOpen)
        {
            try
            {
                UpdateTip.IsOpen = false;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                AppLog.Info($"Closing the update tip at exit failed ({ex.GetType().Name}).");
            }
        }

        SettleUpdateTip();
        if (updateTipTimer is { } timer)
        {
            timer.Tick -= UpdateTipTimer_Tick;
            updateTipTimer = null;
        }

        UpdateTipContent.ApproveRequested -= UpdateTipContent_ApproveRequested;
        UpdateTipContent.SkipRequested -= UpdateTipContent_SkipRequested;
        UpdateTipContent.NotesChanged -= UpdateTipContent_NotesChanged;
        UpdateTipContent.LinkRequested -= UpdateTipContent_LinkRequested;
    }
}
