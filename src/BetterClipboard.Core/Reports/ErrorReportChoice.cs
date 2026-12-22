using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Reports;

/// <summary>
/// The user's answer about error reports (Settings › Privacy › <em>Error reports</em>, CLAUDE.md §2.86). Nothing is ever
/// sent without one of the two answers that send: the user said <see cref="Ask"/> and then pressed "Send" on a report, or
/// said <see cref="Automatic"/>.
/// </summary>
/// <remarks>
/// Not stored as this enum: the settings file keeps a lowercase name (<see cref="ErrorReportChoice.NameOf"/>), read leniently,
/// because an enum written by name makes an older version set the whole settings file aside when a later one adds a member
/// (CLAUDE.md §4).
/// </remarks>
public enum ErrorReportConsent
{
    /// <summary>
    /// Not answered yet (no value in the settings file): the question window comes at the next start that may show it, and
    /// reports of failures meanwhile are kept on this PC until then.
    /// </summary>
    NotAsked,

    /// <summary>Don't send: nothing is kept, asked or sent; reports already kept are deleted.</summary>
    Off,

    /// <summary>
    /// Ask each time: after a failure, a notification offers the report, which is sent only after the user read it and
    /// pressed "Send".
    /// </summary>
    Ask,

    /// <summary>Send automatically: a report is sent by itself at the next start after the failure.</summary>
    Automatic,
}

/// <summary>Why the error-report window opens (the app's <c>ErrorReportWindow</c>).</summary>
public enum ErrorReportWindowMode
{
    /// <summary>
    /// The question, asked once at the first start of the version that brings error reports: "Send reports" or "Don't send",
    /// then "Automatically" or "Ask each time".
    /// </summary>
    Question,

    /// <summary>
    /// A failure's report, offered after its notification was clicked (the answer "Ask each time"): "Send" or "Don't send",
    /// then, once sent, "Automatically from now on?".
    /// </summary>
    Failure,
}

/// <summary>What the user answered in the error-report window (the app's <c>ErrorReportWindow.Answer</c>).</summary>
/// <param name="Consent">The answer to save; <see langword="null"/> to leave the saved one as it is.</param>
/// <param name="SendShown">
/// For <see cref="ErrorReportWindowMode.Question"/>: whether the reports shown (a failure before the question) go now. For
/// <see cref="ErrorReportWindowMode.Failure"/>: whether the user chose "Send" (the window sent them already).
/// </param>
/// <param name="Note">
/// What the user wrote in the first step's "What were you doing?" box, as typed (empty for nothing): the caller sends it with
/// the reports shown, or, over the question's example, keeps it for the next report. A failure's window already sent it
/// with its "Send". Meaningless with an answer that sends nothing.
/// </param>
public sealed record ErrorReportAnswer(ErrorReportConsent? Consent, bool SendShown, string Note);

/// <summary>
/// The rules around <see cref="ErrorReportConsent"/> (CLAUDE.md §2.86): how the answer is stored, which answers keep, ask or
/// send reports, and the copy's random id that lets the developer count PCs instead of reports.
/// </summary>
public static partial class ErrorReportChoice
{
    /// <summary>The stored name of <see cref="ErrorReportConsent.Off"/>.</summary>
    public const string OffName = "off";

    /// <summary>The stored name of <see cref="ErrorReportConsent.Ask"/>.</summary>
    public const string AskName = "ask";

    /// <summary>The stored name of <see cref="ErrorReportConsent.Automatic"/>.</summary>
    public const string AutomaticName = "automatic";

