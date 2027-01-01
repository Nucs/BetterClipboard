using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The words of Settings' reset of all settings (CLAUDE.md §2.97, <see cref="SettingsReset"/>): what stays, what the box
/// <em>Delete data too</em> means unticked and ticked, what the button is about to do, and what was done. Pure, so every wording
/// is unit-tested.
/// </summary>
public static class SettingsResetText
{
    /// <summary>
    /// The settings on the page that a reset leaves alone, by the titles of their cards (<see cref="SettingsReset.Kept"/> has the
    /// reasons): whoever expects them to go back must not have to find out afterwards.
    /// </summary>
    /// <returns>The titles in the interface language, in the page's order.</returns>
    public static IReadOnlyList<string> Staying() =>
    [
        UiText.Translate("Pause capturing"),
        UiText.Translate("Error reports"),
        UiText.Translate("Ignored apps"),
        UiText.Translate("Language"),
        UiText.Translate("Start with Windows"),
    ];

    /// <summary>The dialog's first lines: the copies stay, five settings stay, and the settings of now are archived.</summary>
    /// <returns>Three sentences on one line.</returns>
    public static string Intro() => UiText.JoinSentences(
    [
        UiText.Translate("Everything you copied stays, with pins, groups and titles."),
        UiText.Format($"These settings stay as they are: {string.Join(UiText.Translate(", "), Staying())}."),
        UiText.Translate("The settings you have now are archived in the data folder first, in a file that is kept for good."),
    ]);

    /// <summary>The line under <em>Delete data too</em> while it is not ticked: what the settings above it do then, and why.</summary>
    /// <param name="settings">How many settings wait for the box (<see cref="SettingsResetPlan.Deleting"/>).</param>
    /// <returns>The line.</returns>
    public static string Unticked(int settings) => UiText.Plural(
        settings,
        $"Unticked, this setting stays as it is, because its default can delete something.",
        $"Unticked, these {settings:N0} settings stay as they are, because their defaults can delete something.");

    /// <summary>
    /// The line under <em>Delete data too</em> once it is ticked: everything that goes, and when. Never empty while a setting can
    /// delete: "nothing yet" is an answer too, and no answer would look like a box that does nothing.
    /// </summary>
    /// <param name="now">The settings in effect.</param>
    /// <param name="next">The settings after a reset with the box ticked (<see cref="SettingsReset.Apply(AppSettings, bool, bool)"/>).</param>
    /// <param name="history">
    /// What the new limits delete from the history right away (<see cref="ClipStore.PreviewPrune"/>); <see langword="null"/> while
    /// it is not counted yet.
    /// </param>
    /// <param name="pictures">
    /// How many temporary pictures go (<see cref="Content.TempImageFiles.CountExpired"/>); <see langword="null"/> while they are not
    /// counted yet.
    /// </param>
    /// <returns>One sentence for each kind of loss, on one line; empty when no setting can delete.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="now"/> or <paramref name="next"/> is <see langword="null"/>.</exception>
    public static string Ticked(AppSettings now, AppSettings next, RetentionPreview? history, int? pictures)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(next);
        var limits = PendingLimits.Tighter(now, next);
        bool fewerDays = next.TempImageDays < now.TempImageDays;
        var sentences = new List<string>(3);
        if ((!limits.IsEmpty && history is null) || (fewerDays && pictures is null))
        {
            sentences.Add(UiText.Translate("Counting what this deletes…"));
        }

        if (!limits.IsEmpty && history is not null)
        {
            sentences.Add(HistorySentence(limits, history));
        }

        if (SettingsReset.RecordsLess(now, next))
        {
            sentences.Add(UiText.Translate("When you copy something again, the copy you already have loses the formats that the new settings do not record."));
        }

