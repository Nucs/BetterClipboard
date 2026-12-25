using System.ComponentModel;
using BetterClipboard.App.Interop;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Reports;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

// WinUI's timer, not the system one of the same name that Windows.System (VirtualKey's namespace) brings in.
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace BetterClipboard.App.Views;

/// <summary>
/// The error-report window (CLAUDE.md §2.86): a window of its own, like the language picker (the owner's choice "A window of
/// its own"), that asks about error reports and shows, under its buttons, exactly what would be sent (the owner: "so user
/// gets to see what is being sent").
/// </summary>
/// <remarks>
/// <para>
/// <b>Two steps in one window.</b> <see cref="ErrorReportWindowMode.Question"/>: "Send reports", "Not now" or "Don't ask
/// again", and after "Send reports", "Automatically" or "Ask each time" (the owner: "after asking to send and user agrees to
/// send, ask again about automatic"). <see cref="ErrorReportWindowMode.Failure"/>: "Send", "Don't send" or "Don't ask
/// again"; "Send" sends through the controller's callback while the window shows "Sending…".
/// </para>
/// <para>
/// <b>The second step comes once</b> (the owner, 2026-12-23: "the 2nd dialog never shows again after answer"): a failure's
/// "Send" is followed by "Automatically from now on?" only while nobody ever answered that
/// (<see cref="ErrorReportChoice.AsksAboutAutomatic"/>). Otherwise the window says "Sent." and closes by itself, or stays to
/// say that the report goes later (<see cref="ShowOutcomeAsync"/>).
/// </para>
/// <para>
/// <b>No key answers by accident</b>: a step starts with the keyboard on its question (<see cref="StartAtTheQuestion"/>).
/// </para>
/// <para>
/// <b>Closing is an answer, the safe one</b> (<see cref="ErrorReportChoice.SafeAnswer"/>): what the second button says, "Not
/// now" or "Don't send" at the first step, "Ask each time" at the second. Esc does the same; "Don't ask again" is never
/// meant by a close. A close from outside (Windows ending the app or the session, Task Manager's <em>End task</em>) is no
/// answer at all: <see cref="ClosedFromOutside"/> says so and the caller saves nothing, as for the language picker (CLAUDE.md
/// §2.82). Neither is a close because Settings answered meanwhile (<see cref="Withdrawn"/>).
/// </para>
/// <para>
/// <b>The user's words</b> (the owner's review of 2026-12-21): the first step, and only it, has a "What were you doing?"
/// box between the buttons and the report. The report box takes the note up a moment after the typing pauses, rendered by
/// the caller exactly as it would be sent (<see cref="ErrorReport.Note"/>), so what the user reads is still what goes; a
/// "Send" renders it at once first, and the box is locked while the report goes.
/// </para>
/// </remarks>
public sealed partial class ErrorReportWindow : Window
{
    /// <summary>
    /// The window's width in DIPs: room for a report's short lines; longer ones wrap in the box, since a stack is one long JSON
    /// string, and the live test showed that a box which does not wrap hides all of it but its first frame (CLAUDE.md §2.86).
    /// </summary>
    private const double WidthDip = 640;

    /// <summary>
    /// The window's height in DIPs: the question, the note box and about twenty lines of the report (clamped to the work area
    /// of a small screen; the second step gives the report the note box's room).
    /// </summary>
    private const double HeightDip = 800;

    /// <summary>
    /// How long the typing in the note box pauses before the report box takes the note up: a report can hold some 36 KB of
    /// text, and laying all of it out again at every key would make the typing lag.
    /// </summary>
    private static readonly TimeSpan NoteRenderDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>How long "Sent." shows before the window closes by itself: long enough to read one word, not to wait for it.</summary>
    private static readonly TimeSpan SentShownFor = TimeSpan.FromSeconds(1.5);

