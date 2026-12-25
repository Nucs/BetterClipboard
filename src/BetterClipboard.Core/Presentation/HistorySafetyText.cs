using System.ComponentModel;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Security;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The words for the rare moments in which BetterClipboard's own files are not usable: a start that waits for one, a damaged
/// history and its repair, a copy that could not be kept (CLAUDE.md §2.88, §2.89). Pure, so every wording is unit-tested.
/// </summary>
/// <remarks>
/// Every message says what happens to the user's things and what, if anything, they can do. Notifications keep to the room of
/// a Windows 11 toast: two lines of title and four of text (<see cref="HistoryLimitsText"/>'s remarks have the
/// measurements), and tooltips to the 127 characters Windows takes.
/// </remarks>
public static class HistorySafetyText
{
    /// <summary>The most characters of a tray icon's tooltip Windows shows (<c>szTip</c> holds 128 with its NUL).</summary>
    public const int MaxTooltip = 127;

    /// <summary>
    /// U+200E LEFT-TO-RIGHT MARK: invisible, and a left-to-right letter to whatever orders a line, so the punctuation between
    /// it and a word stays with the word.
    /// </summary>
    private const char LeftToRightMark = '\u200E';

    /// <summary>The tray icon's tooltip while a start waits.</summary>
    /// <param name="wait">What it waits for.</param>
    /// <returns>At most <see cref="MaxTooltip"/> characters in every shipped language (tested).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="wait"/> is <see langword="null"/>.</exception>
    public static string WaitTooltip(StartWait wait)
    {
        ArgumentNullException.ThrowIfNull(wait);
        return wait.Kind switch
        {
            StartWaitKind.Settings => UiText.Translate("BetterClipboard is waiting: another program is using its settings"),
            StartWaitKind.History => UiText.Translate("BetterClipboard is waiting: another program is using its history"),
            StartWaitKind.Room => UiText.Translate("BetterClipboard is waiting for free space on the drive"),
            _ => UiText.Format($"BetterClipboard is repairing its history ({HistoryLimitsText.PercentText(Math.Clamp(wait.Progress, 0, 1) * 100)} %)"),
        };
    }

    /// <summary>The notification that says why BetterClipboard has not started yet, and that it does so by itself.</summary>
    /// <param name="wait">What the start waits for.</param>
    /// <returns>The title and the text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="wait"/> is <see langword="null"/>.</exception>
    public static (string Title, string Text) WaitNotification(StartWait wait)
    {
        ArgumentNullException.ThrowIfNull(wait);
        return wait.Kind switch
        {
            StartWaitKind.Settings => (
                UiText.Translate("BetterClipboard is waiting"),
                UiText.Translate("Another program is using its settings file. BetterClipboard starts once the file is free, or after 5 minutes with default settings.")),
            StartWaitKind.History => (
                UiText.Translate("BetterClipboard is waiting"),
                UiText.Translate("Another program is using its history. BetterClipboard starts by itself once the history is free.")),
            StartWaitKind.Room => (
                UiText.Translate("BetterClipboard needs free space"),
                wait.NeededBytes is { } needed
                    ? UiText.Format($"Part of your history is damaged. Repairing it needs {ByteSizeText.Format(needed)} of free space. BetterClipboard starts once there is room.")
                    : UiText.Translate("The drive with your history is full. BetterClipboard starts once there is room.")),
            _ => (
                UiText.Translate("Repairing your clipboard history"),
                UiText.Translate("Part of its file is damaged. What can still be read is saved, then BetterClipboard starts.")),
        };
    }

    /// <summary>
    /// The notification after the wait for the settings ended without them: the defaults apply for now, and the user's own
    /// settings are safe.
    /// </summary>
    /// <returns>The title and the text.</returns>
    public static (string Title, string Text) DefaultSettingsInUse() => (
        UiText.Translate("Your settings could not be read"),
        UiText.Translate("Another program is using settings.json. Capture stays paused until BetterClipboard can read your settings."));

    /// <summary>
    /// The notification after changed settings could not be saved for minutes (<see cref="Settings.SettingsSaveRetry"/>): they
    /// apply, but the next start would not know them, unless a later save works.
    /// </summary>
    /// <param name="failure">Why they could not be written.</param>
    /// <returns>The title and the text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="failure"/> is <see langword="null"/>.</exception>
    public static (string Title, string Text) SettingsNotSaved(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return (
            UiText.Translate("Your settings are not saved"),
            HistoryFailure.KindOf(failure) == HistoryFailureKind.DriveFull
                ? UiText.Translate("The drive is full. Your changes apply until BetterClipboard closes. Once there is room, the next change saves them.")
                : UiText.Translate("settings.json cannot be written. Your changes apply until BetterClipboard closes. The next change tries to save them again."));
    }

