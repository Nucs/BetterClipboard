using System.Net;
using BetterClipboard.Core.Reports;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the rounds that send the kept error reports (<see cref="ErrorReportRounds"/>, CLAUDE.md §2.86): that the answer
/// in force <b>now</b> decides about every report, whenever it was given, and that everything a round did before still holds
/// (order, what is deleted, what waits, one round at a time).
/// </summary>
public sealed class ErrorReportRoundsTests : IDisposable
{
    /// <summary>How long a test waits for what must happen at once before it fails; a loaded machine never needs it.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>A start's wait in tests: long enough for the test to act within it, short enough for a wrong send to show.</summary>
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(400);

    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly ErrorReportFolder folder;
    private readonly FakeHttpHandler network = new() { Respond = (_, _) => Task.FromResult(Accepted()) };
    private readonly ErrorReportRounds rounds;

    /// <summary>The user's answer, as the settings hold it.</summary>
    private volatile ErrorReportConsent answer = ErrorReportConsent.Automatic;

    /// <summary>Creates the rounds over an empty folder and a stand-in for the network that takes everything.</summary>
    public ErrorReportRoundsTests()
    {
        folder = new ErrorReportFolder(Path.Combine(temp.Path, ErrorReportFolder.DirectoryName));
        rounds = new ErrorReportRounds(folder, () => answer, () => new ErrorReportSender(new Uri("https://reports.example"), "0.2.16", network));
    }

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// "Don't send" given while a start's round waits its half minute: nothing leaves this PC, nothing stays on it, and the
    /// wait ends then, not half a minute later.
    /// </summary>
    /// <param name="before">The answer the start began under.</param>
    /// <param name="sending">How that start sends.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportSending.Automatic)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportSending.Manual)]
    public async Task DontSend_WhileARoundWaits_SendsNothing(ErrorReportConsent before, ErrorReportSending sending)
    {
        answer = before;
        var kept = Save(2, approved: sending == ErrorReportSending.Manual);
        folder.SaveNote("BC-TEST: what I was doing");
        var round = rounds.SendKeptAsync(kept, "id", sending, ShortWait);

        answer = ErrorReportConsent.Off;
        await rounds.FollowAnswerAsync(answer);
        var summary = await round.WaitAsync(Soon, TestContext.Current.CancellationToken);

        Assert.Empty(network.Requests);
        Assert.Equal(new ErrorReportSendSummary(0, 0), summary);
        Assert.Empty(Files());
    }

    /// <summary>The wait itself ends with the answer: a round under a minute's wait is over at once.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DontSend_EndsTheWait()
    {
        var round = rounds.SendKeptAsync(Save(1), "id", ErrorReportSending.Automatic, TimeSpan.FromMinutes(1));

        answer = ErrorReportConsent.Off;
        await rounds.FollowAnswerAsync(answer);

        await round.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Empty(network.Requests);
    }

    /// <summary>
    /// The answer changes between two reports, and nobody has told the rounds yet: the settings already say "Don't send", so
    /// the second report stays.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DontSend_BetweenTwoReports_KeepsTheRestBack()
    {
        network.Respond = (_, _) =>
        {
            answer = ErrorReportConsent.Off;
            return Task.FromResult(Accepted());
        };

        var summary = await rounds.SendKeptAsync(Save(3), "id", ErrorReportSending.Automatic, TimeSpan.Zero);

        Assert.Single(network.Requests);
        Assert.Equal(new ErrorReportSendSummary(1, 0), summary);
    }

