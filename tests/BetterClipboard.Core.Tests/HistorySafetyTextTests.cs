using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The words for files that are held or damaged (CLAUDE.md §2.88, §2.89): each fits where Windows shows it in every language,
/// and says what the state behind it is.
/// </summary>
public sealed class HistorySafetyTextTests
{
    /// <summary>Every wait a start can be in, the longest numbers included.</summary>
    private static readonly StartWait[] Waits =
    [
        new(StartWaitKind.Settings),
        new(StartWaitKind.History),
        new(StartWaitKind.Repair, 1),
        new(StartWaitKind.Room),
        new(StartWaitKind.Room, NeededBytes: 16_123_456_789),
    ];

    /// <summary>What a repair can report: nothing lost, something of everything lost, and only details.</summary>
    private static readonly HistoryRepairResult[] Repairs =
    [
        new(1_234_567, 0, 0, 0, 0, false, false, "x", TimeSpan.Zero),
        new(1_234_567, 12_345, 12_345, 1, 1, true, true, "x", TimeSpan.Zero),
        new(1_234_567, 1, 0, 0, 0, false, false, "x", TimeSpan.Zero),
    ];

    /// <summary>
    /// Every tooltip fits into the 127 characters Windows takes, and every notification into a toast: two lines of title and
    /// four of text, in every shipped language.
    /// </summary>
    [Fact]
    public void EveryMessage_FitsInEveryLanguage()
    {
        string before = UiText.Language;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Language = language.Tag;
                foreach (var wait in Waits)
                {
                    string tooltip = HistorySafetyText.WaitTooltip(wait);
                    Assert.True(tooltip.Length <= HistorySafetyText.MaxTooltip, $"{language.Tag}: {tooltip.Length} characters: {tooltip}");
                }

                foreach (var (title, text) in (IEnumerable<(string, string)>)
                [
                    .. Waits.Select(HistorySafetyText.WaitNotification),
                    .. Repairs.Select(HistorySafetyText.Repaired),
                    HistorySafetyText.DefaultSettingsInUse(),
                    HistorySafetyText.SettingsNotSaved(new UnauthorizedAccessException()),
                    HistorySafetyText.SettingsNotSaved(new IOException("BC-TEST", HistoryFailure.DriveFullResult)),
                    HistorySafetyText.SetAside(),
                    .. Troubles().Select(HistorySafetyText.Trouble),
                ])
                {
                    Assert.True(HistoryLimitsTextTests.ToastLines(title, 35) <= 2, $"{language.Tag} title: {title}");
                    Assert.True(HistoryLimitsTextTests.ToastLines(text, 38) <= 4, $"{language.Tag}, {HistoryLimitsTextTests.ToastLines(text, 38)} lines: {text}");
                    Assert.True(title.Length <= HistoryLimitsText.MaxNotificationTitle && text.Length <= HistoryLimitsText.MaxNotificationText, $"{language.Tag}: {title}");
                }
            }
        }
        finally
        {
            UiText.Language = before;
        }
    }

    /// <summary>Settings that cannot be saved: a full drive is named, since the user can do something about it; anything else is the file.</summary>
    [Fact]
    public void SettingsNotSaved_NamesAFullDrive()
    {
        Assert.StartsWith("The drive is full.", HistorySafetyText.SettingsNotSaved(new IOException("BC-TEST", HistoryFailure.DriveFullResult)).Text, StringComparison.Ordinal);
        Assert.All(
            [new IOException("BC-TEST"), new UnauthorizedAccessException(), new DirectoryNotFoundException()],
            (Exception failure) => Assert.StartsWith("settings.json cannot be written.", HistorySafetyText.SettingsNotSaved(failure).Text, StringComparison.Ordinal));
        Assert.Throws<ArgumentNullException>(() => HistorySafetyText.SettingsNotSaved(null!));
    }

    /// <summary>"Every item was saved" is only said when that is certain: a list that may miss rows, or an unknown number, is not that.</summary>
    [Fact]
    public void Repaired_PromisesEverythingOnlyWhenItIsSo()
    {
        var sound = Repairs[0];
        Assert.Equal("Part of its file was damaged. Every item was saved.", HistorySafetyText.Repaired(sound).Text);
        Assert.All(
            (HistoryRepairResult[])[sound with { Lost = 1 }, sound with { PromptsLost = 1 }, sound with { LostIsMinimum = true }, sound with { ListsIncomplete = true }],
            result => Assert.StartsWith("Part of its file was damaged. Items saved: 1,234,567. Items lost: ", HistorySafetyText.Repaired(result).Text, StringComparison.Ordinal));
        Assert.Equal(
            "Part of its file was damaged. Items saved: 1,246,912. Items lost: 12,345. The damaged file is kept: see Settings › Privacy.",
            HistorySafetyText.Repaired(Repairs[1]).Text);

        // Cards that lost their app or date would look like a fault of their own.
        Assert.Equal("Part of its file was damaged. Every item was saved, some without details such as their app.", HistorySafetyText.Repaired(Repairs[2]).Text);
    }

    /// <summary>A repair shows whole per cent, never more than 100.</summary>
    /// <param name="progress">How much is done.</param>
    /// <param name="shown">What the tooltip says.</param>
    [Theory]
    [InlineData(0, "0")]
    [InlineData(0.457, "45")]
    [InlineData(2, "100")]
    public void WaitTooltip_ShowsARepairsProgress(double progress, string shown) =>
        Assert.Equal($"BetterClipboard is repairing its history ({shown} %)", HistorySafetyText.WaitTooltip(new StartWait(StartWaitKind.Repair, progress)));

    /// <summary>
    /// What a failed opening makes the start wait for: only failures that time, room or a repair can end; any other one is a
    /// failed start, or it would wait for ever.
    /// </summary>
    [Fact]
    public void StartWait_ForEachFailure()
    {
        var store = new ClipStore("x.db");
        Assert.Equal(StartWaitKind.Repair, StartWaitRules.For(new HistoryDamagedException(store, new InvalidOperationException()))!.Kind);
        Assert.Equal(StartWaitKind.History, StartWaitRules.For(new IOException("held", unchecked((int)0x80070020)))!.Kind);
        Assert.Equal(StartWaitKind.History, StartWaitRules.For(new Microsoft.Data.Sqlite.SqliteException("x", 14))!.Kind);
        var room = StartWaitRules.For(new HistoryRepairNeedsRoomException(5_000, 10))!;
        Assert.Equal((StartWaitKind.Room, 5_000L), (room.Kind, room.NeededBytes));
        Assert.Null(StartWaitRules.For(new InvalidOperationException("a newer version's file")));
        Assert.Null(StartWaitRules.For(new HistoryUnreadableException("x")));
    }

    /// <summary>A start looks often at first and seldom later, and leaves a full drive alone for longer.</summary>
    [Fact]
    public void RetryAfter_SlowsDown()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), StartWaitRules.RetryAfter(StartWaitKind.History, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(5), StartWaitRules.RetryAfter(StartWaitKind.History, TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.FromSeconds(30), StartWaitRules.RetryAfter(StartWaitKind.Room, TimeSpan.Zero));
    }

    /// <summary>Every trouble the user can be told about.</summary>
    /// <returns>The troubles.</returns>
    private static IEnumerable<HistoryTrouble> Troubles() =>
    [
        .. Enum.GetValues<HistoryFailureKind>().Select(kind => new HistoryTrouble(kind, CopyLost: true)),
        new(HistoryFailureKind.Damaged, CopyLost: false),
        new(HistoryFailureKind.Damaged, CopyLost: false, NeededBytes: 16_123_456_789),
    ];
}