        if (fewerDays && pictures is { } count)
        {
            sentences.Add(count > 0
                ? UiText.Plural(
                    count,
                    $"{count:N0} temporary picture is deleted the next time BetterClipboard starts.",
                    $"{count:N0} temporary pictures are deleted the next time BetterClipboard starts.")
                : UiText.Plural(
                    next.TempImageDays,
                    $"Temporary pictures are deleted after {next.TempImageDays:N0} day.",
                    $"Temporary pictures are deleted after {next.TempImageDays:N0} days."));
        }

        return UiText.JoinSentences(sentences);
    }

    /// <summary>
    /// The button that resets: how many settings go back, or, once it deletes from the history, how much: whoever clicks must
    /// have read that word.
    /// </summary>
    /// <param name="settings">How many settings go back with the box as it is.</param>
    /// <param name="items">How many items of the history that deletes; 0 for none, or while the box is not ticked.</param>
    /// <returns>The button's text.</returns>
    public static string Button(int settings, long items) => items > 0
        ? UiText.Plural(items, $"Reset and delete {items:N0} item", $"Reset and delete {items:N0} items")
        : UiText.Plural(settings, $"Reset {settings:N0} setting", $"Reset {settings:N0} settings");

    /// <summary>The line on the card once a reset is done: where the settings from before are.</summary>
    /// <param name="settings">How many settings went back.</param>
    /// <param name="archive">The archive's file name, without its folder: the card above names that.</param>
    /// <returns>The line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="archive"/> is <see langword="null"/>.</exception>
    public static string Done(int settings, string archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return UiText.Plural(
            settings,
            $"{settings:N0} setting was reset. The settings you had are archived in the data folder: {archive}",
            $"{settings:N0} settings were reset. The settings you had are archived in the data folder: {archive}");
    }

    /// <summary>The dialog's error line: without an archive nothing is reset, and this says so first.</summary>
    /// <param name="reason">Windows' reason, in its own words.</param>
    /// <returns>The line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reason"/> is <see langword="null"/>.</exception>
    public static string Failed(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return UiText.Format($"Nothing was reset, because your settings could not be archived: {reason}");
    }

    /// <summary>The line on the card in place of a dialog that would have nothing to show.</summary>
    /// <param name="unread">
    /// Whether the user's settings were never read (<see cref="SettingsStore.HasUnreadFile"/>): the defaults apply then, but
    /// "at its default" would be wrong about the user's own.
    /// </param>
    /// <returns>The line.</returns>
    public static string NothingToReset(bool unread) => unread
        ? UiText.Translate("Your settings could not be read yet, so there is nothing to reset.")
        : UiText.Translate("Every setting is at its default already.");

    /// <summary>What a screen reader says for a line of the dialog, whose arrow is a picture.</summary>
    /// <param name="change">The line.</param>
    /// <returns>The words.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="change"/> is <see langword="null"/>.</exception>
    public static string Spoken(SettingsResetChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return UiText.Format($"{change.Name}: from {change.Before} to {change.After}");
    }

    /// <summary>What the tighter limits delete, now or later.</summary>
    /// <param name="limits">The limits that keep less than before.</param>
    /// <param name="history">What they delete from the history right away.</param>
    /// <returns>The sentence.</returns>
    private static string HistorySentence(PendingLimits limits, RetentionPreview history)
    {
        if (history is { Items: > 0 and var items, Bytes: var bytes })
        {
            // Not at the click: like every limit changed in Settings (CLAUDE.md §2.60), so there is still time to change it back.
            var size = ByteSizeText.Format(bytes);
            return UiText.Plural(
                items,
                $"When you close Settings, the {items:N0} item used longest ago is deleted ({size}).",
                $"When you close Settings, the {items:N0} items used longest ago are deleted ({size}).");
        }

        // The budget is the one limit whose default is a number. Should another get one, its box's own line still says when.
        return limits is { MaxTotalSizeMB: { } budget, MaxItems: null, RetentionDays: null }
            ? UiText.Format($"Nothing is deleted yet. Once your history is larger than {ByteSizeText.Format(budget * 1024L * 1024L)}, the items used longest ago go.")
            : HistoryLimitsText.PendingNote(null);
    }
}
