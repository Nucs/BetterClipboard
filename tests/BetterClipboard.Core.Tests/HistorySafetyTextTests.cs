using System.ComponentModel;
using System.Globalization;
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

    /// <summary>
    /// "Capture stays paused" uses the word of the tray menu's <em>Pause capturing</em> in every language, or the user cannot
    /// tell what is paused: Chinese had another word for it, and Hebrew the one for recording sound.
    /// </summary>
    /// <param name="tag">The language.</param>
    /// <param name="word">The part of its word for capture that no ending changes.</param>
    [Theory]
    [InlineData("zh-Hans", "采集")]
    [InlineData("ru", "запис")]
    [InlineData("es", "captura")]
    [InlineData("he", "קליטה")]
    public void DefaultSettingsInUse_NamesCaptureAsTheMenuDoes(string tag, string word)
    {
        string before = UiText.Language;
        try
        {
            UiText.Language = tag;
            Assert.All(
                [UiText.Translate("Pause capturing"), UiText.Translate("Resume capturing"), HistorySafetyText.DefaultSettingsInUse().Text],
                text => Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            UiText.Language = before;
        }
    }

    /// <summary>
    /// The box of a failed start speaks the interface language: a history a newer version wrote is refused in
    /// BetterClipboard's own words, which must not stand in English between a translated title and a translated last line.
    /// </summary>
    [Fact]
    public void StartFailed_ANewerVersionsHistory_SpeaksEveryLanguage()
    {
        using var temp = TestData.NewTempDirectory();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={temp.DatabasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            command.ExecuteNonQuery();
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => new ClipStore(temp.DatabasePath).Initialize());
        string before = UiText.Language;
        try
        {
            foreach (var language in UiText.Languages.Where(language => language.Tag != UiText.EnglishTag))
            {
                UiText.Language = language.Tag;

                // Wrapped, as the start's wait hands it over: the box shows the innermost reason.
                string text = HistorySafetyText.StartFailed(new InvalidOperationException("The history could not be opened.", refusal), @"C:\BC-TEST").Text;
                Assert.False(text.Contains(refusal.Message, StringComparison.Ordinal), $"{language.Tag}: {text}");
                Assert.Contains("99", text, StringComparison.Ordinal);
            }
        }
        finally
        {
            UiText.Language = before;
        }
    }

    /// <summary>
    /// Every reason BetterClipboard words itself for a failed start reads in every language, its values carried over: a new one
    /// that is missing from a catalog fails here, not in front of a user whose app does not start.
    /// </summary>
    [Fact]
    public void StartFailed_EveryOwnReason_SpeaksEveryLanguage()
    {
        Assert.NotEmpty(HistorySafetyText.StartFailureTemplates);
        string before = UiText.Language;
        try
        {
            foreach (string template in HistorySafetyText.StartFailureTemplates)
            {
                string reason = string.Format(CultureInfo.InvariantCulture, template, "BC-1", "BC-2");
                UiText.Language = UiText.EnglishTag;
                Assert.Equal($"{reason}\n\nThe log has the details: x", HistorySafetyText.StartFailed(new InvalidOperationException(reason), "x").Text);
                foreach (var language in UiText.Languages.Where(language => language.Tag != UiText.EnglishTag))
                {
                    UiText.Language = language.Tag;
                    string text = HistorySafetyText.StartFailed(new InvalidOperationException(reason), "x").Text;
                    Assert.False(text.Contains(reason, StringComparison.Ordinal), $"{language.Tag}: {text}");
                    Assert.Equal(template.Contains("{0}", StringComparison.Ordinal), text.Contains("BC-1", StringComparison.Ordinal));
                    Assert.Equal(template.Contains("{1}", StringComparison.Ordinal), text.Contains("BC-2", StringComparison.Ordinal));
                }
            }
        }
        finally
        {
            UiText.Language = before;
        }
    }

    /// <summary>
    /// An error of a Windows call reads in Windows' words, in Windows' language, however deep it is wrapped: BetterClipboard's
    /// message for it names the call, for the log. Without an error number only its own words say anything, and .NET's reason
    /// comes as it is.
    /// </summary>
    [Fact]
    public void StartFailed_AWindowsError_SpeaksWindowsWords()
    {
        const int AccessDenied = 5;
        var failed = new InvalidOperationException("The start failed.", new Win32Exception(AccessDenied, "BC-TEST CreateWindowEx failed."));
        Assert.Equal($"{new Win32Exception(AccessDenied).Message}\n\nThe log has the details: x", HistorySafetyText.StartFailed(failed, "x").Text);
        Assert.StartsWith("BC-TEST no number\n\n", HistorySafetyText.StartFailed(new Win32Exception(0, "BC-TEST no number"), "x").Text, StringComparison.Ordinal);
        Assert.StartsWith("BC-TEST reason\n\n", HistorySafetyText.StartFailed(new IOException("BC-TEST reason"), "x").Text, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => HistorySafetyText.StartFailed(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => HistorySafetyText.StartFailed(failed, null!));
    }

    /// <summary>
    /// Windows' and .NET's own words stand in English in the middle of a Hebrew box, and Windows draws every line it wraps on
    /// its own: each word is kept between two left-to-right marks, so a quotation mark, a comma or the full stop stays with
    /// its word wherever the line breaks. BetterClipboard's own reason is Hebrew then and needs none, and a language written
    /// left to right gets the words exactly as they come.
    /// </summary>
    [Fact]
    public void StartFailed_ForeignWordsInARightToLeftBox_KeepTheirPunctuation()
    {
        const char Lrm = (char)0x200E;
        const string Foreign = "BC-TEST cannot open 'x.db', it is used.";
        string before = UiText.Language;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Language = language.Tag;
                string text = HistorySafetyText.StartFailed(new IOException(Foreign), "x").Text;
                Assert.Contains(language.IsRightToLeft ? string.Join(' ', Foreign.Split(' ').Select(word => $"{Lrm}{word}{Lrm}")) : Foreign, text, StringComparison.Ordinal);
                Assert.Equal(language.IsRightToLeft, text.Contains(Lrm, StringComparison.Ordinal));

                string own = HistorySafetyText.StartFailed(new InvalidOperationException(HistorySafetyText.StartFailureTemplates[^1]), "x").Text;
                Assert.False(own.Contains(Lrm, StringComparison.Ordinal), $"{language.Tag}: {own}");
            }
        }
        finally
        {
            UiText.Language = before;
        }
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
