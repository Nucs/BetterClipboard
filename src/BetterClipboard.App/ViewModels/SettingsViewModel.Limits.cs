using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// The limits in Settings: the integrations' own in their cards (CLAUDE.md §2.62), one number per limit, 0 = unlimited, the
/// default (<see cref="ListLimit"/>), and how every limit that deletes something is held back until the window closes
/// (<see cref="PendingLimits"/>, CLAUDE.md §2.60). Each number is a <c>NumberBox</c> value, hence <see cref="double"/>; a box
/// cleared by hand reports NaN, which keeps the saved value.
/// </summary>
/// <remarks>
/// <b>Held back.</b> The history's three limits, the Cmd tab's kept commands and the three hidden lists delete the oldest
/// entries when they are lowered, and nothing brings those back. So a changed box only notes its number
/// (<see cref="HoldLimit"/>), a line under it says what it will delete, and <see cref="ApplyPendingLimits"/> saves all of them
/// in one change once the window has closed. A box put back to the saved number is no change. ShareX's and the Snipping tab's
/// catch-up limits delete nothing and are saved at once, like every other setting.
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>
    /// How long a box must rest before what its limit would delete is counted: the arrows change it several times a second,
    /// and a count reads the whole history once.
    /// </summary>
    private static readonly TimeSpan LimitPreviewDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>The limits changed in this window and not applied yet. UI thread only.</summary>
    private PendingLimits pendingLimits = PendingLimits.None;

    /// <summary>Tells the newest count of <see cref="RefreshPendingNotesAsync"/> from the ones it overtook. UI thread only.</summary>
    private int pendingNotesVersion;

    /// <summary>See <see cref="AppSettings.MaxShareXCatchUp"/>: most screenshots ShareX's catch-up imports (0 = all).</summary>
    [ObservableProperty]
    public partial double MaxShareXCatchUp { get; set; }

    /// <summary>See <see cref="AppSettings.MaxScreenshotsCatchUp"/>: most screenshots the Screenshots folder's catch-up imports (0 = all).</summary>
    [ObservableProperty]
    public partial double MaxScreenshotsCatchUp { get; set; }

    /// <summary>See <see cref="AppSettings.MaxHiddenEverythingPicks"/>: most files the Everything tab keeps hidden (0 = no limit).</summary>
    [ObservableProperty]
    public partial double MaxHiddenEverythingPicks { get; set; }

    /// <summary>See <see cref="AppSettings.MaxHiddenPowerShellCommands"/>: most commands the Pwsh tab keeps hidden (0 = no limit).</summary>
    [ObservableProperty]
    public partial double MaxHiddenPowerShellCommands { get; set; }

    /// <summary>See <see cref="AppSettings.MaxKeptCmdCommands"/>: most commands the Cmd tab keeps (0 = no limit).</summary>
    [ObservableProperty]
    public partial double MaxKeptCmdCommands { get; set; }

    /// <summary>See <see cref="AppSettings.MaxHiddenCmdCommands"/>: most commands the Cmd tab keeps hidden (0 = no limit).</summary>
    [ObservableProperty]
    public partial double MaxHiddenCmdCommands { get; set; }

    /// <summary>What the changed <em>Maximum items</em> will delete when Settings closes (<see cref="HistoryLimitsText.PendingNote"/>).</summary>
    [ObservableProperty]
    public partial string MaxItemsPending { get; set; } = string.Empty;

    /// <summary>What the changed <em>Keep items for (days)</em> will delete when Settings closes.</summary>
    [ObservableProperty]
    public partial string RetentionDaysPending { get; set; } = string.Empty;

    /// <summary>What the changed <em>History size budget (MB)</em> will delete when Settings closes.</summary>
    [ObservableProperty]
    public partial string MaxTotalSizePending { get; set; } = string.Empty;

    /// <summary>Whether <em>Maximum items</em> was changed and applies when Settings closes (its line shows only then).</summary>
    [ObservableProperty]
    public partial bool IsMaxItemsPending { get; set; }

    /// <summary>Whether <em>Keep items for (days)</em> was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsRetentionDaysPending { get; set; }

    /// <summary>Whether <em>History size budget (MB)</em> was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsMaxTotalSizePending { get; set; }

    /// <summary>Whether the Cmd tab's limit of kept commands was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsMaxKeptCmdPending { get; set; }

    /// <summary>Whether the Cmd tab's limit of hidden commands was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsMaxHiddenCmdPending { get; set; }

    /// <summary>Whether the Pwsh tab's limit of hidden commands was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsMaxHiddenPowerShellPending { get; set; }

    /// <summary>Whether the Everything tab's limit of hidden files was changed and applies when Settings closes.</summary>
    [ObservableProperty]
    public partial bool IsMaxHiddenEverythingPending { get; set; }

    /// <summary>
    /// Copies the limits of a settings snapshot into the boxes (called by <see cref="Load"/>, which mutes saving). A limit that
    /// is still pending keeps the number the user gave it: another setting saved meanwhile must not put it back.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void LoadLimits(AppSettings settings)
    {
        // A limit can also change under the window (another program's edit is not followed, but a later one of ours may be):
        // what equals the settings now is no change any more.
        pendingLimits = pendingLimits.Against(settings);
        MaxItems = pendingLimits.MaxItems ?? settings.MaxItems;
        RetentionDays = pendingLimits.RetentionDays ?? settings.RetentionDays;
        MaxTotalSizeMB = pendingLimits.MaxTotalSizeMB ?? settings.MaxTotalSizeMB;
        MaxShareXCatchUp = settings.MaxShareXCatchUp;
        MaxScreenshotsCatchUp = settings.MaxScreenshotsCatchUp;
        MaxHiddenEverythingPicks = pendingLimits.MaxHiddenEverythingPicks ?? settings.MaxHiddenEverythingPicks;
        MaxHiddenPowerShellCommands = pendingLimits.MaxHiddenPowerShellCommands ?? settings.MaxHiddenPowerShellCommands;
        MaxKeptCmdCommands = pendingLimits.MaxKeptCmdCommands ?? settings.MaxKeptCmdCommands;
        MaxHiddenCmdCommands = pendingLimits.MaxHiddenCmdCommands ?? settings.MaxHiddenCmdCommands;
        ShowPendingLimits();
    }

    /// <summary>
    /// A box's value as a stored limit: <see langword="null"/> for NaN (the box cleared by hand: the saved value stays),
    /// else rounded to a whole number that is not negative. The box keeps it below its own maximum.
    /// </summary>
    /// <param name="value">The box's value.</param>
    /// <returns>The limit to store, or <see langword="null"/> to store nothing.</returns>
    private static int? LimitOf(double value) =>
        double.IsNaN(value) ? null : (int)Math.Clamp(Math.Round(value), 0, int.MaxValue);

    /// <summary>Notes a limit that deletes something until the window closes (see the class remarks); loading notes nothing.</summary>
    /// <param name="value">The box's new value.</param>
    /// <param name="change">Puts the new number into the pending limits.</param>
    private void HoldLimit(double value, Func<PendingLimits, int, PendingLimits> change)
    {
        if (loading || LimitOf(value) is not { } limit)
        {
            return;
        }

        pendingLimits = change(pendingLimits, limit).Against(controller.Settings.Current);
        ShowPendingLimits();
    }

    /// <summary>Shows the line under every changed box and hides the others; what each will delete follows once it is counted.</summary>
    private void ShowPendingLimits()
    {
        IsMaxItemsPending = pendingLimits.MaxItems is not null;
        IsRetentionDaysPending = pendingLimits.RetentionDays is not null;
        IsMaxTotalSizePending = pendingLimits.MaxTotalSizeMB is not null;
        IsMaxKeptCmdPending = pendingLimits.MaxKeptCmdCommands is not null;
        IsMaxHiddenCmdPending = pendingLimits.MaxHiddenCmdCommands is not null;
        IsMaxHiddenPowerShellPending = pendingLimits.MaxHiddenPowerShellCommands is not null;
        IsMaxHiddenEverythingPending = pendingLimits.MaxHiddenEverythingPicks is not null;

        // A line that goes takes its count with it: the next change starts from the plain words, not from an old number.
        MaxItemsPending = IsMaxItemsPending ? MaxItemsPending : string.Empty;
        RetentionDaysPending = IsRetentionDaysPending ? RetentionDaysPending : string.Empty;
        MaxTotalSizePending = IsMaxTotalSizePending ? MaxTotalSizePending : string.Empty;
        _ = RefreshPendingNotesAsync();
    }

    /// <summary>
    /// Counts what each changed limit of the history would delete now, and words the line under its box. Each limit is counted
    /// alone: the line belongs to one box. Called when a box changes and when the history did.
    /// </summary>
    /// <returns>A task completing when the lines are worded, or a newer count took over; failures are logged, never thrown.</returns>
    private async Task RefreshPendingNotesAsync()
    {
        int version = ++pendingNotesVersion;
        if (pendingLimits is { MaxItems: null, RetentionDays: null, MaxTotalSizeMB: null })
        {
            return;
        }

        try
        {
            // A line that shows a count already keeps it until the next one is there, or it would flicker at every step.
            var counted = pendingLimits;
            string plain = HistoryLimitsText.PendingNote(null);
            MaxItemsPending = MaxItemsPending.Length > 0 ? MaxItemsPending : plain;
            RetentionDaysPending = RetentionDaysPending.Length > 0 ? RetentionDaysPending : plain;
            MaxTotalSizePending = MaxTotalSizePending.Length > 0 ? MaxTotalSizePending : plain;
            await Task.Delay(LimitPreviewDelay);
            if (version != pendingNotesVersion)
            {
                return;
            }

            var history = controller.History;
            var byItems = counted.MaxItems is { } items ? await history.PreviewRetentionAsync(new RetentionPolicy(items, null, 0)) : null;
            var byAge = counted.RetentionDays is { } days ? await history.PreviewRetentionAsync(new RetentionPolicy(0, days > 0 ? TimeSpan.FromDays(days) : null, 0)) : null;
            var bySize = counted.MaxTotalSizeMB is { } size ? await history.PreviewRetentionAsync(new RetentionPolicy(0, null, size * 1024L * 1024L)) : null;
            if (version != pendingNotesVersion)
            {
                return;
            }

            MaxItemsPending = HistoryLimitsText.PendingNote(byItems);
            RetentionDaysPending = HistoryLimitsText.PendingNote(byAge);
            MaxTotalSizePending = HistoryLimitsText.PendingNote(bySize);
        }
        catch (Exception ex)
        {
            // A history closing under the window (exit): the line still says when the change applies.
            AppLog.Warn($"Counting what a changed limit would delete failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Applies the limits changed in this window, in one settings change: the window has closed. What they delete is deleted
    /// right after it (<c>AppController.OnSettingsChanged</c>); when the whole app is closing, the next start does it.
    /// </summary>
    private void ApplyPendingLimits()
    {
        // No count may touch the closed window's properties any more.
        pendingNotesVersion++;
        var changes = pendingLimits;
        pendingLimits = PendingLimits.None;
        if (changes.IsEmpty)
        {
            return;
        }

        // Numbers only. Until 2026-12-22 a limit that deleted most of a history left no line that said so.
        AppLog.Info($"Limits changed in Settings apply now that it is closed: {changes.Describe(controller.Settings.Current)}.");
        Update(changes.ApplyTo);
    }

    /// <summary>Persists the change; the next catch-up of ShareX's folders follows it.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxShareXCatchUpChanged(double value)
    {
        if (LimitOf(value) is { } limit)
        {
            Update(s => s with { MaxShareXCatchUp = limit });
        }
    }

    /// <summary>Persists the change; the next catch-up of the Screenshots folder follows it.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxScreenshotsCatchUpChanged(double value)
    {
        if (LimitOf(value) is { } limit)
        {
            Update(s => s with { MaxScreenshotsCatchUp = limit });
        }
    }

    /// <summary>Holds the change until Settings closes; a lower number then deletes the items used longest ago.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxItemsChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxItems = limit });

    /// <summary>Holds the change until Settings closes; a lower number then deletes the items not used for so long.</summary>
    /// <param name="value">New value.</param>
    partial void OnRetentionDaysChanged(double value) => HoldLimit(value, (limits, limit) => limits with { RetentionDays = limit });

    /// <summary>Holds the change until Settings closes; a smaller budget then deletes the items used longest ago.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxTotalSizeMBChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxTotalSizeMB = limit });

    /// <summary>Holds the change until Settings closes; a lowered number then shows the oldest hidden files again (<c>AppController.Limits.cs</c>).</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxHiddenEverythingPicksChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxHiddenEverythingPicks = limit });

    /// <summary>Holds the change until Settings closes; a lowered number then shows the oldest hidden commands again.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxHiddenPowerShellCommandsChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxHiddenPowerShellCommands = limit });

    /// <summary>Holds the change until Settings closes; a lowered number then deletes the commands seen longest ago.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxKeptCmdCommandsChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxKeptCmdCommands = limit });

    /// <summary>Holds the change until Settings closes; a lowered number then shows the oldest hidden commands again.</summary>
    /// <param name="value">New value.</param>
    partial void OnMaxHiddenCmdCommandsChanged(double value) => HoldLimit(value, (limits, limit) => limits with { MaxHiddenCmdCommands = limit });
}
