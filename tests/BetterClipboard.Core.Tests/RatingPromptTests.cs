using System.Text.Json;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the Microsoft Store edition's rating banner rule (CLAUDE.md §2.75, <see cref="RatingPrompt"/>): when it is due
/// (100 pastes and two weeks since the first counted one, while the question is open), how a paste is counted (the wait
/// starts once, a start far ahead is replaced, a settled question counts nothing, counting stops at its cap), what each
/// answer does, when the count is written (and what an unclean end may lose), a whole life of the prompt, the three
/// settings that keep it, and how Windows' rating dialog's answer is read and weighed (shown, or never on screen).
/// </summary>
public sealed class RatingPromptTests : IDisposable
{
    /// <summary>A fixed moment for the rule's clock: the tests never read the real one.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The banner is due only with the question open, at least 100 pastes counted and the first one at least two weeks old;
    /// a start in the future is never old enough.
    /// </summary>
    /// <param name="pastes">The pastes counted.</param>
    /// <param name="secondsSinceStart">How long ago the count started, in seconds (negative: in the future); null for never.</param>
    /// <param name="done">Whether the question is settled.</param>
    /// <param name="expected">Whether the banner is due.</param>
    [Theory]
    [MemberData(nameof(DueCases))]
    public void IsDue_NeedsAnOpenQuestion_HundredPastes_AndTwoWeeks(int pastes, double? secondsSinceStart, bool done, bool expected)
    {
        var since = secondsSinceStart is { } seconds ? Now - TimeSpan.FromSeconds(seconds) : (DateTimeOffset?)null;
        Assert.Equal(expected, RatingPrompt.IsDue(new RatingPromptState(pastes, since, done), Now));
    }

    /// <summary>
    /// The cases of <see cref="IsDue_NeedsAnOpenQuestion_HundredPastes_AndTwoWeeks"/>: both thresholds exactly met and one
    /// unit short of each, a settled question, no start, a start ahead of the clock, and counts beyond the threshold.
    /// </summary>
    public static TheoryData<int, double?, bool, bool> DueCases
    {
        get
        {
            double twoWeeks = RatingPrompt.WaitBeforeAsking.TotalSeconds;
            return new()
            {
                { 100, twoWeeks, false, true },
                { 99, twoWeeks, false, false },
                { 100, twoWeeks - 1, false, false },
                { 100, twoWeeks, true, false },
                { 100, null, false, false },
                { 0, twoWeeks * 10, false, false },
                { 250, twoWeeks * 3, false, true },
                { RatingPrompt.MaxPastes, twoWeeks, false, true },
                { 100, -60, false, false },
                { 100, -twoWeeks * 3, false, false },
                { -5, twoWeeks, false, false },
            };
        }
    }

    /// <summary>
    /// The first counted paste starts the wait; later ones only count, and keep that start.
    /// </summary>
    [Fact]
    public void AfterPaste_StartsTheWaitOnce_ThenOnlyCounts()
    {
        var state = RatingPrompt.AfterPaste(default, Now);
        Assert.Equal(new RatingPromptState(1, Now, false), state);

        var later = Now.AddDays(3);
        state = RatingPrompt.AfterPaste(state, later);
        Assert.Equal(new RatingPromptState(2, Now, false), state);
    }

    /// <summary>
    /// A start more than a day ahead of the clock is replaced by the paste's time (believing it would put the question off
    /// for as long); one only a little ahead, up to exactly a day, is believed.
    /// </summary>
    /// <param name="hoursAhead">How far ahead of the paste the remembered start lies.</param>
    /// <param name="kept">Whether the remembered start survives the paste.</param>
    [Theory]
    [InlineData(0.5, true)]
    [InlineData(24, true)]
    [InlineData(24.001, false)]
    [InlineData(24 * 365 * 5, false)]
    [InlineData(-24 * 30, true)]
    public void AfterPaste_ReplacesAStartFarAhead(double hoursAhead, bool kept)
    {
        var remembered = Now.AddHours(hoursAhead);
        var after = RatingPrompt.AfterPaste(new RatingPromptState(7, remembered, false), Now);
        Assert.Equal(8, after.Pastes);
        Assert.Equal(kept ? remembered : Now, after.CountingSinceUtc);
    }