    /// <summary>
    /// Reads the stored answer. Lenient: any case, blanks around. A name this version does not know (a later version's) reads
    /// as <see cref="ErrorReportConsent.Off"/>, the answer that sends nothing and asks nothing, never as a question again.
    /// </summary>
    /// <param name="stored">The settings file's value; <see langword="null"/> or blank for never answered.</param>
    /// <returns>The answer.</returns>
    public static ErrorReportConsent Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return ErrorReportConsent.NotAsked;
        }

        return stored.Trim().ToLowerInvariant() switch
        {
            AskName => ErrorReportConsent.Ask,
            AutomaticName => ErrorReportConsent.Automatic,
            _ => ErrorReportConsent.Off,
        };
    }

    /// <summary>The name an answer is stored as.</summary>
    /// <param name="consent">The answer.</param>
    /// <returns>The lowercase name; <see langword="null"/> for <see cref="ErrorReportConsent.NotAsked"/> (nothing stored).</returns>
    public static string? NameOf(ErrorReportConsent consent) => consent switch
    {
        ErrorReportConsent.Off => OffName,
        ErrorReportConsent.Ask => AskName,
        ErrorReportConsent.Automatic => AutomaticName,
        _ => null,
    };

    /// <summary>
    /// The stored value in its one spelling (the settings file's normalization): never answered stays <see langword="null"/>,
    /// a known answer is its lowercase name, and anything else is <see cref="OffName"/> (see <see cref="Parse"/>).
    /// </summary>
    /// <param name="stored">The value read from the file.</param>
    /// <returns>The value to keep.</returns>
    public static string? Normalize(string? stored) => NameOf(Parse(stored));

    /// <summary>
    /// Whether failures are written down as reports on this PC under this answer: every answer but "Don't send" (a failure
    /// before the question was answered is kept, so the question can show it, and is deleted if the answer is no).
    /// </summary>
    /// <param name="consent">The answer.</param>
    /// <returns><see langword="true"/> to keep reports.</returns>
    public static bool KeepsReports(ErrorReportConsent consent) => consent != ErrorReportConsent.Off;

    /// <summary>
    /// Whether a report may leave this PC under this answer. Asked again right before every single report
    /// (<see cref="ErrorReportRounds"/>), because an answer can change while a round waits.
    /// </summary>
    /// <param name="consent">The answer in force now.</param>
    /// <param name="sending">Whether the user pressed "Send" for the report, or it would go by itself.</param>
    /// <returns>
    /// <see langword="true"/> under "Automatically"; under "Ask each time" only for a report the user sent;
    /// <see langword="false"/> for "Don't send", and as long as the question was never answered.
    /// </returns>
    public static bool MaySend(ErrorReportConsent consent, ErrorReportSending sending) => consent switch
    {
        ErrorReportConsent.Automatic => true,
        ErrorReportConsent.Ask => sending == ErrorReportSending.Manual,
        _ => false,
    };

    /// <summary>
    /// Whether going from one answer to another changes whether failures are kept (<see cref="KeepsReports"/>). Then the
    /// running crash watcher, which got the reports' folder or none on its command line when it started, is replaced by one
    /// started with the new answer's: a "Don't send" given in the question or in Settings is followed at once (no frozen stack
    /// read, nothing written down), and a "yes" after a "no" is not lost until the next start.
    /// </summary>
    /// <param name="before">The answer in force until now.</param>
    /// <param name="after">The new answer.</param>
    /// <returns><see langword="true"/> when exactly one of the two keeps reports.</returns>
    public static bool ChangesKeeping(ErrorReportConsent before, ErrorReportConsent after) => KeepsReports(before) != KeepsReports(after);

    /// <summary>
    /// Whether a launch by hand opens the error-report window instead of Settings (CLAUDE.md §2.86): the Start menu, a second
    /// launch while BetterClipboard runs, a plain start, and the Microsoft Store edition's failure notification, whose click
    /// Windows turns into such a launch of the packaged app (the review of 2026-12-21: it opened Settings, and the report
    /// could not be reached). It does while reports wait for the user's answer under "Ask each time", and while the window is
    /// open already (the question or a failure's: brought back to the front, never covered by Settings).
    /// </summary>
    /// <remarks>
    /// The window's every answer settles the reports it shows (sent, kept for a later start as approved, or deleted), so a
    /// launch opens it once and the next launch opens Settings again: no loop for a user who only wanted Settings. Under the
    /// other answers nothing waits for the user ("Automatically" sends, "Don't send" keeps nothing, and a copy never asked
    /// shows the question at its start).
    /// </remarks>
    /// <param name="consent">The answer in force.</param>
    /// <param name="waitingForAnswer">How many kept reports wait for the user's answer (not approved already).</param>
    /// <param name="reportWindowOpen">Whether the error-report window shows now.</param>
    /// <returns><see langword="true"/> to open (or bring forward) the error-report window; <see langword="false"/> for Settings.</returns>
    public static bool LaunchOpensReports(ErrorReportConsent consent, int waitingForAnswer, bool reportWindowOpen) =>
        reportWindowOpen || (consent == ErrorReportConsent.Ask && waitingForAnswer > 0);

    /// <summary>
    /// The safe answer of the step the error-report window is at: what closing it means, by its close button or Esc. At the
    /// first step, "Don't send" (for the question, nothing is ever sent; for a failure, only these reports are not); at the
    /// second, "Ask each time" (the question's answer; for a failure, the answer in force stays).
    /// </summary>
    /// <remarks>
    /// A failure's window closed while it says "Sending…" is past the first step's answer: the user pressed "Send", and the
    /// close does not take that back. It used to count as "Don't send", which deleted the report, so one that could not be
    /// sent just then was lost.
    /// </remarks>
    /// <param name="mode">Why the window is open.</param>
    /// <param name="secondStep">Whether it is at the second step.</param>
    /// <param name="sendPressed">For a failure: whether the user pressed "Send" (the reports went, go, or wait for a later start).</param>
    /// <param name="note">What the note box holds.</param>
    /// <returns>The answer.</returns>
    public static ErrorReportAnswer SafeAnswer(ErrorReportWindowMode mode, bool secondStep, bool sendPressed, string note) => mode switch
    {
        ErrorReportWindowMode.Question => secondStep
            ? new ErrorReportAnswer(ErrorReportConsent.Ask, SendShown: true, note)
            : new ErrorReportAnswer(ErrorReportConsent.Off, SendShown: false, note),
        _ => new ErrorReportAnswer(Consent: null, SendShown: sendPressed, note),
    };

    /// <summary>
    /// Whether the open error-report window must close by itself, unanswered, because the answer was given elsewhere
    /// (Settings › Privacy) while it was open.
    /// </summary>
    /// <param name="mode">Why the window is open.</param>
    /// <param name="consent">The answer now in force.</param>
    /// <returns>
    /// <see langword="true"/> for the question once there is any answer (it would replace the one just given), and for a
    /// failure's report once the answer is "Don't send" (the report it shows is deleted, and its "Send" would send it after all).
    /// </returns>
    public static bool ClosesWindow(ErrorReportWindowMode mode, ErrorReportConsent consent) =>
        mode == ErrorReportWindowMode.Question ? consent != ErrorReportConsent.NotAsked : consent == ErrorReportConsent.Off;

    /// <summary>
    /// How long the crash watcher's restart waits before it shows the failure's notification (under "Ask each time"): long
    /// enough that a copy failing again right after its start (a crash loop: the watcher restarts it about 2 s after each
    /// crash, up to the fifth within ten minutes) never shows one.
    /// </summary>
    public static readonly TimeSpan NotifyDelayAfterRestart = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a start waits before it shows the notification of a failure that waits for the user's answer (CLAUDE.md
    /// §2.86): <see cref="NotifyDelayAfterRestart"/> when the crash watcher started this copy again after a crash or a
    /// freeze, at once otherwise.
    /// </summary>
    /// <remarks>
    /// <b>Why:</b> Windows 11 keeps a crashed copy's notification on screen, orphaned: Explorer has already dropped the
    /// icon, so nothing can take it down, a click on it reaches no one (it only goes away), and every newer notification
    /// waits behind it (measured in a test desktop, 2026-12-21). A copy that waits before notifying and fails again within
    /// the wait leaves none; the copy that keeps running shows one, once, for every report that still waits. The owner
    /// chose it on 2026-12-22 ("Option for the crash case - do it").
    /// </remarks>
    /// <param name="startedAgainAfterFailure">Whether the crash watcher started this copy again after a crash or a freeze.</param>
    /// <returns>The wait; zero for any other start.</returns>
    public static TimeSpan NotifyDelay(bool startedAgainAfterFailure) =>
        startedAgainAfterFailure ? NotifyDelayAfterRestart : TimeSpan.Zero;

    /// <summary>A new random id for this copy: 64 random bits as 16 lowercase hexadecimal digits, no name and no machine id.</summary>
    /// <returns>The id.</returns>
    public static string NewInstallId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>Whether a stored id is one <see cref="NewInstallId"/> makes (anything else is dropped and made again).</summary>
    /// <param name="id">The stored value.</param>
    /// <returns><see langword="true"/> for 16 lowercase hexadecimal digits.</returns>
    public static bool IsInstallId(string? id) => id is not null && InstallIdPattern().IsMatch(id);

    /// <summary>
    /// What an install id must look like; <c>\z</c>, because .NET's <c>$</c> also matches before a final line break.
    /// </summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"^[0-9a-f]{16}\z", RegexOptions.CultureInvariant)]
    private static partial Regex InstallIdPattern();
}