    /// <summary>"Don't send" while a report is on its way: its request is cancelled at once instead of running for 20 seconds.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DontSend_DuringARequest_CancelsIt()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        network.Respond = async (_, token) =>
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Accepted();
        };
        var round = rounds.SendKeptAsync(Save(2), "id", ErrorReportSending.Automatic, TimeSpan.Zero);
        await arrived.Task.WaitAsync(Soon, TestContext.Current.CancellationToken);

        answer = ErrorReportConsent.Off;
        await rounds.FollowAnswerAsync(answer);

        Assert.Equal(new ErrorReportSendSummary(0, 0), await round.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Single(network.Requests);
        Assert.Empty(Files());
    }

    /// <summary>
    /// "Don't send" while the network is down for reports the user sent: they are not marked for a later start, which would
    /// bring the deleted files back (with the user's note in them).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="HttpRequestException">Never out of the test: the stand-in's network failure.</exception>
    [Fact]
    public async Task DontSend_WhileTheNetworkFails_BringsNothingBack()
    {
        answer = ErrorReportConsent.Ask;
        var shown = WithNote(Save(2), "BC-TEST: private");
        network.Respond = (_, _) =>
        {
            answer = ErrorReportConsent.Off;
            folder.DeleteAll();
            throw new HttpRequestException("BC-TEST: no network");
        };

        var summary = await rounds.SendShownAsync(shown, "id");

        Assert.Equal(new ErrorReportSendSummary(0, 0), summary);
        Assert.Empty(Files());
    }

    /// <summary>
    /// "Ask each time" chosen while "Automatically" waits: nothing goes by itself any more, and the reports wait for the
    /// user, unapproved.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AskEachTime_WhileAutomaticallyWaits_LeavesThemToTheUser()
    {
        var round = rounds.SendKeptAsync(Save(2), "id", ErrorReportSending.Automatic, ShortWait);

        answer = ErrorReportConsent.Ask;
        await rounds.FollowAnswerAsync(answer);
        var summary = await round.WaitAsync(Soon, TestContext.Current.CancellationToken);

        Assert.Empty(network.Requests);
        Assert.Equal(new ErrorReportSendSummary(0, 0), summary);
        Assert.Equal([false, false], folder.List().Select(report => report.Approved));
    }

    /// <summary>
    /// "Automatically" chosen while the reports the user sent earlier wait for their round: they still go, once each; a change
    /// that allows a round never stops it.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Automatically_WhileApprovedOnesWait_StillSendsThem()
    {
        answer = ErrorReportConsent.Ask;
        var round = rounds.SendKeptAsync(Save(2, approved: true), "id", ErrorReportSending.Manual, ShortWait);

        answer = ErrorReportConsent.Automatic;
        await rounds.FollowAnswerAsync(answer);

        Assert.Equal(new ErrorReportSendSummary(2, 0), await round.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Equal(2, network.Requests.Count);
        Assert.Empty(folder.List());
    }

    /// <summary>
    /// Off and on again within the wait: the reports deleted by "Don't send" do not go, although "Automatically" is the answer
    /// once more.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task OffAndOnAgain_SendsNothingThatWasDeleted()
    {
        var round = rounds.SendKeptAsync(Save(2), "id", ErrorReportSending.Automatic, ShortWait);

        answer = ErrorReportConsent.Off;
        await rounds.FollowAnswerAsync(answer);
        answer = ErrorReportConsent.Automatic;
        await rounds.FollowAnswerAsync(answer);
        await round.WaitAsync(Soon, TestContext.Current.CancellationToken);

        Assert.Empty(network.Requests);

        // The stopped round is over: a report of a later failure goes as always.
        Assert.Equal(new ErrorReportSendSummary(1, 0), await rounds.SendKeptAsync(Save(1), "id", ErrorReportSending.Automatic, TimeSpan.Zero));
    }

    /// <summary>A report deleted by hand during the wait does not go; the others do.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DeletedReport_IsNotSentByAStart()
    {
        var kept = Save(3);
        var round = rounds.SendKeptAsync(kept, "id", ErrorReportSending.Automatic, ShortWait);

        File.Delete(kept[1].Path);

        Assert.Equal(new ErrorReportSendSummary(2, 0), await round.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Equal(2, network.Requests.Count);
    }

    /// <summary>What the user sends from the window goes as shown, whether or not its file is still there.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Send_GoesAsShown_AlsoWithoutItsFile()
    {
        answer = ErrorReportConsent.Ask;
        var shown = WithNote(Save(1), "BC-TEST: note");
        File.Delete(shown[0].Path);

        Assert.Equal(new ErrorReportSendSummary(1, 0), await rounds.SendShownAsync(shown, "id"));
        Assert.Single(network.Requests);
        Assert.Empty(Files());
    }

    /// <summary>Nothing goes while the question was never answered, and under "Ask each time" nothing goes by itself.</summary>
    /// <param name="now">The answer.</param>
    /// <param name="sending">How the round would send.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportSending.Automatic)]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportSending.Manual)]
    [InlineData(ErrorReportConsent.Off, ErrorReportSending.Automatic)]
    [InlineData(ErrorReportConsent.Off, ErrorReportSending.Manual)]
    [InlineData(ErrorReportConsent.Later, ErrorReportSending.Automatic)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportSending.Automatic)]
    public async Task ForbiddenRound_SendsNothing_AndMarksNothing(ErrorReportConsent now, ErrorReportSending sending)
    {
        answer = now;

        Assert.Equal(new ErrorReportSendSummary(0, 0), await rounds.SendKeptAsync(Save(1), "id", sending, TimeSpan.Zero));

        Assert.Empty(network.Requests);
        Assert.False(Assert.Single(folder.List()).Approved);
    }

    /// <summary>A round sends everything in the order given and deletes what arrived.</summary>
    /// <param name="now">The answer.</param>
    /// <param name="sending">How the round sends.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportSending.Automatic)]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportSending.Manual)]
    [InlineData(ErrorReportConsent.Later, ErrorReportSending.Manual)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportSending.Manual)]
    public async Task Round_SendsAll_InOrder_AndDeletesThem(ErrorReportConsent now, ErrorReportSending sending)
    {
        answer = now;
        var kept = Save(3, approved: sending == ErrorReportSending.Manual);
        var bodies = new List<byte[]>();
        network.Respond = async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsByteArrayAsync(token));
            return Accepted();
        };

        Assert.Equal(new ErrorReportSendSummary(3, 0), await rounds.SendKeptAsync(kept, "id", sending, TimeSpan.FromMilliseconds(20)));

        Assert.Equal(kept.Select(report => report.Report.ToBody("id", sending)), bodies);
        Assert.Empty(Files());
    }

    /// <summary>
    /// The first report that does not arrive ends the round: one request, and everything stays. The ones the user sent are
    /// approved with their note, so a later start sends them without asking; automatic ones stay as they are.
    /// </summary>
    /// <param name="sending">How the round sends.</param>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="HttpRequestException">Never out of the test: the stand-in's network failure.</exception>
    [Theory]
    [InlineData(ErrorReportSending.Manual)]
    [InlineData(ErrorReportSending.Automatic)]
    public async Task NoNetwork_EndsTheRound_AndKeepsTheRest(ErrorReportSending sending)
    {
        var kept = WithNote(Save(3), "BC-TEST: note");
        network.Respond = (_, _) => throw new HttpRequestException("BC-TEST: no network");

        var summary = await (sending == ErrorReportSending.Manual
            ? rounds.SendShownAsync(kept, "id")
            : rounds.SendKeptAsync(kept, "id", sending, TimeSpan.Zero));

        Assert.Equal(new ErrorReportSendSummary(0, 3), summary);
        Assert.Single(network.Requests);
        var left = folder.List();
        Assert.Equal(3, left.Count);
        Assert.All(left, report => Assert.Equal(sending == ErrorReportSending.Manual, report.Approved));
        Assert.All(left, report => Assert.Equal(sending == ErrorReportSending.Manual ? "BC-TEST: note" : string.Empty, report.Report.Note));
    }

    /// <summary>A report the Worker refuses for good is deleted and does not hold up the ones after it.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task RefusedReport_IsDeleted_AndTheRestGoes()
    {
        int asked = 0;
        network.Respond = (_, _) => Task.FromResult(++asked == 1 ? Json(HttpStatusCode.BadRequest) : Accepted());

        Assert.Equal(new ErrorReportSendSummary(2, 0), await rounds.SendKeptAsync(Save(3), "id", ErrorReportSending.Automatic, TimeSpan.Zero));

        Assert.Equal(3, network.Requests.Count);
        Assert.Empty(Files());
    }

    /// <summary>
    /// A report something in between turns away (a proxy's own page) stays, and the ones after it still go: it would hold them
    /// up for the 30 days it is kept otherwise.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task BlockedReport_Stays_AndTheRestGoes()
    {
        var kept = Save(3);
        int asked = 0;
        network.Respond = (_, _) => Task.FromResult(++asked == 1 ? Html(HttpStatusCode.Forbidden) : Accepted());

        Assert.Equal(new ErrorReportSendSummary(2, 1), await rounds.SendKeptAsync(kept, "id", ErrorReportSending.Automatic, TimeSpan.Zero));

        Assert.Equal(kept[0].Path, Assert.Single(folder.List()).Path);
    }

    /// <summary>
    /// A report the user pressed "Send" for is not offered again while it is on its way, from the very moment they pressed it:
    /// a start by hand looks for waiting reports 30 ms after its question is answered, found the one just sent and opened the
    /// next window with it, where a second "Send" would have sent it twice (live, 2026-12-23). It is approved on disk before
    /// it leaves, so a copy that ends in the middle does not ask about it at its next start either.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Send_IsTheLastQuestionAboutThoseReports()
    {
        answer = ErrorReportConsent.Later;
        var shown = WithNote(Save(2), "BC-TEST: note");
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        network.Respond = async (_, token) =>
        {
            arrived.TrySetResult();
            await taken.Task.WaitAsync(token);
            return Accepted();
        };
        Assert.Equal(2, rounds.WaitingForAnswer().Count);

        var sending = rounds.SendShownAsync(shown, "id");
        Assert.Empty(rounds.WaitingForAnswer());

        await arrived.Task.WaitAsync(Soon, TestContext.Current.CancellationToken);
        Assert.Empty(rounds.WaitingForAnswer());

        // What the next start of a copy that ended here would find: sent already, with the user's words.
        Assert.All(folder.List(), report => Assert.True(report.Approved));
        Assert.All(folder.List(), report => Assert.Equal("BC-TEST: note", report.Report.Note));

        taken.SetResult();
        Assert.Equal(new ErrorReportSendSummary(2, 0), await sending.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Empty(Files());
    }

    /// <summary>
    /// Reports turned down are deleted and not offered again, also one a scanner holds just then, whose file stays: only that
    /// one is left for a later start, which asks anew. A later failure's report waits as always.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task TurnedDown_IsTheLastQuestionAboutThoseReports()
    {
        answer = ErrorReportConsent.Ask;
        var shown = Save(2);
        using (new FileStream(shown[0].Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(1, await rounds.TurnDownAsync(shown));
            Assert.Single(Files());
            Assert.Empty(rounds.WaitingForAnswer());
        }

        var next = folder.Save(shown[1].Report with { Occurred = TestData.Now.AddHours(1) }, processId: 300);
        Assert.Equal(next.Path, Assert.Single(rounds.WaitingForAnswer()).Path);
        Assert.Empty(network.Requests);

        // The next app run knows nothing of this one's answers.
        var later = new ErrorReportRounds(folder, () => answer, () => new ErrorReportSender(new Uri("https://reports.example"), "0.2.16", network));
        Assert.Equal([shown[0].Path, next.Path], later.WaitingForAnswer().Select(report => report.Path));
    }

    /// <summary>
    /// "Send" under an answer that lets nothing go (switched off in the same moment) marks nothing: an approved report would go
    /// by itself at a later start, after the user turned reports on again.
    /// </summary>
    /// <param name="now">The answer.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(ErrorReportConsent.NotAsked)]
    [InlineData(ErrorReportConsent.Off)]
    public async Task Send_Forbidden_MarksNothing(ErrorReportConsent now)
    {
        answer = now;

        Assert.Equal(new ErrorReportSendSummary(0, 0), await rounds.SendShownAsync(Save(1), "id"));

        Assert.Empty(network.Requests);
        Assert.False(Assert.Single(folder.List()).Approved);
    }

    /// <summary>
    /// A second round while one runs sends nothing, so no report goes twice: the reports the user sent in it are approved for
    /// a later start.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task SecondRound_WaitsForALaterStart()
    {
        var earlier = Save(1, approved: true);
        var shown = Save(1);
        var first = rounds.SendKeptAsync(earlier, "id", ErrorReportSending.Manual, ShortWait);

        Assert.Equal(new ErrorReportSendSummary(0, 1), await rounds.SendShownAsync(shown, "id"));
        Assert.Equal(new ErrorReportSendSummary(1, 0), await first.WaitAsync(Soon, TestContext.Current.CancellationToken));

        Assert.Single(network.Requests);
        Assert.True(Assert.Single(folder.List()).Approved);
    }

    /// <summary>An exit ends the wait at once and loses nothing: what the user sent is approved for the next start.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Exit_EndsTheRound_AndKeepsTheReports()
    {
        var round = rounds.SendKeptAsync(Save(2), "id", ErrorReportSending.Manual, TimeSpan.FromMinutes(1));

        rounds.Stop();

        Assert.Equal(new ErrorReportSendSummary(0, 2), await round.WaitAsync(Soon, TestContext.Current.CancellationToken));
        Assert.Empty(network.Requests);
        Assert.Equal([true, true], folder.List().Select(report => report.Approved));

        // None begins any more; a second exit is harmless.
        rounds.Stop();
        Assert.Equal(new ErrorReportSendSummary(0, 2), await rounds.SendKeptAsync(folder.List(), "id", ErrorReportSending.Automatic, TimeSpan.Zero));
        Assert.Empty(network.Requests);
    }

    /// <summary>No reports: nothing is asked of the network, and nothing is counted.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task NoReports_IsNoRound()
    {
        Assert.Equal(new ErrorReportSendSummary(0, 0), await rounds.SendShownAsync([], "id"));
        Assert.Equal(new ErrorReportSendSummary(0, 0), await rounds.SendKeptAsync([], "id", ErrorReportSending.Automatic, TimeSpan.FromMinutes(1)));
        Assert.Empty(network.Requests);
    }

    /// <summary>"Don't send" with nothing running deletes what is kept, temporary files and the waiting note included.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task DontSend_BetweenRounds_DeletesEverything()
    {
        Save(2);
        folder.SaveNote("BC-TEST: note");

        await rounds.FollowAnswerAsync(ErrorReportConsent.Ask);
        Assert.Equal(3, Files().Length);

        await rounds.FollowAnswerAsync(ErrorReportConsent.Off);
        Assert.Empty(Files());
    }

    /// <summary>The Worker's answer for a report it took.</summary>
    /// <returns>202 with an id, as JSON.</returns>
    private static HttpResponseMessage Accepted() => Json(HttpStatusCode.Accepted);

    /// <summary>An answer of the Worker's: every one of them is JSON.</summary>
    /// <param name="status">Its status.</param>
    /// <returns>The answer.</returns>
    private static HttpResponseMessage Json(HttpStatusCode status) =>
        new(status) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };

    /// <summary>An answer of something else on the way: a web page.</summary>
    /// <param name="status">Its status.</param>
    /// <returns>The answer.</returns>
    private static HttpResponseMessage Html(HttpStatusCode status) =>
        new(status) { Content = new StringContent("<html></html>", System.Text.Encoding.UTF8, "text/html") };

    /// <summary>Everything in the reports' folder.</summary>
    /// <returns>Full paths; empty without a folder.</returns>
    private string[] Files() => Directory.Exists(folder.DirectoryPath) ? Directory.GetFiles(folder.DirectoryPath) : [];

    /// <summary>Keeps some reports of one minute each.</summary>
    /// <param name="count">How many.</param>
    /// <param name="approved">Whether the user pressed "Send" for them already.</param>
    /// <returns>The kept reports, oldest first.</returns>
    private List<PendingErrorReport> Save(int count, bool approved = false)
    {
        var kept = new List<PendingErrorReport>();
        for (int i = 0; i < count; i++)
        {
            var report = folder.Save(
                new ErrorReport(ErrorReportKind.Crash, TestData.Now.AddMinutes(i), ErrorReportTests.StoreStamp, "System.Exception", $"BC-TEST {i}", "   at BC.Test()"),
                processId: 100 + i);
            kept.Add(approved ? folder.Approve(report) : report);
        }

        return kept;
    }

    /// <summary>The reports as the window sends them, with the user's note.</summary>
    /// <param name="reports">The kept reports.</param>
    /// <param name="note">The note.</param>
    /// <returns>New report objects under the same files.</returns>
    private static List<PendingErrorReport> WithNote(IReadOnlyList<PendingErrorReport> reports, string note) =>
        [.. reports.Select(report => report with { Report = report.Report with { Note = note } })];
}