    /// <summary>A settled question counts nothing: the state comes back as it was, also without a start.</summary>
    [Fact]
    public void AfterPaste_SettledQuestionCountsNothing()
    {
        var settled = new RatingPromptState(42, Now.AddDays(-20), true);
        Assert.Equal(settled, RatingPrompt.AfterPaste(settled, Now));

        var settledEarly = new RatingPromptState(0, null, true);
        Assert.Equal(settledEarly, RatingPrompt.AfterPaste(settledEarly, Now));
    }

    /// <summary>
    /// Counting stops at its cap, a hand-edited count beyond it comes back to it, and a negative one counts from nothing.
    /// </summary>
    /// <param name="before">The count before the paste.</param>
    /// <param name="after">The count after it.</param>
    [Theory]
    [InlineData(RatingPrompt.MaxPastes, RatingPrompt.MaxPastes)]
    [InlineData(RatingPrompt.MaxPastes - 1, RatingPrompt.MaxPastes)]
    [InlineData(int.MaxValue, RatingPrompt.MaxPastes)]
    [InlineData(-5, 1)]
    [InlineData(int.MinValue, 1)]
    public void AfterPaste_StopsAtTheCap_AndMendsANegativeCount(int before, int after)
    {
        Assert.Equal(after, RatingPrompt.AfterPaste(new RatingPromptState(before, Now, false), Now).Pastes);
    }

    /// <summary>
    /// "Rate it" and "Nah, let's not" settle the question and keep the rest; "Another time" starts the count again and
    /// keeps the wait's start, so the banner returns after exactly 100 more pastes; a value that is no answer is refused.
    /// </summary>
    [Fact]
    public void Answer_SettlesOrStartsTheCountAgain()
    {
        var start = Now.AddDays(-20);
        var due = new RatingPromptState(100, start, false);
        Assert.True(RatingPrompt.IsDue(due, Now));

        Assert.Equal(due with { Done = true }, RatingPrompt.Answer(due, RatingAnswer.Rate));
        Assert.Equal(due with { Done = true }, RatingPrompt.Answer(due, RatingAnswer.Never));

        var later = RatingPrompt.Answer(due, RatingAnswer.Later);
        Assert.Equal(new RatingPromptState(0, start, false), later);
        Assert.False(RatingPrompt.IsDue(later, Now));
        for (int i = 1; i < RatingPrompt.PastesBeforeAsking; i++)
        {
            later = RatingPrompt.AfterPaste(later, Now);
            Assert.False(RatingPrompt.IsDue(later, Now), $"due after {i} pastes");
        }

        later = RatingPrompt.AfterPaste(later, Now);
        Assert.True(RatingPrompt.IsDue(later, Now));
        Assert.Equal(start, later.CountingSinceUtc);

        Assert.Throws<ArgumentOutOfRangeException>(() => RatingPrompt.Answer(due, (RatingAnswer)42));
    }

    /// <summary>
    /// The count is written when the question settles, when the wait's start changes, when the count goes back, and at
    /// every tenth paste (so the hundredth too); not for the pastes between.
    /// </summary>
    /// <param name="savedPastes">The count last written.</param>
    /// <param name="currentPastes">The count now.</param>
    /// <param name="startChanged">Whether the wait's start differs from the one written.</param>
    /// <param name="settled">Whether the question was settled since the write.</param>
    /// <param name="expected">Whether to write now.</param>
    [Theory]
    [InlineData(1, 2, false, false, false)]
    [InlineData(1, 9, false, false, false)]
    [InlineData(9, 10, false, false, true)]
    [InlineData(10, 11, false, false, false)]
    [InlineData(19, 20, false, false, true)]
    [InlineData(10, 19, false, false, false)]
    [InlineData(99, 100, false, false, true)]
    [InlineData(57, 0, false, false, true)]
    [InlineData(57, 57, false, true, true)]
    [InlineData(57, 57, false, false, false)]
    [InlineData(57, 58, true, false, true)]
    public void ShouldSave_EveryTenthPaste_AndEveryOtherChange(int savedPastes, int currentPastes, bool startChanged, bool settled, bool expected)
    {
        var saved = new RatingPromptState(savedPastes, Now, false);
        var current = new RatingPromptState(currentPastes, startChanged ? Now.AddDays(1) : Now, settled);
        Assert.Equal(expected, RatingPrompt.ShouldSave(saved, current));
    }

