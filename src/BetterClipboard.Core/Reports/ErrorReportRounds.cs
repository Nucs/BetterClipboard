using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Reports;

/// <summary>What a round of sending did (<see cref="ErrorReportRounds"/>).</summary>
/// <param name="Sent">How many reports the Worker took.</param>
/// <param name="Kept">
/// How many could not be sent now and go by themselves at a later start. Zero when the answer no longer lets them go: they
/// are deleted then ("Don't send") or wait for the user ("Ask each time").
/// </param>
public sealed record ErrorReportSendSummary(int Sent, int Kept);

/// <summary>
/// Sends the kept reports to the Worker, one round at a time, under the answer in force at every single report (CLAUDE.md
/// §2.86): "Don't send" given while a round waits, or between two of its reports, stops it before the next one leaves this
/// PC, and what is on its way is cancelled.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the answer is asked again and again:</b> a start's round begins with a wait of half a minute, and each request may
/// take 20 seconds, so the answer it began under can be long out of date. It used to be read once: a user who opened
/// Settings right after a crash and chose "Don't send" still had the report sent, from memory, after its file was deleted
/// (the review of 2026-12-22).
/// </para>
/// <para>
/// <b>One round at a time:</b> a second one sends nothing and leaves its reports for a later start, so no report goes twice.
/// </para>
/// <para>
/// <b>Asked once about each report:</b> what the user sent or turned down no longer waits for an answer
/// (<see cref="WaitingForAnswer"/>) from the moment they pressed the button, not from the moment the network or the drive was
/// done with it. A start by hand looks for waiting reports right after its question: it found the one just sent, still on
/// its way, and opened the next window with it, where a second "Send" would have sent it twice (live, 2026-12-23).
/// </para>
/// <para>
/// Thread-safe. Nothing here runs on the caller's thread beyond a look at the state, except <see cref="FollowAnswerAsync"/>'s
/// and <see cref="Stop"/>'s own request to stop: files, requests and the log are the thread pool's work. Never throws for a
/// file or the network.
/// </para>
/// </remarks>
public sealed class ErrorReportRounds
{
    private readonly ErrorReportFolder folder;
    private readonly Func<ErrorReportConsent> consentNow;
    private readonly Func<ErrorReportSender> newSender;

    /// <summary>
    /// Guards <see cref="current"/>, <see cref="stopped"/> and <see cref="answered"/>; nothing slow happens under it.
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// The files of the reports the user answered about in this app run, as the window showed them. Never emptied: a name is
    /// unique (<see cref="ErrorReportFolder"/>), a run sees a handful, and a file that could not be deleted or renamed just
    /// then stays under its name, which must not bring its question back.
    /// </summary>
    private readonly HashSet<string> answered = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The round that runs; <see langword="null"/> between rounds.</summary>
    private Round? current;

    /// <summary>Whether the app is on its way out (<see cref="Stop"/>): no round begins any more.</summary>
    private bool stopped;

