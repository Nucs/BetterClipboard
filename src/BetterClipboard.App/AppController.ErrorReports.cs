using BetterClipboard.App.Views;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Updates;

namespace BetterClipboard.App;

/// <summary>
/// Error reports (CLAUDE.md §2.86): when BetterClipboard crashes or freezes, a report of it (the error, where in the code, the
/// app's and Windows' versions) can go to the developer's Worker (<c>https://reports.nucs.dev</c>), which files a public
/// GitHub issue through opensource-monitors. The owner's choices of 2026-12-14: opt in, asked once after the update in a window
/// of its own that shows what is sent; after a failure under "Ask each time", a notification that opens the report.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who writes a report.</b> The app itself, as a .NET exception ends it (<see cref="ErrorReportCapture"/>), and the crash
/// watcher, after a freeze (with the UI thread's stack, <see cref="FrozenStackReader"/>) or a native fault (from the exit
/// code). Both write into <c>&lt;data&gt;\error-reports</c> (<see cref="ErrorReportFolder"/>), and only while the answer is
/// not "Don't send". Nothing leaves the PC there.
/// </para>
/// <para>
/// <b>What a start does with them</b> (<see cref="StartErrorReports"/>), by the answer: never answered, the question window
/// shows them at the end of the start; "Don't send" deletes them; "Ask each time" and "Not now" show a notification for a
/// report of the last hour (the start right after the failure), and send the ones the user already approved; "Automatically"
/// sends them half a minute after the start. A report that could not be sent stays for a later start, at most 30 days.
/// </para>
/// <para>
/// <b>Asked once</b> (the owner, 2026-12-23: "we are missing 'dont ask again'", "the 2nd dialog never shows again after
/// answer"): every window's first step has "Don't ask again", which is "Don't send" for good; "Automatically, or ask each
/// time?" comes once (<see cref="ErrorReportChoice.AsksAboutAutomatic"/>); a report answered about is not offered again
/// (<see cref="ErrorReportRounds.WaitingForAnswer"/>); and the answer has a second copy in the history, for the stay on an
/// older version that drops it from the settings (<see cref="ErrorReportAnswerCopy"/>).
/// </para>
/// <para>
/// <b>A new answer is followed at once</b>, whatever is under way (<see cref="ErrorReportRounds"/>): "Don't send" stops a
/// round that waits or sends, deletes what is kept, and closes a window that still offers it; a question still open closes
/// with any answer given in Settings, which it would replace otherwise.
/// </para>
/// <para>
/// <b>A launch by hand</b> (<see cref="ShowForLaunch"/>) opens the failure window instead of Settings while reports wait for
/// the user's answer (<see cref="ErrorReportChoice.LaunchOpensReports"/>): the Microsoft Store
/// edition's notification is a toast whose click Windows turns into a launch of the packaged app, which used to open
/// Settings, so its report could not be reached (the review of 2026-12-21).
/// </para>
/// <para>
/// <b>The user's note</b> ("What were you doing?", every window's first step): sent with the reports the window shows
/// (<see cref="ErrorReport.Note"/>), kept with a report that could not be sent now, and, written over the question's example
/// when no failure had happened yet, kept for the next report (<see cref="ErrorReportFolder.SaveNote"/>): that report's
/// window opens with it, or "Automatically" sends it along. It goes with "Don't send" like everything else.
/// </para>
/// <para>
/// <b>An isolated instance</b> (<c>BETTERCLIPBOARD_DATA_DIR</c>) keeps, asks and sends nothing unless a test gave it a
/// stand-in Worker (<see cref="ErrorReportSender.OriginVariable"/>): end-to-end tests run isolated instances, and a question
/// window in each would stop them; the installed app always sends to the real Worker.
/// </para>
/// <para>
/// <b>Footgun:</b> the crash watcher learns the folder at its start (<see cref="NewCrashWatchLaunch"/>). A watcher started
/// while reports were off writes none until the next start; one started while they were on still writes after they are
/// turned off, and the next start deletes what it wrote.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>The tag of a failure's notification: a click opens its report (<see cref="OnNotificationClicked"/>).</summary>
    private const string ErrorReportNotificationTag = "error-report";

    /// <summary>
    /// How long after the start "Automatically" waits before it sends: the start's own work goes first, and at sign-in the
    /// network may need a moment.
    /// </summary>
    private static readonly TimeSpan ErrorReportSendDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How recent a report must be for a start that asks each time to show its notification: the start right after the
    /// failure (the crash watcher's, two seconds later), not every start for a month. Older ones wait in Settings' answer.
    /// </summary>
    private static readonly TimeSpan ErrorReportNotifyWithin = TimeSpan.FromHours(1);

    /// <summary>Cancels the notification's wait when the app exits (the sending has a stop of its own, <see cref="ErrorReportRounds.Stop"/>).</summary>
    private readonly CancellationTokenSource errorReportStop = new();

    /// <summary>The kept reports; <see langword="null"/> while this copy keeps none (an isolated instance without a stand-in Worker).</summary>
    private ErrorReportFolder? errorReports;

    /// <summary>Where reports go (the Worker, or a test's stand-in); <see langword="null"/> exactly when <see cref="errorReports"/> is.</summary>
    private Uri? errorReportOrigin;

    /// <summary>How this copy was installed, as its reports name it; set with <see cref="errorReports"/>.</summary>
    private string? errorReportEdition;

    /// <summary>The answer the capture and the folder follow now (UI thread), to see a change to "Don't send".</summary>
    private ErrorReportConsent appliedErrorReportConsent;

    /// <summary>The error-report window while it shows (UI thread); <see langword="null"/> otherwise.</summary>
    private ErrorReportWindow? errorReportWindow;

    /// <summary>Sends the reports, under the answer in force at each one; <see langword="null"/> exactly when <see cref="errorReports"/> is.</summary>
    private ErrorReportRounds? errorReportRounds;

    /// <summary>The user's answer now (<see cref="AppSettings.ErrorReports"/>).</summary>
    private ErrorReportConsent ErrorReportConsentNow => ErrorReportChoice.Parse(settings?.Current.ErrorReports);

    /// <summary>
    /// Whether a new start would show the question (never answered, and this copy reports): the silent restart then does not
    /// happen at all (<see cref="SilentRestartState.ErrorReportQuestionWouldBeAsked"/>), as for the language picker.
    /// </summary>
    private bool ErrorReportQuestionWouldBeAsked => errorReports is not null && ErrorReportConsentNow == ErrorReportConsent.NotAsked && settings?.HasUnreadFile != true;

    /// <summary>Whether this start shows the question at its end: it would be asked, and this is no silent restart (which shows nothing).</summary>
    private bool ErrorReportQuestionDue => ErrorReportQuestionWouldBeAsked && !options.IsSilentRestart;

    /// <summary>
    /// Starts error reports at the end of the start, before crash recovery (whose watcher learns the folder from here), UI
    /// thread: decides whether this copy reports at all, takes a lost answer back, sets up the crash capture, and handles the
    /// reports kept since the last run on the thread pool (see the class remarks). Never throws: without reports,
    /// BetterClipboard works as before.
    /// </summary>
    /// <param name="store">The opened history, which holds the answer's second copy (<see cref="ErrorReportAnswerCopy"/>).</param>
    private void StartErrorReports(ClipStore store)
    {
        try
        {
            errorReportOrigin = ErrorReportSender.OriginFor(paths.InstanceScope is not null, Environment.GetEnvironmentVariable(ErrorReportSender.OriginVariable));
            if (errorReportOrigin is null)
            {
                AppLog.Info($"Error reports: this isolated instance has no stand-in Worker ({ErrorReportSender.OriginVariable}), so it keeps, asks and sends nothing.");
                return;
            }

            // Before anything looks at the answer, the question at the end of this start included.
            RestoreErrorReportAnswer(store);
            errorReportEdition = ErrorReportEditionOfThisCopy();
            errorReports = new ErrorReportFolder(paths.ErrorReportsDirectory);
            var origin = errorReportOrigin;
            errorReportRounds = new ErrorReportRounds(errorReports, () => ErrorReportConsentNow, () => new ErrorReportSender(origin, Version));
            var consent = ErrorReportConsentNow;
            ApplyErrorReportCapture(consent);
            AppLog.Info($"Error reports: {DescribeErrorReportConsent(consent)} (this copy: {errorReportEdition}).");

            _ = CopyErrorReportAnswerAsync(compareFirst: true);

            // An id is needed only by a start that may send; made here, on the UI thread, where settings are written.
            string? install = ErrorReportChoice.MaySend(consent, ErrorReportSending.Manual) ? EnsureErrorReportInstallId() : null;
            _ = Task.Run(() => HandleKeptErrorReportsAsync(consent, install));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            errorReports = null;
            errorReportRounds = null;
            errorReportOrigin = null;
            ErrorReportCapture.Configure(null, null);
            AppLog.Warn($"Error reports are off for this run: {ex.Message}");
        }
    }

    /// <summary>
    /// Takes the user's answer back from the history when the settings have none (<see cref="ErrorReportAnswerCopy"/>), UI
    /// thread, at the start. Read on this thread, because the start decides right after it whether to ask; a start whose
    /// settings have their answer reads nothing. Never throws.
    /// </summary>
    /// <param name="store">The opened history.</param>
    private void RestoreErrorReportAnswer(ClipStore store)
    {
        if (ErrorReportConsentNow != ErrorReportConsent.NotAsked)
        {
            return;
        }

        try
        {
            if (ErrorReportAnswerCopy.ToRestore(Settings.Current.ErrorReports, Settings.HasUnreadFile, store.GetStateValue(ErrorReportAnswerCopy.StateName)) is not { } answer)
            {
                return;
            }

            Settings.Update(s => s with { ErrorReports = answer });
            AppLog.Info("Error reports: the settings had no answer, as after a stay on a version that does not know it; the one given before is in force again.");
        }
        catch (Exception ex)
        {
            // Nothing the start may fail over: at worst the question comes once more.
            AppLog.Warn($"Error reports: the history could not be asked for an earlier answer ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Brings the answer's second copy in the history in step with the settings (<see cref="ErrorReportAnswerCopy.ToKeep"/>).
    /// UI thread. Never throws: without the copy, only a stay on an older version would bring the question back.
    /// </summary>
    /// <param name="compareFirst">
    /// Whether to read the copy and write only what differs: for a start, whose copy nearly always says the same. A change of
    /// the answer is written without a look: the history's queue takes two quick changes in their order, while a read between
    /// them would still find the copy from before the first, and could leave that one standing.
    /// </param>
    /// <returns>A task completing once the copy is written, or found right.</returns>
    private async Task CopyErrorReportAnswerAsync(bool compareFirst)
    {
        try
        {
            string? copy = compareFirst ? await History.GetStateValueAsync(ErrorReportAnswerCopy.StateName).ConfigureAwait(true) : null;

            // Back on the UI thread, where every change of the answer is followed: this is the newest one, not the start's.
            if (ErrorReportAnswerCopy.ToKeep(Settings.Current.ErrorReports, copy) is { } answer)
            {
                await History.SetStateValueAsync(ErrorReportAnswerCopy.StateName, answer).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Error reports: the answer could not be copied into the history ({ex.GetType().Name}: {ex.Message}); the settings have it.");
        }
    }

    /// <summary>
    /// Follows a change of Settings › Privacy › <em>Error reports</em> (UI thread; idempotent): the crash capture follows the
    /// answer, the history's copy too, what is being sent stops when the answer no longer allows it, "Don't send" deletes what
    /// was kept, and a report window the answer settled closes.
    /// </summary>
    /// <param name="next">The settings now.</param>
    private void ApplyErrorReportSetting(AppSettings next)
    {
        if (errorReportRounds is not { } rounds || exiting)
        {
            return;
        }

        var consent = ErrorReportChoice.Parse(next.ErrorReports);
        if (consent == appliedErrorReportConsent)
        {
            return;
        }

        var before = appliedErrorReportConsent;
        ApplyErrorReportCapture(consent);
        AppLog.Info($"Error reports: {DescribeErrorReportConsent(consent)} (was: {DescribeErrorReportConsent(before)}).");
        _ = CopyErrorReportAnswerAsync(compareFirst: false);

        // The crash watcher got the folder (or none) on its command line for the answer it started under, and nothing tells
        // a running one otherwise: it is replaced when that changes. Otherwise a "Don't send" given in the question (the
        // watcher starts before it is answered) would still have the next freeze's stack read and written down, until the
        // next start; found by the live test (CLAUDE.md §2.86).
        if (ErrorReportChoice.ChangesKeeping(before, consent))
        {
            ReplaceCrashWatch(ErrorReportChoice.KeepsReports(consent) ? "error reports are kept again" : "error reports are no longer kept");
        }

        // Not awaited: it stops the sending and deletes on the thread pool, and never faults.
        _ = rounds.FollowAnswerAsync(consent);

        // The window's own answers arrive here after it closed, so one that is still open was answered over its head.
        if (errorReportWindow is { } window && ErrorReportChoice.ClosesWindow(window.Mode, window.IsAtSecondStep, consent))
        {
            window.Withdraw();
        }
    }

    /// <summary>Sets up the crash capture for an answer: reports are kept for every answer but "Don't send" (UI thread).</summary>
    /// <param name="consent">The answer.</param>
    private void ApplyErrorReportCapture(ErrorReportConsent consent)
    {
        appliedErrorReportConsent = consent;
        if (errorReports is { } folder && errorReportEdition is { } edition && ErrorReportChoice.KeepsReports(consent))
        {
            ErrorReportCapture.Configure(folder, ErrorReportStamps.ForThisCopy(edition));
        }
        else
        {
            ErrorReportCapture.Configure(null, null);
        }
    }

    /// <summary>
    /// What a start does with the reports kept since the last run (see the class remarks), on the thread pool. Failures are
    /// logged: the reports stay for the next start.
    /// </summary>
    /// <param name="consent">The answer at the start.</param>
    /// <param name="install">This copy's id, for a start that may send; <see langword="null"/> otherwise.</param>
    /// <returns>A task that completes once the kept reports were handled (sends included).</returns>
    private async Task HandleKeptErrorReportsAsync(ErrorReportConsent consent, string? install)
    {
        try
        {
            if (errorReports is not { } folder || errorReportRounds is not { } rounds)
            {
                return;
            }

            if (consent == ErrorReportConsent.Off)
            {
                // Also without a report: a note, or half a file a crash left, would stay behind "Don't send" otherwise.
                await rounds.FollowAnswerAsync(consent).ConfigureAwait(false);
                return;
            }

            var now = DateTimeOffset.UtcNow;
            folder.Prune(now);
            var kept = folder.List();
            if (kept.Count == 0)
            {
                return;
            }

            switch (consent)
            {
                case ErrorReportConsent.Automatic:
                    // A note written over the question's example, before any failure, goes with the first reports that go;
                    // spent once one of them arrived, kept for a later start while none could be sent.
                    string note = folder.ReadNote();
                    var sending = note.Length > 0 ? WithNote(kept, note) : kept;
                    var result = await rounds.SendKeptAsync(sending, install!, ErrorReportSending.Automatic, ErrorReportSendDelay).ConfigureAwait(false);
                    if (note.Length > 0 && result.Sent > 0 && folder.DeleteNote())
                    {
                        AppLog.Info("Error reports: the note written before the first failure went with the report(s).");
                    }

                    break;
                case ErrorReportConsent.Ask or ErrorReportConsent.Later:
                    // The ones the user pressed "Send" for, whose sending failed: they go without asking again, each with the
                    // note it was sent with (kept in its file).
                    var approved = kept.Where(report => report.Approved).ToList();
                    var fresh = kept.Where(report => !report.Approved && now - report.Report.Occurred <= ErrorReportNotifyWithin).ToList();

                    // Not for a start by hand: it opens the failure window itself, at its end (ShowForLaunch), and a
                    // notification on top would only offer the same window again. After the crash watcher's restart it
                    // waits first (ErrorReportChoice.NotifyDelay): a copy that fails again at once leaves no orphan.
                    if (fresh.Count > 0 && !options.IsSilentRestart && options.Background)
                    {
                        _ = NotifyErrorReportsAfterAsync(ErrorReportChoice.NotifyDelay(startedAgainAfterFailure: options.WatchedBy is not null));
                    }

                    if (approved.Count > 0)
                    {
                        await rounds.SendKeptAsync(approved, install!, ErrorReportSending.Manual, ErrorReportSendDelay).ConfigureAwait(false);
                    }

                    break;
                default:
                    // Never answered: the question at the end of the start shows them.
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Error reports: the kept reports could not be read ({ex.Message}); they wait for the next start.");
        }
    }

    /// <summary>
    /// Shows the failure notification after a wait (thread pool), for the reports that still wait then: a launch by hand
    /// meanwhile may have opened them (and the user answered), and the copy may be on its way out. Never throws.
    /// </summary>
    /// <param name="delay">
    /// How long to wait first (<see cref="ErrorReportChoice.NotifyDelay"/>): zero, or the crash watcher's restart's wait, so
    /// a copy that fails again at once never shows a notification Windows would keep on screen, orphaned.
    /// </param>
    /// <returns>A task completing once the notification was asked for, or found not needed.</returns>
    private async Task NotifyErrorReportsAfterAsync(TimeSpan delay)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                AppLog.Info($"Error reports: the notification waits {delay.TotalSeconds:0} s after the crash watcher's restart, so a copy that fails again at once leaves none on screen.");
                await Task.Delay(delay, errorReportStop.Token).ConfigureAwait(false);
            }

            if (errorReportRounds is not { } rounds || ClosingDown)
            {
                return;
            }

            // Read again: what still waits now, not what waited at the start.
            var now = DateTimeOffset.UtcNow;
            var fresh = rounds.WaitingForAnswer().Where(report => now - report.Report.Occurred <= ErrorReportNotifyWithin).ToList();
            if (fresh.Count > 0)
            {
                ui.TryEnqueueGuarded(() => NotifyErrorReports(fresh));
            }
        }
        catch (OperationCanceledException)
        {
            // The app exits during the wait: no notification of a copy that goes.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Error reports: the kept reports could not be read for the notification ({ex.Message}).");
        }
    }

    /// <summary>
    /// The notification after a failure under "Ask each time" and "Not now" (UI thread): it says what happened and that a
    /// click sends the developer a report. Shown once, at the start right after the failure
    /// (<see cref="ErrorReportNotifyWithin"/>), and not while the report window shows (the user has the reports in front of
    /// them already).
    /// </summary>
    /// <param name="fresh">The failures' reports, oldest first.</param>
    private void NotifyErrorReports(IReadOnlyList<PendingErrorReport> fresh)
    {
        if (ClosingDown || tray is null || errorReportWindow is not null)
        {
            return;
        }

        string title = fresh.Count == 1 && fresh[0].Report.Kind == ErrorReportKind.Freeze
            ? UiText.Translate("BetterClipboard stopped responding")
            : UiText.Translate("BetterClipboard closed because of an error");
        tray.ShowNotification(title, UiText.Translate("It started again. Click to send the developer a report."), ErrorReportNotificationTag);
        AppLog.Info($"Error reports: a notification offers {fresh.Count} report(s) of the last hour ({DescribeErrorReportConsent(ErrorReportConsentNow)}).");
    }

    /// <summary>
    /// A failure's notification was clicked, or a launch by hand found reports waiting (UI thread): the window opens with the
    /// reports waiting, exactly as they would be sent, its note box holding a note that waited for them, and "Send", "Don't
    /// send" or "Don't ask again" (see <see cref="ErrorReportWindow"/>). With the window open already, it only comes to the
    /// front.
    /// </summary>
    /// <returns>A task that completes once the window closed and its answer was carried out; never throws.</returns>
    private async Task OfferKeptErrorReportsAsync()
    {
        if (errorReportWindow is { } open)
        {
            open.BringToFront();
            return;
        }

        if (errorReports is not { } folder || errorReportRounds is not { } rounds || ClosingDown)
        {
            return;
        }

        try
        {
            var (waiting, pendingNote) = await Task.Run(() => (rounds.WaitingForAnswer(), folder.ReadNote()));
            if (waiting.Count == 0 || ClosingDown || errorReportWindow is not null)
            {
                return;
            }

            // The box opens with the note written before the first failure, else with one a report carries already (its
            // approval failed halfway, ErrorReportFolder.Approve), so what the box shows is what goes.
            string initialNote = pendingNote.Length > 0
                ? pendingNote
                : waiting.Select(report => report.Report.Note).FirstOrDefault(note => note.Length > 0) ?? string.Empty;
            string install = EnsureErrorReportInstallId();
            var window = new ErrorReportWindow(
                this,
                ErrorReportWindowMode.Failure,
                note => ErrorReportsText(WithNote(waiting, note), install, ErrorReportSending.Manual),
                waiting.Count,
                waiting.Count == 1 ? waiting[0].Report.Kind : null,
                initialNote,
                note => rounds.SendShownAsync(WithNote(waiting, note), install),
                () => ErrorReportChoice.AsksAboutAutomatic(ErrorReportConsentNow));
            errorReportWindow = window;
            window.Present();
            var answer = await window.Answer;
            errorReportWindow = null;
            RequestMemoryReclaim("the error report window closed", SettingsClosedReclaimDelay);
            if (exiting)
            {
                return;
            }

            if (window.ClosedFromOutside)
            {
                // No answer: the reports wait, as a question closed from outside does (CLAUDE.md §2.82), and so does the note.
                TakeCloseRequest(window.ClosedByAnotherProgram ? "another program closed the error report window" : "the error report window", cameEarlier: false);
                return;
            }

            if (window.Withdrawn)
            {
                AppLog.Info("The error report window closed: Settings answered it.");
                if (!answer.SendShown)
                {
                    // "Don't send", which deleted the reports and the note: nothing is left to do.
                    return;
                }

                // Past its "Send", so its reports went, and the note with them, as below. Settings' answer stands.
            }

            // The note that waited was in the box: it went with these reports, or the user turned them down with it in view.
            // Either way it was used, and the next report starts with an empty box.
            if (pendingNote.Length > 0)
            {
                await Task.Run(folder.DeleteNote);
            }

            if (!answer.SendShown)
            {
                int deleted = await rounds.TurnDownAsync(waiting);
                AppLog.Info($"Error reports: the user chose not to send {deleted} report(s); they were deleted.");
            }

            // "Don't ask again", or the second step's answer: "Ask each time" is saved too, or the next report would ask it
            // again. "Send" and "Don't send" alone leave the answer as it is.
            if (answer.Consent is { } consent)
            {
                Settings.Update(s => s with { ErrorReports = ErrorReportChoice.NameOf(consent) });
            }
        }
        catch (Exception ex)
        {
            // Never stuck behind a broken window: the reports stay for the next notification.
            errorReportWindow = null;
            AppLog.Error("The error report window failed; the reports stay kept.", ex);
        }
    }

    /// <summary>
    /// The question, at the end of a start that may show one (UI thread): the window with "Send reports", "Not now" or "Don't
    /// ask again", and after the first, "Automatically" or "Ask each time", over a report kept since the last run or an example
    /// with this PC's values. Saves the answer, sends what the user saw (with their note) when they said yes, and deletes it
    /// when they said no. A note written over the example waits for the next report, also after "Not now": that report's
    /// window shows it before anything goes (<see cref="ErrorReportFolder.SaveNote"/>).
    /// </summary>
    /// <returns>
    /// A task giving whether the start goes on: <see langword="false"/> when the window closed through an exit (Windows or
    /// another program closed it, or the app is exiting); <see langword="true"/> otherwise, also after a failure (logged:
    /// the question comes again at the next start).
    /// </returns>
    private async Task<bool> AskAboutErrorReportsAsync()
    {
        if (errorReports is not { } folder || errorReportRounds is not { } rounds)
        {
            return true;
        }

        try
        {
            var kept = await Task.Run(folder.List);
            if (ClosingDown)
            {
                return false;
            }

            string install = EnsureErrorReportInstallId();
            var example = ExampleErrorReport();
            Func<string, string> render = kept.Count > 0
                ? note => ErrorReportsText(WithNote(kept, note), install, ErrorReportSending.Manual)
                : note => (example with { Note = ErrorReport.NoteAsSent(note) }).ToBodyText(install, ErrorReportSending.Manual);
            var window = new ErrorReportWindow(
                this,
                ErrorReportWindowMode.Question,
                render,
                kept.Count,
                kept.Count == 1 ? kept[0].Report.Kind : null,
                initialNote: string.Empty,
                send: null,
                asksAboutAutomatic: null);
            errorReportWindow = window;
            window.Present();
            var answer = await window.Answer;
            errorReportWindow = null;
            RequestMemoryReclaim("the error report question closed", SettingsClosedReclaimDelay);
            if (exiting)
            {
                return false;
            }

            if (window.ClosedFromOutside)
            {
                // Nobody answered: nothing is saved, so the next start asks again (the language picker's rule, CLAUDE.md §2.82).
                AppLog.Info("The error report question was closed from outside (Windows or another program): nothing is saved, and the next start asks again.");
                TakeCloseRequest(window.ClosedByAnotherProgram ? "another program closed the error report question" : "the error report question's window", cameEarlier: false);
                return false;
            }

            if (window.Withdrawn)
            {
                // Settings › Privacy answered it: that answer stands, and the reports follow it (sent at the next start, offered
                // at the next launch by hand, or deleted already).
                AppLog.Info("The error report question closed: it was answered in Settings.");
                return true;
            }

            var consent = answer.Consent ?? ErrorReportConsent.Off;
            Settings.Update(s => s with { ErrorReports = ErrorReportChoice.NameOf(consent) });
            AppLog.Info($"Error reports: the question was answered: {DescribeErrorReportConsent(consent)}.");
            if (consent == ErrorReportConsent.Off)
            {
                // ApplyErrorReportSetting deletes what was kept, as for a change in Settings; the note was never kept.
                return true;
            }

            if (answer.SendShown && kept.Count > 0)
            {
                // Not awaited: the network may take its time, and the start goes on. A start by hand looks for reports that
                // wait right after this, and these no longer do (ErrorReportRounds.WaitingForAnswer).
                _ = rounds.SendShownAsync(WithNote(kept, answer.Note), install);
            }
            else if (kept.Count > 0)
            {
                // "Don't send", or the window closed: these reports and no others; the next failure asks again.
                int deleted = await rounds.TurnDownAsync(kept);
                AppLog.Info($"Error reports: the user chose not to send {deleted} report(s); they were deleted.");
            }
            else if (ErrorReport.NoteAsSent(answer.Note) is { Length: > 0 } note)
            {
                // Over the example nothing failed yet: the words wait for the next report, as the hint under the box said
                // (the owner's choice), on the thread pool like every write of the folder.
                _ = Task.Run(() =>
                {
                    bool saved = folder.SaveNote(note);
                    AppLog.Info(saved
                        ? $"Error reports: a note of {note.Length} characters waits for the next report."
                        : "Error reports: the note written in the question could not be kept; the next report goes without it.");
                });
            }

            return true;
        }
        catch (Exception ex)
        {
            errorReportWindow = null;
            AppLog.Error("The error report question failed; it is asked again at the next start.", ex);
            return true;
        }
    }

    /// <summary>
    /// The question's place in a start that asks no language (see <see cref="StartCore"/>): the question, then what the start
    /// does next (the panel's warm-up, what a launch by hand opens, the panel the crash watcher asked to restore).
    /// </summary>
    /// <param name="showSettingsAfter">
    /// Whether this start is a launch by hand (a plain launch), which ends with <see cref="ShowForLaunch"/>: Settings, or the
    /// reports that wait for an answer.
    /// </param>
    /// <param name="restorePanel">Whether the crash watcher asked for the panel (<see cref="CrashWatch.RestorePanelSwitch"/>).</param>
    /// <returns>A task completing once the start continued; never throws.</returns>
    private async Task AskAboutErrorReportsThenContinueAsync(bool showSettingsAfter, bool restorePanel)
    {
        bool goOn = await AskAboutErrorReportsAsync();
        if (!goOn || ClosingDown)
        {
            return;
        }

        _ = WarmUpFlyoutAsync();
        if (showSettingsAfter)
        {
            ShowForLaunch();
        }

        if (restorePanel)
        {
            ui.TryEnqueueGuarded(RestorePanelAfterCrash);
        }
    }

    /// <summary>
    /// What a launch by hand opens (UI thread): a second launch while BetterClipboard runs (the Start menu, a double click,
    /// the Microsoft Store edition's failure notification, which Windows turns into a launch), and the end of a plain start.
    /// The failure window while reports wait for the user's answer, or the error-report window brought back to the front while
    /// it shows; Settings otherwise (<see cref="ErrorReportChoice.LaunchOpensReports"/>).
    /// </summary>
    /// <remarks>
    /// Looking costs one listing of the reports' folder on the thread pool, and only under an answer that asks each time
    /// (<see cref="ErrorReportChoice.AsksEachTime"/>): under every other one Settings opens at once, as before.
    /// </remarks>
    public void ShowForLaunch()
    {
        if (ClosingDown)
        {
            return;
        }

        // The start waits for a file or repairs the history (AppController.StartWait.cs): it opens a window once it is done.
        if (startWait is not null)
        {
            TellStartWait();
            return;
        }

        _ = ShowForLaunchAsync();
    }

    /// <summary>The work of <see cref="ShowForLaunch"/>: counts the reports that wait, then opens what the rule says.</summary>
    /// <returns>A task completing once the window opened (the failure window: once it closed again); never throws.</returns>
    private async Task ShowForLaunchAsync()
    {
        var consent = ErrorReportConsentNow;
        int waiting = 0;
        if (errorReportRounds is { } rounds && ErrorReportChoice.AsksEachTime(consent) && errorReportWindow is null)
        {
            try
            {
                waiting = await Task.Run(() => rounds.WaitingForAnswer().Count);
            }
            catch (Exception ex)
            {
                // A launch must always open something: Settings, as before reports existed.
                AppLog.Warn($"Error reports: the reports waiting could not be counted ({ex.GetType().Name}: {ex.Message}); Settings opens.");
            }
        }

        if (ClosingDown)
        {
            return;
        }

        if (ErrorReportChoice.LaunchOpensReports(consent, waiting, errorReportWindow is not null))
        {
            AppLog.Info(errorReportWindow is not null
                ? "A launch brings the error report window to the front."
                : $"A launch opens the {waiting} error report(s) waiting for an answer ({DescribeErrorReportConsent(consent)}), instead of Settings.");
            await OfferKeptErrorReportsAsync();
            return;
        }

        ShowSettings();
    }

    /// <summary>
    /// This copy's random id for its reports (<see cref="AppSettings.ErrorReportsInstallId"/>), made and saved the first time
    /// (UI thread: settings are written there).
    /// </summary>
    /// <returns>The id.</returns>
    private string EnsureErrorReportInstallId()
    {
        var current = Settings.Current.ErrorReportsInstallId;
        if (ErrorReportChoice.IsInstallId(current))
        {
            return current!;
        }

        string id = ErrorReportChoice.NewInstallId();
        Settings.Update(s => s with { ErrorReportsInstallId = id });
        return id;
    }

    /// <summary>The reports as the window shows them: each request body, exactly as it would be sent, a blank line between.</summary>
    /// <param name="reports">The reports.</param>
    /// <param name="install">This copy's id.</param>
    /// <param name="sending">How they would be sent.</param>
    /// <returns>The text.</returns>
    private static string ErrorReportsText(IReadOnlyList<PendingErrorReport> reports, string install, ErrorReportSending sending) =>
        string.Join("\n\n", reports.Select(report => report.Report.ToBodyText(install, sending)));

    /// <summary>
    /// The reports carrying one note, the user's words for all of them (one box in the window); the files are untouched
    /// until a report is approved (<see cref="ErrorReportFolder.Approve"/>) or sent.
    /// </summary>
    /// <param name="reports">The reports.</param>
    /// <param name="note">The note as typed; empty for none (it then replaces any note they carried).</param>
    /// <returns>New report objects, in the same order, under the same files.</returns>
    private static List<PendingErrorReport> WithNote(IReadOnlyList<PendingErrorReport> reports, string note)
    {
        string sent = ErrorReport.NoteAsSent(note);
        return [.. reports.Select(report => report with { Report = report.Report with { Note = sent } })];
    }

    /// <summary>
    /// The example the question shows when no failure happened yet: this PC's real values (version, edition, Windows) and a
    /// made-up error, worded in English like every report, so the user sees what a real one would hold.
    /// </summary>
    /// <returns>The example.</returns>
    private ErrorReport ExampleErrorReport()
    {
        var now = DateTimeOffset.UtcNow;
        return new ErrorReport(
            ErrorReportKind.Crash,
            new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, TimeSpan.Zero),
            ErrorReportStamps.ForThisCopy(errorReportEdition ?? ErrorReportStamp.Portable),
            "System.InvalidOperationException",
            "This is an example. A real report has the error's own message here.",
            "   at BetterClipboard.Example.Run()");
    }

    /// <summary>How this copy was installed, as its reports name it (see <see cref="ErrorReportStamp.Editions"/>).</summary>
    /// <returns>The edition.</returns>
    private string ErrorReportEditionOfThisCopy()
    {
        if (IsStoreEdition)
        {
            return ErrorReportStamp.Store;
        }

        if (SemanticVersion.TryParse(Version, out var version) && UpdateCatalog.IsDevBuild(version))
        {
            return ErrorReportStamp.Dev;
        }

        var kind = InstalledCopyLocator.Detect(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), paths.InstallerStatePath, isolatedInstance: paths.InstanceScope is not null);
        return kind switch
        {
            UpdateInstallKind.Installer or UpdateInstallKind.AllUsers => ErrorReportStamp.Installer,
            UpdateInstallKind.Chocolatey => ErrorReportStamp.Chocolatey,
            _ => ErrorReportStamp.Portable,
        };
    }

    /// <summary>
    /// What a new crash watcher keeps reports in, and the edition they name: the folder while reports are kept, nothing
    /// otherwise (<see cref="CrashWatchLaunch.ReportsDirectory"/>).
    /// </summary>
    /// <returns>The folder and the edition, or two <see langword="null"/>s.</returns>
    private (string? Folder, string? Edition) ErrorReportWatchArguments() =>
        errorReports is { } folder && errorReportEdition is { } edition && ErrorReportChoice.KeepsReports(ErrorReportConsentNow)
            ? (folder.DirectoryPath, edition)
            : (null, null);

    /// <summary>Stops error reports at the exit (UI thread): a send in flight is cancelled, and an open window closes.</summary>
    private void StopErrorReports()
    {
        errorReportStop.Cancel();
        errorReportRounds?.Stop();

        // Closed by the app: its answer is the safe one of its step, which the caller ignores, since the app is exiting.
        errorReportWindow?.Close();
    }

    /// <summary>An answer as the log says it.</summary>
    /// <param name="consent">The answer.</param>
    /// <returns>English words.</returns>
    private static string DescribeErrorReportConsent(ErrorReportConsent consent) => consent switch
    {
        ErrorReportConsent.Off => "off (Don't send)",
        ErrorReportConsent.Later => "not now, ask after a failure",
        ErrorReportConsent.Ask => "ask each time",
        ErrorReportConsent.Automatic => "sent automatically",
        _ => "not answered yet (the question shows at a start that may show it)",
    };
}