    /// <summary>
    /// The first counted paste is written at once (it starts the wait), and so is every answer; a paste after a settled
    /// question changes nothing, so nothing is written.
    /// </summary>
    [Fact]
    public void ShouldSave_TheFirstPasteAndEveryAnswer()
    {
        var first = RatingPrompt.AfterPaste(default, Now);
        Assert.True(RatingPrompt.ShouldSave(default, first));

        var counted = new RatingPromptState(43, Now.AddDays(-15), false);
        foreach (var answer in new[] { RatingAnswer.Rate, RatingAnswer.Later, RatingAnswer.Never })
        {
            Assert.True(RatingPrompt.ShouldSave(counted, RatingPrompt.Answer(counted, answer)), answer.ToString());
        }

        var settled = RatingPrompt.Answer(counted, RatingAnswer.Never);
        Assert.False(RatingPrompt.ShouldSave(settled, RatingPrompt.AfterPaste(settled, Now)));
    }

    /// <summary>
    /// A whole life: 100 pastes on the first afternoon are not enough until two weeks have passed; "Another time" holds it
    /// back for 100 more; "Nah, let's not" ends it for good, and nothing is counted after that.
    /// </summary>
    [Fact]
    public void AWholeLife_TwoWeeks_AnotherTime_ThenNever()
    {
        var state = default(RatingPromptState);
        for (int i = 0; i < RatingPrompt.PastesBeforeAsking; i++)
        {
            state = RatingPrompt.AfterPaste(state, Now.AddMinutes(i));
        }

        Assert.Equal(RatingPrompt.PastesBeforeAsking, state.Pastes);
        Assert.False(RatingPrompt.IsDue(state, Now.AddDays(13)));
        Assert.True(RatingPrompt.IsDue(state, Now.AddDays(14)));

        state = RatingPrompt.Answer(state, RatingAnswer.Later);
        var day20 = Now.AddDays(20);
        for (int i = 0; i < RatingPrompt.PastesBeforeAsking - 1; i++)
        {
            state = RatingPrompt.AfterPaste(state, day20);
        }

        Assert.False(RatingPrompt.IsDue(state, day20));
        state = RatingPrompt.AfterPaste(state, day20);
        Assert.True(RatingPrompt.IsDue(state, day20));

        state = RatingPrompt.Answer(state, RatingAnswer.Never);
        Assert.False(RatingPrompt.IsDue(state, day20.AddYears(5)));
        Assert.Equal(state, RatingPrompt.AfterPaste(state, day20.AddDays(1)));
    }

    /// <summary>
    /// 2,000 random runs of pastes, answers and writes, from progress a settings file may hold, keep every rule: the count
    /// stays within 0 and its cap, a settled question stays settled, every answer that changed something is written, a due
    /// banner always has its counts and its two weeks, and whatever the app did not write differs from what it wrote only
    /// by fewer than <see cref="RatingPrompt.SaveEvery"/> pastes (what an unclean end may lose).
    /// </summary>
    [Fact]
    public void RandomRuns_KeepEveryRule()
    {
        var random = new Random(20261202);
        for (int run = 0; run < 2_000; run++)
        {
            var state = new RatingPromptState(random.Next(0, 120), random.Next(3) == 0 ? null : Now.AddDays(random.Next(-40, 5)), random.Next(8) == 0);
            var saved = state;
            var clock = Now;
            for (int step = 0; step < 300; step++)
            {
                clock = clock.AddHours(random.Next(0, 6));
                var before = state;
                int choice = random.Next(100);
                state = choice switch
                {
                    < 94 => RatingPrompt.AfterPaste(state, clock),
                    < 96 => RatingPrompt.Answer(state, RatingAnswer.Later),
                    < 98 => RatingPrompt.Answer(state, RatingAnswer.Rate),
                    _ => RatingPrompt.Answer(state, RatingAnswer.Never),
                };

                Assert.True(!before.Done || state.Done, "a settled question came open again");
                if (choice >= 94 && state != before)
                {
                    Assert.True(RatingPrompt.ShouldSave(saved, state) || state == saved, "an answer was not written");
                }

                if (RatingPrompt.ShouldSave(saved, state))
                {
                    saved = state;
                }

                Assert.Equal(saved.Done, state.Done);
                Assert.Equal(saved.CountingSinceUtc, state.CountingSinceUtc);
                Assert.InRange(state.Pastes - saved.Pastes, 0, RatingPrompt.SaveEvery - 1);
                Assert.InRange(state.Pastes, 0, RatingPrompt.MaxPastes);

                if (RatingPrompt.IsDue(state, clock))
                {
                    Assert.False(state.Done);
                    Assert.True(state.Pastes >= RatingPrompt.PastesBeforeAsking);
                    Assert.True(clock - state.CountingSinceUtc!.Value >= RatingPrompt.WaitBeforeAsking);
                }
            }
        }
    }

