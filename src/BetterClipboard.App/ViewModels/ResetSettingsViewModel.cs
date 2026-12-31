using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// The dialog of Settings › App › Reset all settings (CLAUDE.md §2.97; the owner's choice of 2026-12-31, "Old and new values"): every
/// setting that goes back with its old and its new value, the settings that stay because their defaults can delete something, the
/// box that lets those go back too, what that deletes, and the reset itself (<see cref="SettingsReset"/>).
/// </summary>
/// <remarks>
/// UI thread only. Works on the settings of the moment it was made; the reset itself reads the settings again, so a change from the
/// tray while the dialog shows is judged by the rules too. What the box would delete is counted on the pool as soon as the dialog
/// opens, so the number is usually there before the user ticks it.
/// </remarks>
public sealed partial class ResetSettingsViewModel : ObservableObject
{
    private readonly AppController controller;

    /// <summary>The settings when the dialog opened: what the list compares with the defaults.</summary>
    private readonly AppSettings now;

    /// <summary>What they become with the box ticked, for the words about what is deleted.</summary>
    private readonly AppSettings ticked;

    /// <summary>What the new limits delete from the history; <see langword="null"/> until counted.</summary>
    private RetentionPreview? history;

    /// <summary>How many temporary pictures go at the next start; <see langword="null"/> until counted.</summary>
    private int? pictures;

    /// <summary>Creates the dialog's model; call <see cref="CountAsync"/> once the dialog shows.</summary>
    /// <param name="controller">App controller (the settings, the history, the default font).</param>
    /// <exception cref="ArgumentNullException"><paramref name="controller"/> is <see langword="null"/>.</exception>
    public ResetSettingsViewModel(AppController controller)
    {
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        now = controller.Settings.Current;
        ticked = SettingsReset.Apply(now, deleteToo: true, AppController.IsStoreEdition);
        var plan = SettingsReset.Plan(now, controller.CopiedTextFonts.DefaultFamily, AppController.IsStoreEdition);
        Changes = [.. plan.Changes.Select(change => new ResetChangeViewModel(change, waits: false))];
        Deleting = [.. plan.Deleting.Select(change => new ResetChangeViewModel(change, waits: true))];
        Intro = SettingsResetText.Intro();
        Refresh();
    }

    /// <summary>What stays, and where the settings of now go.</summary>
    public string Intro { get; }

    /// <summary>The settings that go back, in the page's order.</summary>
    public IReadOnlyList<ResetChangeViewModel> Changes { get; }

    /// <summary>The settings that go back only with the box ticked, because their defaults can delete something.</summary>
    public IReadOnlyList<ResetChangeViewModel> Deleting { get; }

    /// <summary>Whether there is nothing to reset, so that no dialog should open.</summary>
    public bool IsEmpty => Changes.Count == 0 && Deleting.Count == 0;

    /// <summary>Whether the list of changes has a line. Without one the dialog is about the box alone.</summary>
    public bool HasChanges => Changes.Count > 0;

    /// <summary>
    /// Whether the box is there at all. The owner's own words for it: "another option is checkbox of delete data which is unchecked";
    /// a reset that cannot delete anything shows none.
    /// </summary>
    public bool HasDeleting => Deleting.Count > 0;

    /// <summary>
    /// The box <em>Delete data too</em>. Unticked whenever the dialog opens, whatever was chosen the last time: a loss is agreed to
    /// anew each time.
    /// </summary>
    [ObservableProperty]
    public partial bool DeleteToo { get; set; }

    /// <summary>The line under the box: why those settings stay, or what is deleted and when (<see cref="SettingsResetText"/>).</summary>
    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>
    /// The note as it reads with the box ticked, whatever the box is now: the view keeps its place from the start, so that the click
    /// on the box moves nothing.
    /// </summary>
    [ObservableProperty]
    public partial string TickedNote { get; set; } = string.Empty;

    /// <summary>The button's text: how many settings go back, or how many items are deleted.</summary>
    [ObservableProperty]
    public partial string PrimaryText { get; set; } = string.Empty;

    /// <summary>
    /// Whether the button may be pressed: something changes, and with the box ticked, what is deleted is known. Nobody can agree to
    /// a number they were not shown.
    /// </summary>
    [ObservableProperty]
    public partial bool CanReset { get; set; }

