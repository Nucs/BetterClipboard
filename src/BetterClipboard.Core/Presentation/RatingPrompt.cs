using System.Text.Json;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What Windows' Microsoft Store rating dialog answered, as <c>Windows.Services.Store.StoreRateAndReviewStatus</c> names it;
/// the same values, so the app maps one onto the other by number.
/// </summary>
public enum StoreDialogStatus
{
    /// <summary>The user rated or reviewed the app.</summary>
    Succeeded = 0,

    /// <summary>The dialog closed without a rating: the user closed it, or Windows closed it before it showed.</summary>
    CanceledByUser = 1,

    /// <summary>The Store could not be reached.</summary>
    NetworkError = 2,

    /// <summary>Anything else that failed.</summary>
    Error = 3,
}

/// <summary>What the user chose on the panel's rating banner (<see cref="RatingPrompt"/>).</summary>
public enum RatingAnswer
{
    /// <summary>"Rate it": Windows' own Microsoft Store rating dialog opens, and the banner never comes back.</summary>
    Rate,

    /// <summary>"Another time": the banner comes back after another <see cref="RatingPrompt.PastesBeforeAsking"/> pastes.</summary>
    Later,

    /// <summary>"Nah, let's not": the banner never comes back.</summary>
    Never,
}

/// <summary>
/// The rating prompt's progress as the settings keep it (<c>AppSettings.RatingPrompt…</c>): the pastes counted since the
/// count started or since "Another time", when the count started, and whether the question is settled for good.
/// </summary>
/// <param name="Pastes">
/// The pastes counted, 0 to <see cref="RatingPrompt.MaxPastes"/>. "Another time" sets it back to 0.
/// </param>
/// <param name="CountingSinceUtc">
/// When the first paste was counted, the start of <see cref="RatingPrompt.WaitBeforeAsking"/>; <see langword="null"/>
/// until then. "Another time" keeps it: the wait is for the first question only.
/// </param>
/// <param name="Done">
/// <see langword="true"/> once the user chose "Rate it" or "Nah, let's not": the banner never shows again, and nothing
/// is counted any more.
/// </param>
public readonly record struct RatingPromptState(int Pastes, DateTimeOffset? CountingSinceUtc, bool Done)
{
    /// <summary>Reads the prompt's progress from the settings.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The progress they keep.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static RatingPromptState From(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.RatingPromptPastes, settings.RatingPromptSinceUtc, settings.RatingPromptDone);
    }

    /// <summary>Returns a copy of <paramref name="settings"/> that keeps this progress, every other value as it was.</summary>
    /// <param name="settings">The settings to copy.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public AppSettings ApplyTo(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings with { RatingPromptPastes = Pastes, RatingPromptSinceUtc = CountingSinceUtc, RatingPromptDone = Done };
    }
}

/// <summary>
/// When the Microsoft Store edition asks for a rating: a banner at the top of the panel, once at least
/// <see cref="WaitBeforeAsking"/> has passed since the first counted paste and <see cref="PastesBeforeAsking"/> pastes were
/// counted, with three answers (<see cref="RatingAnswer"/>). This class is the rule; showing the banner and opening
/// Windows' rating dialog are the app's job (<c>AppController.Rating.cs</c>, <c>ClipboardFlyout.Rating.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>The owner's design</b> (the Store page review, 2026-12-02, CLAUDE.md §2.75): "Rate it" opens Windows' own Microsoft
/// Store rating dialog and the banner never comes back; "Another time" asks again after another 100 pastes; "Nah, let's
/// not" never asks again. The banner is the app's own because Windows' dialog has fixed buttons and no "another time".
/// </para>
/// <para>
/// <b>The same words for everyone.</b> No "Do you like it?" step that sends only happy users to the Store: the Store's
/// policies count steering reviews as manipulation. Every user who reaches the counts sees the same question.
/// </para>
/// <para>
/// <b>What counts as a paste</b> is the caller's: every item the panel puts on the clipboard through a choice, also when
/// it only copies (the user switched pasting off, or no window was there to paste into), since that is how such a user
/// pastes.
/// </para>
/// <para>
/// <b>Saving.</b> The count lives in the settings file, and every write of that file makes the app apply its settings
/// again; so the count is written every <see cref="SaveEvery"/> pastes and at exit, not at each paste
/// (<see cref="ShouldSave"/>). A crash loses at most the pastes since the last write.
/// </para>
/// <para>Pure and clock-injected, so every rule here is unit-tested.</para>
/// </remarks>
public static class RatingPrompt
{
    /// <summary>How many pastes are counted before the banner shows, the first time and after "Another time".</summary>
    public const int PastesBeforeAsking = 100;