    /// <summary>
    /// The three settings: nothing counted and nothing settled by default, also for a settings file from before them;
    /// a progress saved survives a reload under the members' own names; a hand-edited count lands within 0 and the cap and
    /// a start in another offset is kept as the same moment in UTC, without the file being set aside; and the progress
    /// reads from and writes into the settings unchanged.
    /// </summary>
    [Fact]
    public void Settings_DefaultsRoundTripAndMend()
    {
        Assert.Equal(default, RatingPromptState.From(new AppSettings()));

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\" }");
        Assert.Equal(default, RatingPromptState.From(new SettingsStore(path).Load()));

        var progress = new RatingPromptState(37, Now.AddDays(-3), false);
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => progress.ApplyTo(s));
        Assert.Equal(progress, RatingPromptState.From(new SettingsStore(path).Load()));
        string written = File.ReadAllText(path);
        Assert.Contains("\"RatingPromptPastes\": 37", written, StringComparison.Ordinal);
        Assert.Contains("\"RatingPromptSinceUtc\": \"2026-11-29T09:00:00+00:00\"", written, StringComparison.Ordinal);
        Assert.Contains("\"RatingPromptDone\": false", written, StringComparison.Ordinal);

        store.Update(s => (progress with { Done = true }).ApplyTo(s));
        Assert.True(new SettingsStore(path).Load().RatingPromptDone);

        File.WriteAllText(path, "{ \"RatingPromptPastes\": -40, \"RatingPromptSinceUtc\": \"2026-12-02T11:00:00+02:00\" }");
        var mended = new SettingsStore(path).Load();
        Assert.Equal(0, mended.RatingPromptPastes);
        Assert.Equal(Now, mended.RatingPromptSinceUtc);
        Assert.Equal(TimeSpan.Zero, mended.RatingPromptSinceUtc!.Value.Offset);

        File.WriteAllText(path, "{ \"RatingPromptPastes\": 2147483647 }");
        Assert.Equal(RatingPrompt.MaxPastes, new SettingsStore(path).Load().RatingPromptPastes);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));

        var other = new AppSettings { LinesPerCard = 7, RatingPromptPastes = 3 };
        var applied = progress.ApplyTo(other);
        Assert.Equal(7, applied.LinesPerCard);
        Assert.Equal(progress, RatingPromptState.From(applied));
        Assert.Contains("\"RatingPromptPastes\":12", JsonSerializer.Serialize(new AppSettings { RatingPromptPastes = 12 }), StringComparison.Ordinal);
    }

    /// <summary>
    /// The JSON Windows hands back with the rating dialog's result gives its status word and error text: Microsoft's two
    /// documented answers, the test desktop's answer without an error text, and everything that is not that shape (nothing,
    /// blanks, not JSON, not an object, a status that is no string) gives empty words; control characters go, and each word
    /// is cut to 100 characters.
    /// </summary>
    /// <param name="json">The JSON.</param>
    /// <param name="status">The status word expected.</param>
    /// <param name="details">The error text expected.</param>
    [Theory]
    [MemberData(nameof(StoreAnswerCases))]
    public void ReadStoreAnswer_TakesTheStatusAndTheErrorText(string? json, string status, string details) =>
        Assert.Equal((status, details), RatingPrompt.ReadStoreAnswer(json));

    /// <summary>The cases of <see cref="ReadStoreAnswer_TakesTheStatusAndTheErrorText"/>.</summary>
    public static TheoryData<string?, string, string> StoreAnswerCases => new()
    {
        { """{ "status": "success", "data": { "updated": false }, "errorDetails": "Success" }""", "success", "Success" },
        { """{ "status": "aborted", "errorDetails": "Navigation was unsuccessful" }""", "aborted", "Navigation was unsuccessful" },
        { """{"status":"aborted"}""", "aborted", "" },
        { """{"errorDetails":"  spaced  "}""", "", "spaced" },
        { null, "", "" },
        { "", "", "" },
        { "   ", "", "" },
        { "not json", "", "" },
        { "[1, 2]", "", "" },
        { "\"aborted\"", "", "" },
        { """{"status": 5, "errorDetails": null}""", "", "" },
        { "{\"status\":\"ab\\u0007or\\nted\\r\\n\"}", "aborted", "" },
        { "{\"status\":\"" + new string('x', 300) + "\"}", new string('x', 100), "" },
        { "{\"status\":\"aborted\",", "", "" },
    };

    /// <summary>
    /// Windows' rating dialog counts as shown when it succeeded, or for "canceled" without an extended error that says why
    /// it was left or came after <see cref="RatingPrompt.QuickestAnswer"/>; never for a network error, an error, an unknown
    /// status, or a "canceled" with an extended error (the test desktop's Store could not show the dialog and still said
    /// "canceled", with no error text, after 1.0 s).
    /// </summary>
    /// <param name="status">What Windows answered.</param>
    /// <param name="error">The extended error code.</param>
    /// <param name="details">The error text.</param>
    /// <param name="seconds">How long the request took.</param>
    /// <param name="expected">Whether the dialog counts as shown.</param>
    [Theory]
    [MemberData(nameof(ShownCases))]
    public void DialogWasShown_CancelsOnlyCountWithAReasonOrTime(StoreDialogStatus status, int error, string details, double seconds, bool expected) =>
        Assert.Equal(expected, RatingPrompt.DialogWasShown(status, error, details, TimeSpan.FromSeconds(seconds)));

    /// <summary>The cases of <see cref="DialogWasShown_CancelsOnlyCountWithAReasonOrTime"/>.</summary>
    public static TheoryData<StoreDialogStatus, int, string, double, bool> ShownCases
    {
        get
        {
            double quickest = RatingPrompt.QuickestAnswer.TotalSeconds;
            return new()
            {
                { StoreDialogStatus.Succeeded, 0, "Success", 12, true },
                { StoreDialogStatus.Succeeded, 0, "", 0.1, true },
                { StoreDialogStatus.Succeeded, 5, "", 0.1, true },
                { StoreDialogStatus.CanceledByUser, 0, "Navigation was unsuccessful", 1, true },
                { StoreDialogStatus.CanceledByUser, 0, "", 1.0, false },
                { StoreDialogStatus.CanceledByUser, 0, "", quickest - 0.001, false },
                { StoreDialogStatus.CanceledByUser, 0, "", quickest, true },
                { StoreDialogStatus.CanceledByUser, 0, "", 600, true },
                { StoreDialogStatus.CanceledByUser, unchecked((int)0xEFFFFFFF), "", 30, false },
                { StoreDialogStatus.CanceledByUser, unchecked((int)0x8000FFFF), "Navigation was unsuccessful", 30, false },
                { StoreDialogStatus.NetworkError, 0, "", 30, false },
                { StoreDialogStatus.NetworkError, 0, "Navigation was unsuccessful", 30, false },
                { StoreDialogStatus.Error, 0, "Something", 30, false },
                { (StoreDialogStatus)7, 0, "Success", 30, false },
            };
        }
    }

    /// <summary>The rule refuses an error text that is null rather than empty: the reader never gives one.</summary>
    [Fact]
    public void DialogWasShown_RefusesNullDetails() =>
        Assert.Throws<ArgumentNullException>(() => RatingPrompt.DialogWasShown(StoreDialogStatus.CanceledByUser, 0, null!, TimeSpan.Zero));
}
