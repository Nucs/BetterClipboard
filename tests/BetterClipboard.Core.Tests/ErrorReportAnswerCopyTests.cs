using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the error-report answer's second copy in the history (<see cref="ErrorReportAnswerCopy"/>, CLAUDE.md §2.86): a
/// question answered once is not asked again because a version that does not know the setting saved the settings file.
/// </summary>
public sealed class ErrorReportAnswerCopyTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The owner's day of 2026-12-23, with the real files: the question answered, a stay on a version from before error
    /// reports, and back. That version drops the setting when it saves the file, and used to bring the question back; the
    /// history's value it leaves alone, so the next start has the answer again.
    /// </summary>
    /// <param name="answer">The answer given.</param>
    [Theory]
    [InlineData("off")]
    [InlineData("later")]
    [InlineData("ask")]
    [InlineData("automatic")]
    public void Answer_SurvivesAVersionThatDoesNotKnowIt(string answer)
    {
        string settingsPath = Path.Combine(temp.Path, "settings.json");
        Start(settingsPath, answerNow: answer);

        // The older version: it writes back what it knows, which is every setting but this one.
        var file = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.True(file.Remove(nameof(AppSettings.ErrorReports)));
        File.WriteAllText(settingsPath, file.ToJsonString());

        Assert.Equal(answer, Start(settingsPath, answerNow: null));
    }

    /// <summary>
    /// The settings' own answer always wins over the copy: the installer's "off", or a choice made in Settings, is never
    /// undone, and the copy follows it.
    /// </summary>
    [Fact]
    public void TheSettingsAnswer_WinsOverTheCopy()
    {
        string settingsPath = Path.Combine(temp.Path, "settings.json");
        Start(settingsPath, answerNow: "automatic");
        Assert.Equal(ErrorReportSetupCommand.ExitOk, ErrorReportSetupCommand.Run(["--set-error-reports", "off"], new StringWriter(), settingsPath, () => false));

        Assert.Equal("off", Start(settingsPath, answerNow: null));
        Assert.Equal("off", OpenStore().GetStateValue(ErrorReportAnswerCopy.StateName));
    }

    /// <summary>What a start takes back: only an answer the settings lack, never while their file could not be read.</summary>
    /// <param name="stored">The settings' answer.</param>
    /// <param name="unread">Whether the settings file could not be read.</param>
    /// <param name="copy">The copy.</param>
    /// <param name="restored">What is taken back.</param>
    [Theory]
    [InlineData(null, false, "off", "off")]
    [InlineData("", false, "ask", "ask")]
    [InlineData(null, false, " Later ", "later")]
    [InlineData(null, false, "weekly", "off")]
    [InlineData(null, false, null, null)]
    [InlineData(null, false, "", null)]
    [InlineData("ask", false, "off", null)]
    [InlineData("weekly", false, "automatic", null)]
    [InlineData(null, true, "off", null)]
    public void ToRestore_OnlyWhatTheSettingsLack(string? stored, bool unread, string? copy, string? restored) =>
        Assert.Equal(restored, ErrorReportAnswerCopy.ToRestore(stored, unread, copy));

    /// <summary>What the copy becomes: the settings' answer where it differs, and never nothing.</summary>
    /// <param name="stored">The settings' answer.</param>
    /// <param name="copy">The copy.</param>
    /// <param name="kept">What is written; <see langword="null"/> for nothing.</param>
    [Theory]
    [InlineData("ask", null, "ask")]
    [InlineData("later", "ask", "later")]
    [InlineData("off", "off", null)]
    [InlineData(null, "off", null)]
    [InlineData("", "off", null)]
    [InlineData(null, null, null)]
    public void ToKeep_FollowsTheSettings_AndNeverErases(string? stored, string? copy, string? kept) =>
        Assert.Equal(kept, ErrorReportAnswerCopy.ToKeep(stored, copy));

    /// <summary>
    /// The start of the app takes the answer back before it looks at it, or it would show the question first and restore the
    /// answer next to it.
    /// </summary>
    [Fact]
    public void App_TakesTheAnswerBack_BeforeItActsOnIt()
    {
        string start = WindowBuildSourceTests.Method([.. WindowBuildSourceTests.AppSources()], "private void StartErrorReports(ClipStore store)");
        int restored = start.IndexOf("RestoreErrorReportAnswer(", StringComparison.Ordinal);
        int read = start.IndexOf("ErrorReportConsentNow", StringComparison.Ordinal);
        Assert.True(restored >= 0 && read > restored, "StartErrorReports must take the answer back before it reads it.");
    }

    /// <summary>
    /// The app never looks for "Ask each time" alone, which would forget everyone who said "Not now"
    /// (<see cref="ErrorReportChoice.AsksEachTime"/>), and offers only reports nobody answered about
    /// (<see cref="ErrorReportRounds.WaitingForAnswer"/>). The one place that names the answer on its own words it for the log.
    /// </summary>
    [Fact]
    public void App_AsksTheRules_NotTheNames()
    {
        var sources = WindowBuildSourceTests.AppSources().ToList();
        Assert.Empty(WindowBuildSourceTests.Find(sources, @"(?:==|!=|\bis(?:\s+not)?)\s*ErrorReportConsent\s*\.\s*Ask\b(?!\s*or\s+ErrorReportConsent\s*\.\s*Later)"));
        Assert.Empty(WindowBuildSourceTests.Find(sources, @"\bcase\s+ErrorReportConsent\s*\.\s*Ask\s*:"));

        // The start's own look at the folder tells the approved ones from the others; everything after it asks the rounds.
        string start = WindowBuildSourceTests.Method(sources, "private async Task HandleKeptErrorReportsAsync(ErrorReportConsent consent, string? install)");
        Assert.Equal(Regex.Count(start, @"!\s*\w+\.Approved\b"), sources.Sum(source => Regex.Count(source.Code, @"!\s*\w+\.Approved\b")));
    }

    /// <summary>
    /// One run of the app, as far as the answer goes: what its start takes back, what the user then answers, and what is
    /// copied, in that order (<c>AppController.StartErrorReports</c> and <c>ApplyErrorReportSetting</c>).
    /// </summary>
    /// <param name="settingsPath">The settings file.</param>
    /// <param name="answerNow">What the user answers in this run; <see langword="null"/> for nothing.</param>
    /// <returns>The answer in force once the start is done, before the user's own: <see langword="null"/> shows the question.</returns>
    private string? Start(string settingsPath, string? answerNow)
    {
        var settings = new SettingsStore(settingsPath);
        settings.Load();
        var store = OpenStore();
        if (ErrorReportAnswerCopy.ToRestore(settings.Current.ErrorReports, settings.HasUnreadFile, store.GetStateValue(ErrorReportAnswerCopy.StateName)) is { } restored)
        {
            settings.Update(s => s with { ErrorReports = restored });
        }

        string? atStart = settings.Current.ErrorReports;
        if (answerNow is not null)
        {
            settings.Update(s => s with { ErrorReports = answerNow });
        }

        if (ErrorReportAnswerCopy.ToKeep(settings.Current.ErrorReports, store.GetStateValue(ErrorReportAnswerCopy.StateName)) is { } kept)
        {
            store.SetStateValue(ErrorReportAnswerCopy.StateName, kept);
        }

        return atStart;
    }

    /// <summary>Opens the test's history, as a new run of the app does.</summary>
    /// <returns>The store.</returns>
    private ClipStore OpenStore()
    {
        var store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        return store;
    }
}