    /// <summary>Why nothing was reset, or why the loss could not be counted; empty while all is well.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = string.Empty;

    /// <summary>What the reset did; <see langword="null"/> until <see cref="Reset"/> succeeded.</summary>
    public SettingsResetResult? Result { get; private set; }

    /// <summary>
    /// Counts what the box would delete, on the pool. Nothing to do when it can delete nothing. A failure shows in
    /// <see cref="Error"/> and keeps the button off while the box is ticked; the reset without it still works.
    /// </summary>
    /// <returns>A task completing when the words follow the numbers; never faults.</returns>
    public async Task CountAsync()
    {
        if (!HasDeleting)
        {
            return;
        }

        try
        {
            // The whole new policy at once, as the prune applies it when Settings closes. Without a tighter limit there is nothing
            // to count, and the history is not read.
            var counted = PendingLimits.Tighter(now, ticked).IsEmpty
                ? new RetentionPreview(0, 0)
                : await controller.History.PreviewRetentionAsync(CaptureRules.FromSettings(ticked).Retention);
            string folder = controller.TempImagesFolder;
            int expired = ticked.TempImageDays < now.TempImageDays
                ? await Task.Run(() => TempImageFiles.CountExpired(folder, DateTimeOffset.UtcNow, ticked.TempImageDays))
                : 0;
            (history, pictures) = (counted, expired);
        }
        catch (Exception ex)
        {
            // A damaged history, or one that closes under the dialog (exit).
            AppLog.Warn($"Counting what a reset would delete failed: {ex.Message}");
            Error = UiText.Format($"Could not read what is stored: {ex.Message}");
        }

        Refresh();
    }

    /// <summary>
    /// Archives the settings and resets them (<see cref="SettingsReset.Run"/>). When the archive cannot be written nothing changes,
    /// and <see cref="Error"/> says so: the dialog then stays open.
    /// </summary>
    /// <returns><see langword="true"/> once reset (<see cref="Result"/> has the outcome); <see langword="false"/> when nothing was changed.</returns>
    public bool Reset()
    {
        Error = string.Empty;
        try
        {
            Result = SettingsReset.Run(controller.Settings, DeleteToo, DateTimeOffset.Now, AppController.IsStoreEdition);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Warn($"Nothing was reset: {ex.Message}");
            Error = SettingsResetText.NothingToReset(unread: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Nothing was reset, the settings could not be archived ({ex.GetType().Name}: {ex.Message}).");
            Error = SettingsResetText.Failed(ex.Message);
        }

        return false;
    }

    /// <summary>The box was ticked or unticked: the note and the button follow at once.</summary>
    /// <param name="value">New value.</param>
    partial void OnDeleteTooChanged(bool value) => Refresh();

    /// <summary>Words the note and the button for the box as it is and the numbers known so far.</summary>
    private void Refresh()
    {
        TickedNote = HasDeleting ? SettingsResetText.Ticked(now, ticked, history, pictures) : string.Empty;
        Note = !HasDeleting ? string.Empty
            : DeleteToo ? TickedNote
            : SettingsResetText.Unticked(Deleting.Count);
        int settings = Changes.Count + (DeleteToo ? Deleting.Count : 0);
        PrimaryText = SettingsResetText.Button(settings, DeleteToo ? history?.Items ?? 0 : 0);
        CanReset = settings > 0 && (!DeleteToo || history is not null);
    }
}

/// <summary>One line of the reset's dialog: a setting, what it is, and what it becomes.</summary>
/// <param name="change">The change.</param>
/// <param name="waits">Whether it waits for the box <em>Delete data too</em>, and stands under it.</param>
public sealed class ResetChangeViewModel(SettingsResetChange change, bool waits)
{
    /// <summary>
    /// The title's margin: one that waits for the box starts where the box's own words start. Only the title moves, so the values stay
    /// under those of the other list.
    /// </summary>
    public Thickness TitleMargin { get; } = new(waits ? 15 : 0, 0, 0, 0);

    /// <summary>The setting's title.</summary>
    public string Name { get; } = change.Name;

    /// <summary>What it is now.</summary>
    public string Before { get; } = change.Before;

    /// <summary>What it becomes.</summary>
    public string After { get; } = change.After;

    /// <summary>The whole line for a screen reader, which would otherwise read four pieces, one of them an arrow.</summary>
    public string Spoken { get; } = SettingsResetText.Spoken(change);
}
