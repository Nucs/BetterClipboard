using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Packaging;
using Microsoft.UI.Dispatching;
using Windows.Services.Store;
using WinRT.Interop;

namespace BetterClipboard.App;

/// <summary>
/// The Microsoft Store edition's request for a rating (CLAUDE.md §2.75): pastes are counted, and once
/// <see cref="RatingPrompt"/> says so, the panel opens with a banner at its top, "Would you rate BetterClipboard in the
/// Microsoft Store? It helps other people find it.", and three answers: "Rate it" (Windows' own Store rating dialog),
/// "Another time" (100 more pastes) and "Nah, let's not" (never again). The banner itself is the panel's
/// (<c>Views/ClipboardFlyout.Rating.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the Store edition</b> (<see cref="RatingPromptApplies"/>): Windows' rating dialog rates the app the Store
/// installed, and no other kind of install has a Store page to rate. Not an isolated instance of it either: a test copy
/// must not ask the user to rate the real product.
/// </para>
/// <para>
/// <b>The count lives in memory</b> (<see cref="ratingState"/>), read from the settings at its first use, and goes to the
/// settings file when <see cref="RatingPrompt.ShouldSave"/> says so (at most every ten pastes, and every answer) and at
/// exit (<see cref="SaveRatingPromptAtExit"/>): every write of that file makes the app apply its settings again, which a
/// paste has no business doing. The silent restart (CLAUDE.md §2.46) is an exit, so its new process reads the count the
/// old one wrote.
/// </para>
/// <para>
/// <b>Never while the panel is on screen.</b> The banner appears or goes only while the panel is concealed or about to be
/// presented: a banner that appeared under a pinned panel's mouse would push every card down by its height, right where
/// the user clicks item after item.
/// </para>
/// <para>
/// Logs (content-free): when it becomes due, the first time a session shows it, each answer, and what Windows' dialog said.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// The prompt's progress in this session, read from the settings at its first use (<see cref="RatingState"/>);
    /// <see langword="null"/> until then. UI thread only.
    /// </summary>
    private RatingPromptState? ratingState;

    /// <summary>The progress last written to the settings file (or read from it). UI thread only.</summary>
    private RatingPromptState ratingSaved;

    /// <summary>Whether a write of the progress waits in the UI thread's queue (one at a time, the latest state).</summary>
    private bool ratingSaveQueued;

    /// <summary>Whether this session logged the banner on screen already (once a session is enough).</summary>
    private bool ratingShownLogged;

    /// <summary>
    /// Whether this copy asks for a rating at all: the Microsoft Store edition (<see cref="IsStoreEdition"/>), not an
    /// isolated instance of it (<c>BETTERCLIPBOARD_DATA_DIR</c>), and not exiting.
    /// </summary>
    private bool RatingPromptApplies => IsStoreEdition && paths.InstanceScope is null && !exiting;

    /// <summary>
    /// The prompt's progress, read from the settings the first time it is asked for (they are loaded by then: only a
    /// running app pastes or shows its panel). UI thread only.
    /// </summary>
    private RatingPromptState RatingState
    {
        get
        {
            if (ratingState is { } state)
            {
                return state;
            }

            ratingSaved = RatingPromptState.From(Settings.Current);
            ratingState = ratingSaved;
            return ratingSaved;
        }
    }

    /// <summary>
    /// Whether the panel should show the rating banner when it is presented next (<see cref="RatingPrompt.IsDue"/>):
    /// always <see langword="false"/> for every copy but the Store edition. Cheap. UI thread only.
    /// </summary>
    public bool IsRatingPromptDue => RatingPromptApplies && settings is not null && RatingPrompt.IsDue(RatingState, DateTimeOffset.UtcNow);

    /// <summary>
    /// Counts one item the panel put on the clipboard through a choice — a paste, or a choice that only copied — toward the
    /// rating banner, and writes the count when <see cref="RatingPrompt.ShouldSave"/> says so. Does nothing for every copy
    /// but the Store edition. UI thread only (the end of <c>DeliverAsync</c>).
    /// </summary>
    /// <remarks>
    /// A choice that only copies counts too: with "Paste after choosing an item" off, every choice copies, and that is how
    /// such a user pastes. When this paste makes the banner due, the panel shows it from its next summon on
    /// (<c>ClipboardFlyout.ApplyRatingBanner</c>), never while it is on screen.
    /// </remarks>
    private void NoteRatedPaste()
    {
        if (!RatingPromptApplies || settings is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var before = RatingState;
        var after = RatingPrompt.AfterPaste(before, now);
        if (after == before)
        {
            return;
        }

        ratingState = after;
        if (!RatingPrompt.IsDue(before, now) && RatingPrompt.IsDue(after, now))
        {
            AppLog.Info($"Rating banner due: {after.Pastes:N0} pastes counted since {after.CountingSinceUtc:yyyy-MM-dd}; it shows at the top of the panel from its next summon (Microsoft Store edition).");
        }

        if (RatingPrompt.ShouldSave(ratingSaved, after))
        {
            SaveRatingPromptSoon();
        }
    }

    /// <summary>
    /// Notes that the panel was presented with the rating banner: logged the first time in a session, content-free. UI
    /// thread only.
    /// </summary>
    public void NoteRatingPromptShown()
    {
        if (ratingShownLogged || ratingState is not { } state)
        {
            return;
        }

        ratingShownLogged = true;
        AppLog.Info($"Rating banner shown at the top of the panel ({state.Pastes:N0} pastes counted since {state.CountingSinceUtc:yyyy-MM-dd}).");
    }

    /// <summary>
    /// Takes the user's answer to the rating banner (<see cref="RatingPrompt.Answer"/>) and writes it. For "Rate it" the
    /// panel opens Windows' Microsoft Store rating dialog itself right after (<see cref="ShowStoreRatingDialogAsync"/>):
    /// the dialog needs the panel's window in front. The panel has collapsed the banner already. UI thread only.
    /// </summary>
    /// <param name="answer">What the user chose.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="answer"/> is not a <see cref="RatingAnswer"/>.</exception>
    public void AnswerRatingPrompt(RatingAnswer answer)
    {
        if (!RatingPromptApplies || settings is null)
        {
            return;
        }

        ratingState = RatingPrompt.Answer(RatingState, answer);
        AppLog.Info(answer switch
        {
            RatingAnswer.Rate => "Rating banner: Rate it. Opening the Microsoft Store's rating dialog; the banner does not ask again.",
            RatingAnswer.Later => $"Rating banner: Another time. It asks again after {RatingPrompt.PastesBeforeAsking} more pastes.",
            _ => "Rating banner: Nah, let's not. It does not ask again.",
        });

        // Written soon, at low priority: the click that answered is still being handled. An exit before then writes it too.
        SaveRatingPromptSoon();
    }

    /// <summary>
    /// Writes the prompt's progress at exit when it differs from what the file holds: the pastes since the last write
    /// would be lost otherwise. Called first thing in <see cref="ExitAsync"/>, while the settings can still be written.
    /// </summary>
    private void SaveRatingPromptAtExit()
    {
        if (ratingState is not null)
        {
            WriteRatingPrompt();
        }
    }

    /// <summary>
    /// Queues one write of the prompt's latest progress at low priority on the UI thread (a second request while one waits
    /// changes nothing: the write takes the state it finds when it runs). Skipped once the app exits, which writes it
    /// itself (<see cref="SaveRatingPromptAtExit"/>).
    /// </summary>
    private void SaveRatingPromptSoon()
    {
        if (ratingSaveQueued)
        {
            return;
        }

        ratingSaveQueued = true;
        ui.TryEnqueueGuarded(DispatcherQueuePriority.Low, () =>
        {
            ratingSaveQueued = false;
            if (!exiting)
            {
                WriteRatingPrompt();
            }
        });
    }

    /// <summary>
    /// Writes the prompt's progress to the settings file when it differs from what was written last; only the three
    /// rating values change. A failed write is logged and tried again with a later paste or at exit.
    /// </summary>
    private void WriteRatingPrompt()
    {
        if (ratingState is not { } state || state == ratingSaved || settings is null)
        {
            return;
        }

        try
        {
            Settings.Update(s => state.ApplyTo(s));
            ratingSaved = state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Saving the rating banner's count failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Shows Windows' own Microsoft Store rating dialog for this app (<see cref="StoreContext.RequestRateAndReviewAppAsync"/>)
    /// over <paramref name="owner"/>, and waits until it closes. Logs what Windows said, content-free. Never throws.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The owner must stay on screen until the task completes.</b> A desktop app hands the Store API a window through
    /// <see cref="InitializeWithWindow"/> (without one the call fails with "Invalid window handle"). Watched in a test
    /// desktop (2026-12-02): Windows puts a modal proxy window under it, owned by it, and shows the dialog in a frame of its
    /// own over it; with the owner cloaked before or during the dialog, Windows answered
    /// <see cref="StoreRateAndReviewStatus.CanceledByUser"/> within seconds, with nothing or only a glimpse on screen. The
    /// panel therefore takes the keyboard and stays as it is until this task completes (<c>ClipboardFlyout.Rating.cs</c>).
    /// </para>
    /// <para>
    /// <b>"Canceled" can mean "never shown".</b> Windows answers "canceled" also when it could not show its dialog at all
    /// (the test desktop's Store logged "failed to get any status due to a purchase app not install error"), so the answer
    /// is weighed by <see cref="RatingPrompt.DialogWasShown"/>: a "canceled" that says nothing about why and comes within
    /// <see cref="RatingPrompt.QuickestAnswer"/> counts as not shown, and the caller opens the Store's review page.
    /// </para>
    /// <para>
    /// The call must start on the UI thread, which it does; its await keeps that thread free while the dialog shows, the
    /// dialog itself being another process's window. The answer says nothing about what the user wrote: its status, its
    /// extended error, and Windows' status word and error text (<see cref="RatingPrompt.ReadStoreAnswer"/>) are all that is
    /// logged.
    /// </para>
    /// </remarks>
    /// <param name="owner">The window the dialog belongs to: the panel's, shown and in front.</param>
    /// <returns>
    /// <see langword="true"/> when Windows showed its dialog and the user rated or closed it;
    /// <see langword="false"/> when Windows did not show it (no network, an error, the call refused, or a "canceled" that
    /// came before anybody could have answered): the caller then puts its window away and opens the app's review page in
    /// the Microsoft Store app instead (<see cref="OpenStoreReviewPageAsync"/>), where the Store says what is wrong.
    /// </returns>
    public static async Task<bool> ShowStoreRatingDialogAsync(nint owner)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var context = StoreContext.GetDefault();
            InitializeWithWindow.Initialize(context, owner);
            var result = await context.RequestRateAndReviewAppAsync();
            var open = clock.Elapsed;
            var (word, details) = RatingPrompt.ReadStoreAnswer(result.ExtendedJsonData);
            int error = result.ExtendedError?.HResult ?? 0;
            string answer = $"{result.Status}{(error != 0 ? $", 0x{error:X8}" : "")}" +
                (word, details) switch
                {
                    ("", "") => "",
                    (_, "") => $" ({word})",
                    ("", _) => $" ({details})",
                    _ => $" ({word}: {details})",
                };

            // The WinRT status and Core's mirror share their numbers (StoreDialogStatus).
            if (RatingPrompt.DialogWasShown((StoreDialogStatus)(int)result.Status, error, details, open))
            {
                AppLog.Info($"The Microsoft Store's rating dialog closed after {open.TotalSeconds:0.0} s: {answer}.");
                return true;
            }

            // Not the app's fault (no network, a Store that cannot show the dialog), so not a warning: the Store's own page
            // says what is wrong.
            AppLog.Info($"The Microsoft Store's rating dialog did not show ({answer}, after {open.TotalSeconds:0.0} s); opening the app's review page in the Microsoft Store app instead.");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Warn($"The Microsoft Store's rating dialog could not be opened ({ex.GetType().Name}, 0x{ex.HResult:X8}); opening the app's review page in the Microsoft Store app instead.");
        }

        return false;
    }

    /// <summary>
    /// Opens this app's ratings and reviews page in the Microsoft Store app, from a pool thread (a shell start on the UI
    /// thread can run a message loop of its own while Windows activates a packaged app, CLAUDE.md §4). The fallback when
    /// Windows could not show its rating dialog (<see cref="ShowStoreRatingDialogAsync"/>); the caller puts the panel away
    /// first, or the always-on-top panel would cover the Store's window.
    /// </summary>
    /// <returns>A task completing once Windows took the request or refused it (logged). Never faults.</returns>
    public static async Task OpenStoreReviewPageAsync()
    {
        if (PackageIdentity.FamilyName is not { } family)
        {
            return;
        }

        string address = $"ms-windows-store://review/?PFN={Uri.EscapeDataString(family)}";
        await Task.Run(() => OpenShellAddress(address, "The Microsoft Store's review page"));
    }
}