    /// <summary>
    /// The notification after a damaged history was repaired: what was saved, that some items lack details now (a card without
    /// its app would otherwise look like a fault of its own), and that the damaged file was not thrown away.
    /// </summary>
    /// <param name="result">What the repair saved and lost.</param>
    /// <returns>The title and the text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="result"/> is <see langword="null"/>.</exception>
    public static (string Title, string Text) Repaired(HistoryRepairResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return (
            UiText.Translate("Your clipboard history was repaired"),
            result switch
            {
                { Lost: > 0 } or { PromptsLost: > 0 } or { LostIsMinimum: true } or { ListsIncomplete: true } =>
                    UiText.Format($"Part of its file was damaged. Items saved: {result.Saved:N0}. Items lost: {result.Lost:N0}. The damaged file is kept: see Settings › Privacy."),
                { Reduced: > 0 } => UiText.Translate("Part of its file was damaged. Every item was saved, some without details such as their app."),
                _ => UiText.Translate("Part of its file was damaged. Every item was saved."),
            });
    }

    /// <summary>The notification after a history that could not be opened at all was set aside and a new one began.</summary>
    /// <returns>The title and the text.</returns>
    public static (string Title, string Text) SetAside() => (
        UiText.Translate("A new clipboard history was started"),
        UiText.Translate("The old one could not be opened on this PC. It was not deleted: Settings › Privacy says where it is."));

    /// <summary>The notification that something could not be kept, or not be repaired.</summary>
    /// <param name="trouble">What went wrong.</param>
    /// <returns>The title and the text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="trouble"/> is <see langword="null"/>.</exception>
    public static (string Title, string Text) Trouble(HistoryTrouble trouble)
    {
        ArgumentNullException.ThrowIfNull(trouble);
        if (!trouble.CopyLost)
        {
            return (
                UiText.Translate("Your clipboard history is damaged"),
                trouble.NeededBytes is { } needed
                    ? UiText.Format($"Repairing it needs {ByteSizeText.Format(needed)} of free space on the drive. BetterClipboard tries again at its next start.")
                    : UiText.Translate("It could not be repaired now. BetterClipboard tries again at its next start."));
        }

        return (
            UiText.Translate("A copy was not kept"),
            trouble.Kind switch
            {
                HistoryFailureKind.DriveFull => UiText.Translate("The drive with your clipboard history is full. Copies are kept again once there is room."),
                HistoryFailureKind.Held => UiText.Translate("Another program is using the history's file. Copies are kept again once it is free."),
                _ => UiText.Translate("The history's file could not be written. BetterClipboard's log has the details."),
            });
    }

    /// <summary>
    /// The reasons BetterClipboard words itself when a start fails for good, which the box shows in the interface language
    /// (<see cref="StartFailed"/>).
    /// </summary>
    public static IReadOnlyList<string> StartFailureTemplates { get; } = [.. ClipStore.MessageTemplates, .. MachineBinding.MessageTemplates];

    /// <summary>The message box of a start by hand that failed for good: the reason, and where the details are.</summary>
    /// <remarks>
    /// The reason is the innermost error's, since what wraps it says only that the start failed, which the title says already.
    /// BetterClipboard's own reasons are shown in the interface language (<see cref="StartFailureTemplates"/>), .NET's as they
    /// come. An error of a Windows call gets Windows' words for it: the message BetterClipboard gives such an error names the
    /// call ("AddClipboardFormatListener failed."), which only helps in the log. In a language written right to left the box
    /// reads that way too, so words from outside the catalogs carry marks that keep their own direction.
    /// </remarks>
    /// <param name="failure">What ended the start.</param>
    /// <param name="logDirectory">The folder of the log.</param>
    /// <returns>The title and the text.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static (string Title, string Text) StartFailed(Exception failure, string logDirectory)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(logDirectory);
        var innermost = failure.GetBaseException();

        // Error 0 is "The operation completed successfully.", which would explain nothing: then the error's own words stay.
        string reason = innermost is Win32Exception { NativeErrorCode: not 0 } windows
            ? new Win32Exception(windows.NativeErrorCode).Message
            : UiText.TranslateFormatted(innermost.Message, StartFailureTemplates);
        if (UiText.Current.IsRightToLeft && !UiText.HoldsRightToLeftText(reason))
        {
            // Without the marks the full stop of an English sentence lands in front of its last line. They go round every word
            // and not round the sentence, because Windows orders each line it wraps on its own, wherever the line breaks.
            reason = Regex.Replace(reason, @"\S+", $"{LeftToRightMark}$0{LeftToRightMark}", RegexOptions.CultureInvariant);
        }

        return (
            UiText.Translate("BetterClipboard could not start"),
            UiText.Format($"{reason}\n\nThe log has the details: {logDirectory}"));
    }
}