    /// <summary>Completes once, with the answer; continuations run off the closing window's call stack.</summary>
    private readonly TaskCompletionSource<ErrorReportAnswer> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);


    /// <summary>
    /// The caller's rendering of what the report box shows for a note: the reports with it, exactly as they would be sent, or
    /// the question's example with it. Called on the UI thread at every pause in the typing; must not throw.
    /// </summary>
    private readonly Func<string, string> renderReports;

    /// <summary>For a failure: sends the reports shown with the note (the controller's), answering what became of them.</summary>
    private readonly Func<string, Task<ErrorReportSendSummary>>? send;

    /// <summary>For a failure: whether the second step was never answered, asked once the reports went.</summary>
    private readonly Func<bool>? asksAboutAutomatic;

    /// <summary>
    /// Restarted at every change of the note box; when it fires, the report box takes the note up (<see cref="RenderNote"/>).
    /// <see langword="null"/> once the window closed: its <c>Tick</c> is taken off then, since a timer is outside WinUI's
    /// reference tracking and would keep the window alive (CLAUDE.md §2.45).
    /// </summary>
    private DispatcherQueueTimer? noteRender;

    /// <summary>The note box's text as last typed: what an answer carries, also read while the window closes.</summary>
    private string typedNote;

    /// <summary>The note as the report box shows it now (<see cref="ErrorReport.NoteAsSent"/>), so a change that sends nothing new renders nothing.</summary>
    private string renderedNote;

    /// <summary>How many reports the box shows (0 for the question's example): the caption counts them.</summary>
    private readonly int shownReports;

    /// <summary>The window's handle.</summary>
    private readonly nint hwnd;

    /// <summary>Notes Windows' question before it ends the app or the session (see <see cref="ClosedFromOutside"/>).</summary>
    private readonly EndSessionWatch? endSession;

    /// <summary>Tells another program's close of the window from the user's (see <see cref="ClosedFromOutside"/>).</summary>
    private readonly WindowCloseWatch? closeWatch;

    /// <summary>For a failure: whether "Send" was pressed at the first step: the reports go, went, or wait for a later start.</summary>
    private bool sentShown;

    /// <summary>Whether a report is on its way (the status line says "Sending…"): no answer is taken meanwhile, Esc's included.</summary>
    private bool sending;

    /// <summary>Set before the window closes itself, so that close is never read as another program's.</summary>
    private bool closingItself;

    /// <summary>
    /// Creates the window (not yet shown; call <see cref="Present"/>).
    /// </summary>
    /// <param name="controller">App controller (theme and icon).</param>
    /// <param name="mode">Why it opens.</param>
    /// <param name="renderReports">
    /// What is shown under the buttons for a note: the reports with it, exactly as they would be sent, or the question's
    /// example with it. Called now with <paramref name="initialNote"/>, then on the UI thread whenever the typing pauses;
    /// it must not throw.
    /// </param>
    /// <param name="reportCount">How many reports <paramref name="renderReports"/> shows; 0 for an example.</param>
    /// <param name="firstKind">For a single report, its kind (the heading of a failure says crash or freeze); <see langword="null"/> otherwise.</param>
    /// <param name="initialNote">
    /// What the note box holds when the window opens: a note written over the question's example that waited for this report,
    /// or empty.
    /// </param>
    /// <param name="send">For <see cref="ErrorReportWindowMode.Failure"/>: sends the reports shown with the note it is given. Ignored for a question.</param>
    /// <param name="asksAboutAutomatic">
    /// For <see cref="ErrorReportWindowMode.Failure"/>: whether "Automatically from now on?" was never answered
    /// (<see cref="ErrorReportChoice.AsksAboutAutomatic"/> of the answer in force at the call). Called on the UI thread once
    /// the reports went, not when the window opens, since Settings may answer it meanwhile. Ignored for a question, which
    /// always asks it.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="controller"/>, <paramref name="renderReports"/> or <paramref name="initialNote"/> is <see langword="null"/>,
    /// or <paramref name="send"/> or <paramref name="asksAboutAutomatic"/> is for a failure.
    /// </exception>
    public ErrorReportWindow(
        AppController controller,
        ErrorReportWindowMode mode,
        Func<string, string> renderReports,
        int reportCount,
        ErrorReportKind? firstKind,
        string initialNote,
        Func<string, Task<ErrorReportSendSummary>>? send,
        Func<bool>? asksAboutAutomatic)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(renderReports);
        ArgumentNullException.ThrowIfNull(initialNote);
        if (mode == ErrorReportWindowMode.Failure)
        {
            ArgumentNullException.ThrowIfNull(send);
            ArgumentNullException.ThrowIfNull(asksAboutAutomatic);
        }

        Mode = mode;
        this.renderReports = renderReports;
        this.send = send;
        this.asksAboutAutomatic = asksAboutAutomatic;
        shownReports = reportCount;
        typedNote = initialNote;
        renderedNote = ErrorReport.NoteAsSent(initialNote);
        InitializeComponent();
        hwnd = WindowNative.GetWindowHandle(this);

        // Before anything can show it, on the window's own thread, as the language picker does: Windows may ask its question
        // the moment the window exists. Each failure only costs telling that close from the user's.
        try
        {
            endSession = new EndSessionWatch(hwnd);
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn($"The error report window cannot tell Windows' close from the user's (error {ex.NativeErrorCode}); a close counts as the user's answer.");
        }

        try
        {
            closeWatch = new WindowCloseWatch(hwnd);
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn($"The error report window cannot tell another program's close from the user's (error {ex.NativeErrorCode}); such a close counts as the user's answer.");
        }

        Title = "BetterClipboard";
        AppWindow.SetIcon(AppController.IconPath);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppController.ApplyTextLanguage(Root);
        controller.ApplyTheme(Root);
        controller.ApplyTitleBarTheme(AppWindow.TitleBar);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            // Resizable, so a long report can be read in a larger window; never minimized, so a question cannot seem lost.
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        // The box's limit is the Worker's, from the one constant both use; its text before the handler's first look (the
        // handler compares with what is rendered, so this first change renders nothing twice).
        NoteBox.MaxLength = ErrorReport.MaxNote;
        NoteBox.Text = initialNote;
        noteRender = DispatcherQueue.CreateTimer();
        noteRender.Interval = NoteRenderDelay;
        noteRender.IsRepeating = false;
        noteRender.Tick += NoteRender_Tick;

        ReportBox.Text = renderReports(initialNote);
        Caption.Text = reportCount == 0
            ? UiText.Translate("What a report holds, with this PC's values and a made-up error:")
            : UiText.Plural(reportCount, $"{reportCount:N0} report, exactly as it would be sent:", $"{reportCount:N0} reports, exactly as they would be sent:");
        AutomationProperties.SetName(ReportBox, Caption.Text);
        ShowFirstStep(reportCount, firstKind);
        SizeAndCenter();
        Closed += OnClosed;
    }

    /// <summary>The answer: completes once, when the user answers or the window closes. Never faults. Read <see cref="ClosedFromOutside"/> first.</summary>
    public Task<ErrorReportAnswer> Answer => answer.Task;

    /// <summary>
    /// Whether Windows (ending the app or the session) or another program closed the window: no answer, and the caller saves
    /// nothing (see the class remarks). Set before <see cref="Answer"/> completes.
    /// </summary>
    public bool ClosedFromOutside { get; private set; }

    /// <summary>Whether another program closed it (Task Manager, taskkill, a script), not Windows; only the caller's log line uses it.</summary>
    public bool ClosedByAnotherProgram { get; private set; }

    /// <summary>Why the window is open.</summary>
    public ErrorReportWindowMode Mode { get; }

    /// <summary>
    /// Whether the window is at its second step, "Automatically, or ask each time?": an answer given in Settings settles it
    /// then (<see cref="ErrorReportChoice.ClosesWindow"/>), and closing it is "Ask each time". UI thread.
    /// </summary>
    public bool IsAtSecondStep { get; private set; }

    /// <summary>
    /// Whether the window closed because its question was settled elsewhere (<see cref="Withdraw"/>): <see cref="Answer"/>
    /// then holds no answer to save, only whether the user had pressed a failure's "Send" before
    /// (<see cref="ErrorReportAnswer.SendShown"/>); without that, nothing was sent, and nothing is to be deleted because of it.
    /// </summary>
    public bool Withdrawn { get; private set; }

    /// <summary>
    /// Closes the window without an answer, because Settings › Privacy answered it (<see cref="ErrorReportChoice.ClosesWindow"/>).
    /// UI thread. Nothing once the user has answered: the caller carries that answer out already.
    /// </summary>
    public void Withdraw()
    {
        if (answer.Task.IsCompleted)
        {
            return;
        }

        // Before the answer completes, since its waiter reads it then.
        Withdrawn = true;
        Finish(new ErrorReportAnswer(Consent: null, SendShown: sentShown, typedNote));
    }

    /// <summary>Shows the window in front, the keyboard on its question.</summary>
    public void Present()
    {
        AppWindow.Show(true);
        Activate();
        ForegroundHelper.Activate(hwnd);
        DispatcherQueue.TryEnqueueGuarded(StartAtTheQuestion);
    }

    /// <summary>
    /// Puts the keyboard on the step's question, never on one of its answers: a space or an Enter does nothing there, Tab goes
    /// to the answers, Esc closes as always, and a screen reader begins with the question.
    /// </summary>
    /// <remarks>
    /// The window comes in front by itself, at the first start after an update, while its user goes on typing in another
    /// program. With the keyboard on "Send reports", the spaces of their sentence pressed it, and then "Automatically": reports
    /// went by themselves from then on, and nobody had said so (live, 2026-12-23: 4 times out of 4, within 2.8 s). A key held
    /// down, or pressed twice, at the first step must not answer the second one either.
    /// </remarks>
    private void StartAtTheQuestion()
    {
        Heading.IsTabStop = true;
        Heading.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// The keyboard left the question for an answer or a box: the Tab key does not come back to it, since it draws no frame
    /// (one round a heading looks like something to press) and one stop of the round would seem to do nothing.
    /// </summary>
    /// <param name="sender">The heading.</param>
    /// <param name="e">Focus data.</param>
    private void Heading_LostFocus(object sender, RoutedEventArgs e)
    {
        // Not when the whole window lost the keyboard (another program came in front): WinUI still names the heading then, and
        // gives it the keyboard again when the window comes back. As no tab stop it would be passed over for "Send reports".
        if (Heading.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is { } next && !ReferenceEquals(next, Heading))
        {
            Heading.IsTabStop = false;
        }
    }

    /// <summary>Brings the window back in front (its notification was clicked again, or the tray icon while it waits).</summary>
    public void BringToFront()
    {
        AppWindow.Show(true);
        Activate();
        ForegroundHelper.Activate(hwnd);
    }

    /// <summary>Words the first step, its note box included.</summary>
    /// <param name="reportCount">How many reports are shown (0 for an example).</param>
    /// <param name="firstKind">The single report's kind, when there is one.</param>
    private void ShowFirstStep(int reportCount, ErrorReportKind? firstKind)
    {
        // The same box in every first step (the owner: "every first step ... where we ask send report or dont send"); over the
        // question's example the words wait for the next real report, and the hint says so.
        NoteBox.Header = UiText.Translate("What were you doing? (optional)");
        NoteHint.Text = reportCount == 0
            ? UiText.Translate("It goes with the next report and becomes public with it, so leave out anything private.")
            : UiText.Translate("It goes with what is shown below and becomes public with it, so leave out anything private.");
        AutomationProperties.SetHelpText(NoteBox, NoteHint.Text);
        NotePanel.Visibility = Visibility.Visible;

        // The second and the third answer, the same way in both windows; their tooltips tell them apart. Over a real report the
        // second one says what happens to it, "Don't send"; over the example nothing is there to send yet, so "Not now".
        SecondaryButton.Content = reportCount == 0 ? UiText.Translate("Not now") : UiText.Translate("Don't send");
        Explain(SecondaryButton, reportCount == 0
            ? UiText.Translate("Nothing is sent. After a failure, BetterClipboard asks whether to send its report.")
            : UiText.Translate("What is shown below is deleted. After the next failure, BetterClipboard asks again."));
        NeverButton.Content = UiText.Translate("Don't ask again");
        Explain(NeverButton, UiText.Translate("Nothing is sent, now or later, and BetterClipboard never asks again. You can change this in Settings › Privacy."));

        if (Mode == ErrorReportWindowMode.Question)
        {
            Heading.Text = UiText.Translate("Send error reports to BetterClipboard's developer?");
            Body.Text = UiText.Translate("When BetterClipboard crashes or stops responding, it can send a report so the problem gets fixed: the error, where in its code it happened, and the app's and Windows' versions. Reports become public issues on GitHub. Your clipboard is never added, though an error's message can name a file or a folder.");
            PrimaryButton.Content = UiText.Translate("Send reports");
            return;
        }

        Heading.Text = reportCount != 1
            ? UiText.Plural(reportCount, $"BetterClipboard failed {reportCount:N0} time", $"BetterClipboard failed {reportCount:N0} times")
            : firstKind == ErrorReportKind.Freeze
                ? UiText.Translate("BetterClipboard stopped responding")
                : UiText.Translate("BetterClipboard closed because of an error");
        Body.Text = reportCount == 1
            ? UiText.Translate("It started again. Send the report below to BetterClipboard's developer, so the problem gets fixed? It becomes a public issue on GitHub.")
            : UiText.Translate("It started again. Send the reports below to BetterClipboard's developer, so the problems get fixed? They become public issues on GitHub.");
        PrimaryButton.Content = UiText.Translate("Send");
    }

    /// <summary>
    /// Gives a button a tooltip, and a screen reader the same words: "Not now" and "Don't ask again" do not say by themselves
    /// what happens after the next failure.
    /// </summary>
    /// <param name="button">The button.</param>
    /// <param name="text">The words; <see langword="null"/> takes them off, for a step whose own text explains the button.</param>
    private static void Explain(Button button, string? text)
    {
        ToolTipService.SetToolTip(button, text);
        AutomationProperties.SetHelpText(button, text ?? string.Empty);
    }

    /// <summary>Words the second step: automatically, or ask each time.</summary>
    /// <param name="summary">For a failure, what the send did; <see langword="null"/> for the question.</param>
    private void ShowSecondStep(ErrorReportSendSummary? summary)
    {
        IsAtSecondStep = true;
        Status.Visibility = Visibility.Collapsed;

        // Both answers here end this question for good, so there is nothing left that would ask again.
        NeverButton.Visibility = Visibility.Collapsed;
        Explain(SecondaryButton, null);

        // The note belongs to the first step only (the owner's words); the report box goes on showing it, as it went or goes,
        // taken up now in case the typing had not paused yet.
        RenderNote();
        NotePanel.Visibility = Visibility.Collapsed;
        if (summary is null)
        {
            Heading.Text = UiText.Translate("Send them automatically, or ask each time?");
            Body.Text = UiText.Translate("Automatically: each report goes as soon as BetterClipboard runs again. Ask each time: after a failure, a notification offers the report, and nothing goes until you press Send. You can change this in Settings › Privacy.");
        }
        else
        {
            Heading.Text = summary.Kept == 0
                ? UiText.Translate("Sent. Send such reports automatically from now on?")
                : UiText.Translate("Not sent yet, so it goes at the next start. Send such reports automatically from now on?");
            Body.Text = UiText.Translate("Then each report goes as soon as BetterClipboard runs again, without asking. You can change this in Settings › Privacy.");
            CaptionWhatWent(summary);
        }

        PrimaryButton.Content = UiText.Translate("Automatically");
        SecondaryButton.Content = UiText.Translate("Ask each time");
        PrimaryButton.IsEnabled = true;
        SecondaryButton.IsEnabled = true;
        StartAtTheQuestion();
    }

    /// <summary>
    /// The report box goes on showing the reports after a "Send", from now on as what went: "would be sent" stays only while
    /// some still wait.
    /// </summary>
    /// <param name="summary">What the send did.</param>
    private void CaptionWhatWent(ErrorReportSendSummary summary)
    {
        if (shownReports > 0 && summary.Sent == shownReports)
        {
            Caption.Text = UiText.Plural(shownReports, $"{shownReports:N0} report, exactly as it was sent:", $"{shownReports:N0} reports, exactly as they were sent:");
            AutomationProperties.SetName(ReportBox, Caption.Text);
        }
    }

    /// <summary>
    /// The end of a failure's window whose second step was answered long ago: says what became of the reports. Sent ones need
    /// nothing more from the user, so the window closes by itself a moment later. One that could not go is worth a sentence,
    /// which stays until the user closes it.
    /// </summary>
    /// <param name="summary">What the send did.</param>
    /// <returns>A task completing once the window closed by itself, or waits for the user.</returns>
    private async Task ShowOutcomeAsync(ErrorReportSendSummary summary)
    {
        CaptionWhatWent(summary);
        if (summary.Kept == 0)
        {
            ShowStatus(UiText.Translate("Sent."));
            await Task.Delay(SentShownFor);

            // Nothing when it was closed meanwhile, by the user or by the app's exit.
            FinishWithSecondary();
            return;
        }

        // In place of the question, which is answered. One button, and it does what every close does. The note box goes as on
        // the second step: its words are in the report, which the box below goes on showing.
        Status.Visibility = Visibility.Collapsed;
        NotePanel.Visibility = Visibility.Collapsed;
        Body.Text = UiText.Translate("Not sent yet. BetterClipboard tries again at its next start.");
        Announce(Body);
        PrimaryButton.Visibility = Visibility.Collapsed;
        NeverButton.Visibility = Visibility.Collapsed;
        SecondaryButton.Content = UiText.Translate("Close");
        Explain(SecondaryButton, null);
        SecondaryButton.IsEnabled = true;
        SecondaryButton.Focus(FocusState.Programmatic);
    }

    /// <summary>Shows the line under the buttons, and has a screen reader say it.</summary>
    /// <param name="text">The line.</param>
    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
        Announce(Status);
    }

    /// <summary>
    /// Has a screen reader say a text that changed in place: nothing else tells its user that a report went, or did not, before
    /// the window closes.
    /// </summary>
    /// <param name="line">The text, a live region (<c>AutomationProperties.LiveSetting</c> in the XAML).</param>
    private static void Announce(TextBlock line)
    {
        if ((FrameworkElementAutomationPeer.FromElement(line) ?? FrameworkElementAutomationPeer.CreatePeerForElement(line)) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>
    /// The first answer of each step ("Send reports", "Send", "Automatically"). A failure's "Send" sends through the
    /// controller, showing "Sending…" meanwhile, then asks the second step or says what became of the reports.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private async void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsAtSecondStep)
        {
            Finish(new ErrorReportAnswer(ErrorReportConsent.Automatic, SendShown: Mode == ErrorReportWindowMode.Question || sentShown, typedNote));
            return;
        }

        if (Mode == ErrorReportWindowMode.Question)
        {
            ShowSecondStep(summary: null);
            return;
        }

        // A failure's "Send": every answer waits while the report goes, so a second press sends nothing twice. An async void
        // XAML handler reaches Application.UnhandledException (CLAUDE.md §2.84); the callback reports its own failures.
        sending = true;

        // Off the button that is about to go gray: WinUI would move the keyboard on to the note box, underlined as if there
        // were something to type.
        StartAtTheQuestion();
        PrimaryButton.IsEnabled = false;
        SecondaryButton.IsEnabled = false;
        NeverButton.IsEnabled = false;

        // What goes is what the box shows: the note taken up now (the typing may not have paused), and kept as it is while
        // the report goes.
        NoteBox.IsReadOnly = true;
        RenderNote();
        ShowStatus(UiText.Translate("Sending…"));

        // Before the send, not after it: closing the window meanwhile must not count as "Don't send" and delete the report.
        sentShown = true;
        var summary = await send!(typedNote);
        sending = false;
        if (answer.Task.IsCompleted)
        {
            return;
        }

        // Asked now, not when the window opened: Settings may have answered it since.
        if (asksAboutAutomatic!())
        {
            ShowSecondStep(summary);
            return;
        }

        await ShowOutcomeAsync(summary);
    }

    /// <summary>The second answer of each step ("Not now" or "Don't send", "Ask each time"), and "Close" after a report that could not go.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void SecondaryButton_Click(object sender, RoutedEventArgs e) => FinishWithSecondary();

    /// <summary>
    /// "Don't ask again", on the first step of both windows: nothing goes, what is kept is deleted, and nothing asks again until
    /// Settings › Privacy says otherwise. A press of its own, never what a close means.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void NeverButton_Click(object sender, RoutedEventArgs e) =>
        Finish(new ErrorReportAnswer(ErrorReportConsent.Off, SendShown: false, typedNote));

    /// <summary>The second answer, also Esc's: the safe one of the step (see the class remarks).</summary>
    private void FinishWithSecondary() => Finish(SafeAnswer());

    /// <summary>The safe answer of the step the window is at (<see cref="ErrorReportChoice.SafeAnswer"/>).</summary>
    /// <returns>The answer.</returns>
    private ErrorReportAnswer SafeAnswer() => ErrorReportChoice.SafeAnswer(Mode, IsAtSecondStep, sentShown, typedNote);

    /// <summary>Completes the answer and closes the window (the user's answer: never read as a close from outside).</summary>
    /// <param name="result">The answer.</param>
    private void Finish(ErrorReportAnswer result)
    {
        if (answer.TrySetResult(result))
        {
            closingItself = true;
            Close();
        }
    }

    /// <summary>
    /// The window closed: an answer when it was the user's close (see the class remarks), none when Windows or another program
    /// closed it. The handler takes itself off, since a window is outside WinUI's reference tracking (CLAUDE.md §2.45).
    /// </summary>
    /// <param name="sender">This window.</param>
    /// <param name="args">Close data.</param>
    private void OnClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnClosed;

        // The note's timer goes with its Tick: a DispatcherQueueTimer is a plain WinRT object that WinUI's reference tracking
        // does not see through, so a handler left on it would keep this closed window and its tree alive (CLAUDE.md §2.45).
        if (noteRender is { } timer)
        {
            timer.Stop();
            timer.Tick -= NoteRender_Tick;
            noteRender = null;
        }

        // Read before the answer completes, inside the close message (the language picker's order: Windows' close first).
        bool byWindows = endSession?.IsEnding == true;
        ClosedByAnotherProgram = !closingItself && !byWindows && closeWatch?.Source == WindowCloseSource.OtherProgram;
        ClosedFromOutside = !closingItself && (byWindows || ClosedByAnotherProgram);
        endSession?.Dispose();
        closeWatch?.Dispose();
        // The close button or Alt+F4: the step's safe answer; from outside, no answer. An answer given already stays.
        answer.TrySetResult(ClosedFromOutside ? new ErrorReportAnswer(Consent: null, SendShown: false, typedNote) : SafeAnswer());
    }

    /// <summary>
    /// The note box changed (typed, pasted, cut): kept as the answer's note at once, and taken up by the report box once the
    /// typing pauses for <see cref="NoteRenderDelay"/> (see the class remarks).
    /// </summary>
    /// <param name="sender">The note box.</param>
    /// <param name="e">Change data.</param>
    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        typedNote = NoteBox.Text;
        if (noteRender is not { } timer)
        {
            // The window closed while a change was queued: nothing to render into.
            return;
        }

        // Restarted at each change, and not started at all for one that sends nothing new (blanks at the end, the window's
        // own first fill): the report box is laid out again only when its text would change.
        timer.Stop();
        if (!string.Equals(ErrorReport.NoteAsSent(typedNote), renderedNote, StringComparison.Ordinal))
        {
            timer.Start();
        }
    }

    /// <summary>The typing paused: the report box takes the note up.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void NoteRender_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(RenderNote);

    /// <summary>
    /// Shows the reports with the note as typed now, unless the box shows them with it already (a pending pause is then
    /// cancelled). UI thread.
    /// </summary>
    private void RenderNote()
    {
        noteRender?.Stop();
        string note = ErrorReport.NoteAsSent(typedNote);
        if (string.Equals(note, renderedNote, StringComparison.Ordinal))
        {
            return;
        }

        renderedNote = note;
        ReportBox.Text = renderReports(typedNote);
    }

    /// <summary>Esc gives the step's safe answer, as the close button does; nothing while a report is being sent.</summary>
    /// <param name="sender">The root.</param>
    /// <param name="e">Key data.</param>
    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !sending)
        {
            e.Handled = true;
            FinishWithSecondary();
        }
    }

    /// <summary>
    /// Sizes the window at the scale of the monitor under the mouse and centers it in that monitor's work area, as the
    /// language picker does (a tray app's start does not know where the person looks otherwise).
    /// </summary>
    private void SizeAndCenter()
    {
        var cursor = ScreenPointer.Cursor();
        var area = (cursor is { } point
            ? DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary)
            : DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)).WorkArea;

        // Twice: the window's scale is its monitor's, and before the first move it is on whichever monitor Windows chose.
        for (int pass = 0; pass < 2; pass++)
        {
            double scale = WindowInterop.GetScale(hwnd);
            int width = Math.Min((int)(WidthDip * scale), area.Width);
            int height = Math.Min((int)(HeightDip * scale), area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
        }
    }
}
