namespace BetterClipboard.Core.Reports;

/// <summary>
/// The second copy of the user's answer about error reports (<see cref="Settings.AppSettings.ErrorReports"/>, CLAUDE.md
/// §2.86), kept in the encrypted history, so a question answered once is not asked again because the settings file lost the
/// answer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a copy.</b> A version from before error reports does not know the setting and drops it the first time it saves the
/// file. A stay on such a version (a development build's update button offers the latest release as the way back) lost the
/// answer, and the next version with reports asked again: the owner was asked twice on 2026-12-23. The history keeps a value
/// it does not know (<see cref="Storage.ClipStore.GetStateValue"/>), so older versions leave this one alone.
/// </para>
/// <para>
/// <b>Which one counts:</b> the settings file's, always. The copy follows it and is read only when the file has no answer at
/// all, so nothing the user or the installer chose since is ever undone by it.
/// </para>
/// <para>
/// <b>It goes with its history:</b> one that is set aside as unreadable takes the copy along, and the next start writes a new
/// one from the settings.
/// </para>
/// </remarks>
public static class ErrorReportAnswerCopy
{
    /// <summary>The state name the copy is kept under in the history. Frozen: a new name would ask everyone again who relies on it.</summary>
    public const string StateName = "error_reports.answer";

    /// <summary>The answer a start takes back into the settings before anything acts on it.</summary>
    /// <param name="stored">The settings file's answer.</param>
    /// <param name="settingsUnread">
    /// Whether the settings file could not be read (<see cref="Settings.SettingsStore.HasUnreadFile"/>). Nothing is taken back
    /// then: the file most likely holds the answer, and it counts as soon as it can be read.
    /// </param>
    /// <param name="copy">The copy; <see langword="null"/> or blank when the history has none.</param>
    /// <returns>
    /// The name to save (<see cref="ErrorReportChoice.Normalize"/>: an unknown one, a later version's, is "Don't send", which
    /// asks nothing either); <see langword="null"/> when the settings have an answer, or none was ever given.
    /// </returns>
    public static string? ToRestore(string? stored, bool settingsUnread, string? copy) =>
        settingsUnread || ErrorReportChoice.Parse(stored) != ErrorReportConsent.NotAsked ? null : ErrorReportChoice.Normalize(copy);

    /// <summary>What the copy has to become, so it says what the settings say.</summary>
    /// <param name="stored">The settings file's answer.</param>
    /// <param name="copy">The copy as it is; <see langword="null"/> when the history has none.</param>
    /// <returns>
    /// The name to write; <see langword="null"/> when the copy says it already, and while the settings have no answer: a lost
    /// answer must never erase the copy that brings it back.
    /// </returns>
    public static string? ToKeep(string? stored, string? copy) =>
        ErrorReportChoice.Normalize(stored) is { } answer && !string.Equals(answer, copy, StringComparison.Ordinal) ? answer : null;
}
