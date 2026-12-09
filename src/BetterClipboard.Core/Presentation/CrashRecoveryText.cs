using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The words the crash watcher shows when it gives up (CLAUDE.md §2.85): its notification, its icon's tooltip and its icon's
/// menu, in the interface language the app handed it (<see cref="CrashWatchArguments.Language"/>). Pure lookups, so every
/// language's wording is checked against the room a toast and a tooltip give.
/// </summary>
/// <remarks>
/// <para>
/// <b>The numbers are in the words.</b> "5 times within 10 minutes" is written out in every catalog rather than passed as
/// values: the numbers never change at run time, and a translator can then give each its right plural form (Russian's
/// "5 раз", "10 минут"). Footgun: changing <see cref="CrashWatch.CrashesToGiveUp"/> or <see cref="CrashWatch.CrashWindow"/>
/// means rewording these strings in every catalog; <c>CrashWatchTests</c> fails until the English names the new numbers.
/// </para>
/// <para>
/// <b>The room.</b> A tray notification's title is cut at <see cref="HistoryLimitsText.MaxNotificationTitle"/> characters and
/// its text at <see cref="HistoryLimitsText.MaxNotificationText"/>, and a Windows 11 toast shows about two lines of title and
/// four of text; the tooltip of a notification-area icon is cut at <see cref="MaxTooltip"/> characters.
/// </para>
/// </remarks>
public static class CrashRecoveryText
{
    /// <summary>The most characters of a notification-area icon's tooltip Windows keeps (<c>NOTIFYICONDATAW.szTip</c>, less its NUL).</summary>
    public const int MaxTooltip = 127;

    /// <summary>The notification's title when the watcher gave up.</summary>
    public static string GiveUpTitle => UiText.Translate("BetterClipboard keeps crashing");

    /// <summary>The notification's text when the watcher gave up: what happened, and that a click starts it.</summary>
    public static string GiveUpText =>
        UiText.Translate("It crashed or stopped responding 5 times within 10 minutes, so it was not started again. Click to start it.");

    /// <summary>The tooltip of the icon the watcher leaves after giving up (until it is clicked, removed, or 24 hours passed).</summary>
    public static string IconTooltip =>
        UiText.Translate("BetterClipboard is not running: it crashed or stopped responding 5 times within 10 minutes. Click to start it.");

    /// <summary>The icon menu's item that starts BetterClipboard (the same as a click on the icon).</summary>
    public static string StartItem => UiText.Translate("Start BetterClipboard");

    /// <summary>The icon menu's item that removes the icon without starting anything.</summary>
    public static string RemoveIconItem => UiText.Translate("Remove this icon");
}