    /// <summary>How many pastes may pass between two writes of the count (<see cref="ShouldSave"/>).</summary>
    public const int SaveEvery = 10;

    /// <summary>
    /// Where counting stops: far beyond <see cref="PastesBeforeAsking"/>, so a hand-edited count can never overflow.
    /// </summary>
    public const int MaxPastes = 1_000_000;

    /// <summary>
    /// The least time between the first counted paste and the first question: two weeks of use, so a user is asked about
    /// an app they know, not one they installed yesterday and pasted from 100 times in a busy afternoon.
    /// </summary>
    public static readonly TimeSpan WaitBeforeAsking = TimeSpan.FromDays(14);

    /// <summary>
    /// How far ahead of "now" a remembered start may lie before it is taken for a mistake (the clock was wrong when it was
    /// written, or the file was edited): then the next counted paste starts the wait again (<see cref="AfterPaste"/>),
    /// where believing it would put the question off until that time plus <see cref="WaitBeforeAsking"/>.
    /// </summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromDays(1);

    /// <summary>
    /// Whether the banner should show now: the question is not settled, <see cref="PastesBeforeAsking"/> pastes were
    /// counted, and the first counted paste is at least <see cref="WaitBeforeAsking"/> old.
    /// </summary>
    /// <remarks>
    /// A start in the future is never old enough, however far ahead it lies; <see cref="AfterPaste"/> replaces one that
    /// lies more than <see cref="ClockSlack"/> ahead at the next paste.
    /// </remarks>
    /// <param name="state">The prompt's progress.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when the panel should show the banner.</returns>
    public static bool IsDue(RatingPromptState state, DateTimeOffset now) =>
        !state.Done
        && state.Pastes >= PastesBeforeAsking
        && state.CountingSinceUtc is { } since
        && now - since >= WaitBeforeAsking;

    /// <summary>
    /// The progress after one more counted paste: one more paste (at most <see cref="MaxPastes"/>), and the wait started
    /// now when it never started or its start lies more than <see cref="ClockSlack"/> ahead. A settled question counts
    /// nothing.
    /// </summary>
    /// <param name="state">The progress before the paste.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The progress after it.</returns>
    public static RatingPromptState AfterPaste(RatingPromptState state, DateTimeOffset now)
    {
        if (state.Done)
        {
            return state;
        }

        // A start far in the future cannot be right; trusting it would put the question off for as long. A start only a
        // little ahead (the clock was set back by minutes) is believed: it costs at most a day of the two weeks.
        var since = state.CountingSinceUtc is { } start && start - now <= ClockSlack ? start : now;
        return state with { Pastes = Math.Clamp(state.Pastes, 0, MaxPastes - 1) + 1, CountingSinceUtc = since };
    }

    /// <summary>
    /// The progress after the user answered the banner: "Rate it" and "Nah, let's not" settle it for good; "Another time"
    /// starts the paste count again and keeps the start of the wait.
    /// </summary>
    /// <param name="state">The progress before the answer.</param>
    /// <param name="answer">What the user chose.</param>
    /// <returns>The progress after it.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="answer"/> is not a <see cref="RatingAnswer"/>.</exception>
    public static RatingPromptState Answer(RatingPromptState state, RatingAnswer answer) => answer switch
    {
        RatingAnswer.Rate or RatingAnswer.Never => state with { Done = true },
        RatingAnswer.Later => state with { Pastes = 0 },
        _ => throw new ArgumentOutOfRangeException(nameof(answer), answer, "Not a rating answer."),
    };