    /// <summary>Creates the rounds of one app run. Nothing is read or sent until a round begins.</summary>
    /// <param name="folder">The kept reports.</param>
    /// <param name="consentNow">
    /// The user's answer <b>at the moment of the call</b> (the settings' current value, never a copy). Called on any thread,
    /// before every report; must not throw.
    /// </param>
    /// <param name="newSender">Makes the sender of one round, which disposes it. Called on the thread pool.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ErrorReportRounds(ErrorReportFolder folder, Func<ErrorReportConsent> consentNow, Func<ErrorReportSender> newSender)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(consentNow);
        ArgumentNullException.ThrowIfNull(newSender);
        this.folder = folder;
        this.consentNow = consentNow;
        this.newSender = newSender;
    }

    /// <summary>
    /// The kept reports the user has not answered about: neither approved (sent, or waiting for a later start), nor sent or
    /// turned down in this app run. Everything that offers reports asks here (a failure's notification, its window, a launch
    /// by hand), never the folder's list alone.
    /// </summary>
    /// <remarks>Reads the folder on the caller's thread: call it on the thread pool.</remarks>
    /// <returns>The reports, oldest first; empty when none waits.</returns>
    public IReadOnlyList<PendingErrorReport> WaitingForAnswer()
    {
        // Listed before the look at the answers: one given while the folder was read counts too.
        var kept = folder.List();
        lock (gate)
        {
            return [.. kept.Where(report => !report.Approved && !answered.Contains(report.Path))];
        }
    }

    /// <summary>
    /// Sends the reports a window shows, at once, because the user pressed "Send" (<see cref="ErrorReportSending.Manual"/>).
    /// What was shown goes, also when its file was deleted meanwhile; what cannot go now stays approved, so a later start sends
    /// it without asking again.
    /// </summary>
    /// <remarks>
    /// Nothing offers them again from the moment this returns its task (<see cref="WaitingForAnswer"/>). They are approved on
    /// disk before anything leaves, not only once a send failed: a copy that ends in the middle (a shutdown, a crash) sends
    /// them at its next start instead of asking about them once more.
    /// </remarks>
    /// <param name="reports">The reports, with the user's note, in the order to send them.</param>
    /// <param name="install">This copy's id (<see cref="ErrorReportChoice.NewInstallId"/>).</param>
    /// <returns>What became of them.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public Task<ErrorReportSendSummary> SendShownAsync(IReadOnlyList<PendingErrorReport> reports, string install)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(install);

        // On the caller's thread, before the first wait: a start goes on, and looks for waiting reports, right after this.
        NoteAnswered(reports);
        return ApproveThenSendAsync(reports, install);
    }

    /// <summary>The work of <see cref="SendShownAsync"/>: the user's "Send" goes on disk, then the reports go.</summary>
    /// <param name="reports">The reports, with the user's note.</param>
    /// <param name="install">This copy's id.</param>
    /// <returns>What became of them.</returns>
    private async Task<ErrorReportSendSummary> ApproveThenSendAsync(IReadOnlyList<PendingErrorReport> reports, string install)
    {
        // Under an answer that lets nothing go, nothing is marked either (the round below sends nothing then).
        var approved = await Task.Run(() => ErrorReportChoice.MaySend(consentNow(), ErrorReportSending.Manual)
            ? [.. reports.Select(folder.Approve)]
            : reports).ConfigureAwait(false);
        return await RunAsync(approved, install, ErrorReportSending.Manual, TimeSpan.Zero, onlyKept: false).ConfigureAwait(false);
    }

    /// <summary>
    /// The user turned down the reports a window shows ("Don't send"): they are deleted, and nothing offers them again from
    /// the moment this returns its task, also one whose file cannot be deleted just now (a scanner holds it).
    /// </summary>
    /// <param name="reports">The reports.</param>
    /// <returns>How many are gone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reports"/> is <see langword="null"/>.</exception>
    public Task<int> TurnDownAsync(IReadOnlyList<PendingErrorReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        NoteAnswered(reports);
        return Task.Run(() => reports.Count(folder.Delete));
    }

    /// <summary>Remembers that the user answered about reports (<see cref="answered"/>).</summary>
    /// <param name="reports">The reports, under the files the window showed.</param>
    private void NoteAnswered(IReadOnlyList<PendingErrorReport> reports)
    {
        lock (gate)
        {
            answered.UnionWith(reports.Select(report => report.Path));
        }
    }

    /// <summary>
    /// Sends reports a start found in the folder, after a wait: all of them under "Automatically"
    /// (<see cref="ErrorReportSending.Automatic"/>), the ones the user already pressed "Send" for under "Ask each time"
    /// (<see cref="ErrorReportSending.Manual"/>). One whose file is gone by then does not go: whoever deleted it did not
    /// want it sent.
    /// </summary>
    /// <param name="reports">The reports, in the order to send them.</param>
    /// <param name="install">This copy's id (<see cref="ErrorReportChoice.NewInstallId"/>).</param>
    /// <param name="sending">Whether the user sent them or they go by themselves (the Worker records which).</param>
    /// <param name="delay">How long to wait first; an answer that forbids the round ends the wait at once.</param>
    /// <returns>What became of them.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public Task<ErrorReportSendSummary> SendKeptAsync(IReadOnlyList<PendingErrorReport> reports, string install, ErrorReportSending sending, TimeSpan delay) =>
        RunAsync(reports, install, sending, delay, onlyKept: true);

    /// <summary>
    /// Follows a new answer: a round it does not allow (<see cref="ErrorReportChoice.MaySend"/>) stops, its wait and its
    /// request with it, and "Don't send" deletes everything kept. Call it for every change of the answer, after the change
    /// is what <c>consentNow</c> gives.
    /// </summary>
    /// <param name="consent">The new answer.</param>
    /// <returns>A task that completes once the round was told to stop and the files are deleted; it never faults.</returns>
    public async Task FollowAnswerAsync(ErrorReportConsent consent)
    {
        await CancelAsync(round => !ErrorReportChoice.MaySend(consent, round.Sending)).ConfigureAwait(false);
        if (consent != ErrorReportConsent.Off)
        {
            return;
        }

        int deleted = await Task.Run(folder.DeleteAll).ConfigureAwait(false);
        if (deleted > 0)
        {
            AppLog.Info($"Error reports: deleted {deleted} kept report file(s), since they are not to be sent.");
        }
    }

    /// <summary>
    /// The app exits: the round that runs stops, and none begins any more. What was not sent stays for the next start. Returns
    /// at once; the round ends on the thread pool.
    /// </summary>
    public void Stop()
    {
        lock (gate)
        {
            stopped = true;
        }

        _ = CancelAsync(_ => true);
    }

    /// <summary>Cancels the round that runs, if it is one of those asked for.</summary>
    /// <param name="which">Whether a round is to stop; called under the lock.</param>
    /// <returns>A task that completes once the round was told.</returns>
    private Task CancelAsync(Func<Round, bool> which)
    {
        lock (gate)
        {
            // Asynchronously: what a cancelled wait goes on with (files, the log) must not run on the caller's thread, which
            // is the app's window thread, nor under this lock.
            return current is { } round && which(round) ? round.Cancellation.CancelAsync() : Task.CompletedTask;
        }
    }

    /// <summary>One round (see <see cref="SendShownAsync"/> and <see cref="SendKeptAsync"/>).</summary>
    /// <param name="reports">The reports, in the order to send them.</param>
    /// <param name="install">This copy's id.</param>
    /// <param name="sending">How they go.</param>
    /// <param name="delay">How long to wait first.</param>
    /// <param name="onlyKept">Whether a report whose file is gone is left out.</param>
    /// <returns>What became of them.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    private async Task<ErrorReportSendSummary> RunAsync(IReadOnlyList<PendingErrorReport> reports, string install, ErrorReportSending sending, TimeSpan delay, bool onlyKept)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(install);
        if (reports.Count == 0)
        {
            return new ErrorReportSendSummary(0, 0);
        }

        var round = new Round(sending);
        bool begins;
        lock (gate)
        {
            begins = current is null && !stopped;
            if (begins)
            {
                current = round;
            }
        }

        if (!begins)
        {
            // Another round runs (the start's, while the window's "Send" was pressed), or the app exits: these wait for a
            // later start.
            return new ErrorReportSendSummary(0, await Task.Run(() => KeepForLater(reports, sending)).ConfigureAwait(false));
        }

        int sent = 0, refused = 0, gone = 0, next = 0;
        var passedOver = new List<PendingErrorReport>();
        try
        {
            // Off the caller's thread from here on, also without a wait.
            await Task.Delay(delay, round.Cancellation.Token).ConfigureAwait(false);
            await Task.Run(SendAllAsync, round.Cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The answer changed or the app exits: what did not go is handled below.
        }
        finally
        {
            lock (gate)
            {
                current = null;
            }
        }

        List<PendingErrorReport> waiting = [.. passedOver, .. reports.Skip(next)];
        int kept = waiting.Count == 0 ? 0 : await Task.Run(() => KeepForLater(waiting, sending)).ConfigureAwait(false);
        AppLog.Info($"Error reports: sent {sent} of {reports.Count} ({(sending == ErrorReportSending.Automatic ? "automatically" : "as the user chose")})"
            + (refused > 0 ? $"; the Worker refused {refused}, which were deleted" : string.Empty)
            + (gone > 0 ? $"; {gone} were deleted meanwhile" : string.Empty)
            + (kept > 0 ? $"; {kept} could not be sent now and wait for a later start" : string.Empty)
            + (waiting.Count > kept ? $"; {waiting.Count - kept} were not sent, since the answer changed" : string.Empty) + ".");
        return new ErrorReportSendSummary(sent, kept);

        // Sends one after the other. The first one that does not arrive ends the round: the network is down or the Worker
        // busy, and the rest would wait as long for nothing. One that something in between turned away (a company's proxy that
        // dislikes this very text) stays kept, and the next one is tried, or it would hold up all others for a month.
        async Task SendAllAsync()
        {
            using var sender = newSender();
            for (; next < reports.Count; next++)
            {
                round.Cancellation.Token.ThrowIfCancellationRequested();

                // The answer now, not the one the round began under; asked here too, because a new answer is what the settings
                // say a moment before anyone calls FollowAnswerAsync.
                if (!ErrorReportChoice.MaySend(consentNow(), sending))
                {
                    return;
                }

                var report = reports[next];
                if (onlyKept && !File.Exists(report.Path))
                {
                    gone++;
                    continue;
                }

                switch (await sender.SendAsync(report.Report.ToBody(install, sending), round.Cancellation.Token).ConfigureAwait(false))
                {
                    case ErrorReportSendResult.Sent:
                        folder.Delete(report);
                        sent++;
                        break;
                    case ErrorReportSendResult.Refused:
                        folder.Delete(report);
                        refused++;
                        break;
                    case ErrorReportSendResult.Blocked:
                        passedOver.Add(report);
                        break;
                    default:
                        return;
                }
            }
        }
    }

    /// <summary>
    /// Leaves reports for a later start. The ones the user sent are marked as approved first, so they go without another
    /// question; nothing is marked (nor brought back) once the answer no longer lets them go.
    /// </summary>
    /// <param name="reports">The reports that did not go.</param>
    /// <param name="sending">How they were being sent.</param>
    /// <returns>How many go by themselves at a later start: all, or none after such an answer.</returns>
    private int KeepForLater(IReadOnlyList<PendingErrorReport> reports, ErrorReportSending sending)
    {
        if (!ErrorReportChoice.MaySend(consentNow(), sending))
        {
            return 0;
        }

        if (sending == ErrorReportSending.Manual)
        {
            foreach (var report in reports)
            {
                folder.Approve(report);
            }
        }

        return reports.Count;
    }

    /// <summary>One round that runs.</summary>
    /// <param name="sending">How its reports go, which decides whether an answer allows it.</param>
    private sealed class Round(ErrorReportSending sending)
    {
        /// <summary>How its reports go.</summary>
        public ErrorReportSending Sending { get; } = sending;

        /// <summary>
        /// Stops it. Never disposed, on purpose: without a timer or a wait handle there is nothing to give back, while a
        /// cancel that arrives as the round ends would throw on a disposed one.
        /// </summary>
        public CancellationTokenSource Cancellation { get; } = new();
    }
}