    /// <summary>
    /// Whether the progress must be written now: it settled or started again, its wait started, the count passed one more
    /// multiple of <see cref="SaveEvery"/> (so reaching <see cref="PastesBeforeAsking"/> is written too), or it went back.
    /// </summary>
    /// <remarks>
    /// Between two writes only the count moves, by fewer than <see cref="SaveEvery"/>; that is what an unclean end of the
    /// app may lose. The app also writes whatever differs at exit.
    /// </remarks>
    /// <param name="saved">The progress last written.</param>
    /// <param name="current">The progress now.</param>
    /// <returns><see langword="true"/> to write <paramref name="current"/>.</returns>
    public static bool ShouldSave(RatingPromptState saved, RatingPromptState current) =>
        current.Done != saved.Done
        || current.CountingSinceUtc != saved.CountingSinceUtc
        || current.Pastes < saved.Pastes
        || current.Pastes / SaveEvery != saved.Pastes / SaveEvery;

    /// <summary>
    /// The least time Windows' rating dialog is open when a person closed it: an answer of "canceled" that comes sooner, and
    /// says nothing about why, is taken for a dialog that never showed (<see cref="DialogWasShown"/>).
    /// </summary>
    /// <remarks>
    /// Measured 2026-12-02 in a test desktop whose Store could not show the dialog: Windows answered "canceled" after 1.0
    /// to 2.7 s with nothing on screen. A person who sees the dialog, reads it and closes it takes longer than that; one who
    /// closes it within the time gets the Store's own review page, which they asked for with "Rate it" anyway.
    /// </remarks>
    public static readonly TimeSpan QuickestAnswer = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Reads the two words that matter of the JSON Windows hands back with the rating dialog's result
    /// (<c>StoreRateAndReviewResult.ExtendedJsonData</c>, documented as
    /// <c>{"status": "success" | "aborted", "data": {"updated": false}, "errorDetails": "…"}</c>): its status word and its
    /// error text, each cut to 100 characters, without control characters and trimmed. Never throws.
    /// </summary>
    /// <param name="json">The JSON, or <see langword="null"/>.</param>
    /// <returns>
    /// The status word and the error text; an empty string for a field that is missing or not a string, and both empty for
    /// a JSON that is not an object, or no JSON at all.
    /// </returns>
    public static (string Status, string Details) ReadStoreAnswer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ("", "");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ("", "");
            }

            return (Field(document.RootElement, "status"), Field(document.RootElement, "errorDetails"));
        }
        catch (JsonException)
        {
            return ("", "");
        }

        // One string field, made safe for a log line: the answer is Microsoft's, never the user's text, but a log stays one
        // line whatever it holds.
        static string Field(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            {
                return "";
            }

            return new string((value.GetString() ?? "").Where(c => !char.IsControl(c)).Take(100).ToArray()).Trim();
        }
    }

    /// <summary>
    /// Whether Windows' Microsoft Store rating dialog was on screen for the user, from what it answered: when it was not,
    /// the app opens its review page in the Store app instead, so "Rate it" never ends in nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why "canceled" is not enough.</b> Windows answers <see cref="StoreDialogStatus.CanceledByUser"/> also when it
    /// could not show the dialog at all: measured 2026-12-02 in a test desktop, the Store's own log said "Request Rate and
    /// Review Operation failed to get any status due to a purchase app not install error", and the app got "canceled",
    /// status word "aborted", no error text, after one to three seconds, with nothing on screen.
    /// </para>
    /// <para>
    /// So "canceled" counts as shown only without an extended error, and when Windows says why the dialog was left (its
    /// documented answer for a user who closes it is the error text "Navigation was unsuccessful") or the dialog was open at
    /// least <see cref="QuickestAnswer"/>.
    /// </para>
    /// </remarks>
    /// <param name="status">What Windows answered.</param>
    /// <param name="extendedError">The answer's extended error code (<c>StoreRateAndReviewResult.ExtendedError</c>), 0 for none.</param>
    /// <param name="details">The answer's error text (<see cref="ReadStoreAnswer"/>); empty for none.</param>
    /// <param name="open">How long the request took, from the call to its answer.</param>
    /// <returns><see langword="true"/> when the dialog was on screen and the user rated or closed it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="details"/> is <see langword="null"/>.</exception>
    public static bool DialogWasShown(StoreDialogStatus status, int extendedError, string details, TimeSpan open)
    {
        ArgumentNullException.ThrowIfNull(details);
        return status switch
        {
            StoreDialogStatus.Succeeded => true,
            StoreDialogStatus.CanceledByUser => extendedError == 0 && (details.Length > 0 || open >= QuickestAnswer),
            _ => false,
        };
    }
}
