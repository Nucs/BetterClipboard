using System.Diagnostics;
using BetterClipboard.App.Views;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App;

/// <summary>
/// The What's new window (CLAUDE.md §2.96): opened by itself once after every update (the owner, 2026-12-29: "After every
/// update"), at the next pause of a user who is there, and at any time from the tray icon's menu, from Settings and from the
/// notification of an installed update.
/// </summary>
/// <remarks>
/// <para>
/// <b>The start only plans it</b> (<see cref="PlanWhatsNew"/>). Whether there is news, and which moment fits, is
/// <see cref="WhatsNewRules"/>'; a timer asks for the moment. An update that came in the night, by the Microsoft Store or an
/// administrator, waits until somebody touches the PC, and a full-screen app is never covered.
/// </para>
/// <para>
/// <b>Made first, shown at the next pause.</b> Reading the content, building the window and drawing its first pictures takes a good
/// half second. So one pause starts that, and the window comes up in the same pause or the next one, asked again right before it
/// shows: a user who went on typing meanwhile is not interrupted by a window that was right half a second ago.
/// </para>
/// <para>
/// The version is noted as seen the moment the window shows (<c>AppSettings.WhatsNewSeen</c>), not when it closes: Windows may end
/// the app in between, and the same window at every start would be worse than one not read to its end.
/// </para>
/// <para>UI thread only, except for reading the content.</para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>The tag of the notification of an installed update: a click on it opens the window (<see cref="OnNotificationClicked"/>).</summary>
    private const string WhatsNewNotificationTag = "whats-new";

    /// <summary>How often the moment is asked for while nobody is at the PC: a pause after their first touch is soon enough.</summary>
    private static readonly TimeSpan WhatsNewSlowCheck = TimeSpan.FromSeconds(2);

    /// <summary>The window, from its making to its close; <see langword="null"/> otherwise.</summary>
    private WhatsNewWindow? whatsNewWindow;

    /// <summary>Asks for the moment while news wait to be shown; <see langword="null"/> when none do.</summary>
    private DispatcherQueueTimer? whatsNewTimer;

    /// <summary>The version whose news wait to be shown by themselves; <see langword="null"/> for none.</summary>
    private SemanticVersion? whatsNewDue;

    /// <summary>Whether this start has looked for news already: not before the user's settings are known.</summary>
    private bool whatsNewLookedFor;

    /// <summary>Whether BetterClipboard was used before this start (<see cref="PlanWhatsNew"/>).</summary>
    private bool whatsNewUsedBefore;

    /// <summary>What the window waits for, as last logged.</summary>
    private string? whatsNewWaitsFor;

    /// <summary>Whether the window is being made or drawn right now: a second request meanwhile makes no second one.</summary>
    private bool whatsNewBeingMade;

    /// <summary>Whether the window that is being made was asked for by hand, so that it comes in front, whatever the moment.</summary>
    private bool whatsNewWanted;

    /// <summary>
    /// Whether the user pressed <em>Update and restart</em> for the version that runs since then (<see cref="ReportLastUpdate"/>):
    /// they wait for it, so the window needs no sign that somebody is there.
    /// </summary>
    private bool updateWasAskedFor;

    /// <summary>The day this process was the first of a new version; <see langword="null"/> when it is not.</summary>
    private DateOnly? updatedOn;

    /// <summary>When the start planned the window (<see cref="Environment.TickCount64"/>).</summary>
    private long whatsNewPlannedAt;

    /// <summary>Whether the window will open by itself soon: whoever would tell of the update some other way leaves it to the window.</summary>
    private bool WhatsNewWillOpen => whatsNewDue is not null;

    /// <summary>
    /// Looks whether this start brings news, and from then on waits for the moment to show them. Called early in the start, before
    /// anything that would tell of the update by itself.
    /// </summary>
    /// <param name="usedBefore">Whether a history existed before this start: without one everything is new, and nothing is news.</param>
    private void PlanWhatsNew(bool usedBefore)
    {
        whatsNewUsedBefore = usedBefore;
        whatsNewPlannedAt = Environment.TickCount64;
        LookForWhatsNew();
        if (whatsNewLookedFor && whatsNewDue is null)
        {
            return;
        }

        whatsNewTimer = ui.CreateTimer();
        whatsNewTimer.Interval = WhatsNewRules.CheckInterval;
        whatsNewTimer.IsRepeating = true;
        whatsNewTimer.Tick += WhatsNewTimer_Tick;
        whatsNewTimer.Start();
    }

    /// <summary>
    /// Finds out, once, whether the window is due. Not while the user's settings could not be read: whether they want it, and what
    /// they have seen, is not known then, and the mark would be lost with the defaults.
    /// </summary>
    private void LookForWhatsNew()
    {
        if (whatsNewLookedFor || Settings.HasUnreadFile || !SemanticVersion.TryParse(Version, out var running))
        {
            return;
        }

        whatsNewLookedFor = true;
        var due = WhatsNewRules.Find(running, Settings.Current.WhatsNewSeen, whatsNewUsedBefore, Settings.Current.ShowWhatsNew);
        if (due.MarkSeen is { } first)
        {
            NoteWhatsNewSeen(first);
        }

        if (due.Show is { } version)
        {
            whatsNewDue = version;
            updatedOn = DateOnly.FromDateTime(DateTime.Now);
            AppLog.Info($"What's new: the news of {version} are shown at the next pause of the user.");
        }
    }

    /// <summary>Asks whether the moment has come, and makes or shows the window then.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void WhatsNewTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (ClosingDown)
        {
            StopWaitingWithWhatsNew();
            return;
        }

        LookForWhatsNew();
        if (!whatsNewLookedFor)
        {
            return;
        }

        if (whatsNewDue is null || !Settings.Current.ShowWhatsNew)
        {
            // Nothing new, or switched off in Settings while it waited: a window made already goes unseen.
            StopWaitingWithWhatsNew();
            if (whatsNewWindow is { IsShown: false } unseen)
            {
                unseen.Close();
            }

            return;
        }

        var state = CaptureWhatsNewState();
        string? reason = WhatsNewRules.WaitingFor(state);
        sender.Interval = state.SinceInput > WhatsNewRules.Presence ? WhatsNewSlowCheck : WhatsNewRules.CheckInterval;
        if (reason is not null)
        {
            // Typing and pauses alternate all day: only what lasts is worth a line.
            if (reason != whatsNewWaitsFor && state.SinceInput > WhatsNewRules.Pause)
            {
                whatsNewWaitsFor = reason;
                AppLog.Info($"What's new: waiting, {reason}.");
            }

            return;
        }

        if (whatsNewBeingMade)
        {
            return;
        }

        if (whatsNewWindow is not { } window)
        {
            _ = MakeWhatsNewWindowAsync();
            return;
        }

        _ = ShowWhatsNewBesideWorkAsync(window);
    });

    /// <summary>
    /// Brings the finished window up beside the user's work, if the moment still fits once it is drawn; else the timer goes on
    /// asking. Never throws.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>A task completing when it is on screen, or hidden again.</returns>
    private async Task ShowWhatsNewBesideWorkAsync(WhatsNewWindow window)
    {
        whatsNewBeingMade = true;
        try
        {
            // Asked for by hand while it was drawn, it comes up as such a window does (below).
            if (await window.ShowBesideWorkAsync(() => !whatsNewWanted && whatsNewDue is not null && WhatsNewRules.WaitingFor(CaptureWhatsNewState()) is null))
            {
                StopWaitingWithWhatsNew();
                NoteWhatsNewShown("after the update, beside the user's work");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("What's new: the window could not be shown.", ex);
            StopWaitingWithWhatsNew();
        }
        finally
        {
            whatsNewBeingMade = false;
        }

        if (!ClosingDown && whatsNewWanted && whatsNewWindow is not null)
        {
            await PresentWhatsNewAsync();
        }
    }

    /// <summary>The facts <see cref="WhatsNewRules.WaitingFor"/> decides on, as of now.</summary>
    /// <returns>The state.</returns>
    private WhatsNewState CaptureWhatsNewState() => new()
    {
        Exiting = ClosingDown,
        OtherWindowOpen = settingsWindow is not null || languageWindow is not null || errorReportWindow is not null || setupWindow is not null
            || languagePickerDue || ErrorReportQuestionDue,

        // A pinned panel stays for hours and is no reason to keep the news back.
        PanelOpen = flyout is { IsOpen: true, StaysOpen: false },
        PasteInProgress = pasteTurn is not null,
        UpdateInProgress = UpdateStatus?.IsInstalling == true,
        UserBusy = UserActivity.UserBusy(),
        UpdateWasAskedFor = updateWasAskedFor,
        SinceStart = TimeSpan.FromMilliseconds(Environment.TickCount64 - whatsNewPlannedAt),
        SinceInput = UserActivity.SinceLastInput(),
        KeysOrButtonsHeld = UserActivity.AnyModifierOrButtonHeld(),
    };

    /// <summary>Stops asking for the moment: the window shows, or nobody waits for it any more.</summary>
    private void StopWaitingWithWhatsNew()
    {
        whatsNewDue = null;
        if (whatsNewTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= WhatsNewTimer_Tick;
            whatsNewTimer = null;
        }
    }

    /// <summary>
    /// Opens the window, or brings it to the front (the tray icon's menu, Settings, the notification of an installed update). News
    /// that waited for a pause are shown with it.
    /// </summary>
    public void ShowWhatsNew()
    {
        if (ClosingDown)
        {
            return;
        }

        // The same order as for Settings (ShowSettings): a start that waits, the language, the Store edition's setup.
        if (startWait is not null)
        {
            TellStartWait();
            return;
        }

        if (languageWindow is not null)
        {
            languageWindow.Present();
            return;
        }

        if (setupWindow is not null)
        {
            setupWindow.Present();
            return;
        }

        // An always-on-top panel would cover the window even after it takes the keyboard.
        if (flyout is { IsOpen: true } panel)
        {
            panel.CloseByUser(restoreFocus: false);
        }

        StopWaitingWithWhatsNew();
        whatsNewWanted = true;
        if (whatsNewWindow is not null && !whatsNewBeingMade)
        {
            _ = PresentWhatsNewAsync();
        }
        else if (!whatsNewBeingMade)
        {
            _ = MakeWhatsNewWindowAsync();
        }
    }

    /// <summary>Brings the finished window to the front for a user who asked for it. Never throws.</summary>
    /// <returns>A task completing when it is on screen.</returns>
    private async Task PresentWhatsNewAsync()
    {
        whatsNewWanted = false;
        if (whatsNewWindow is not { } window)
        {
            return;
        }

        try
        {
            await window.PresentAsync();
            if (window.IsShown)
            {
                NoteWhatsNewShown("on request");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("What's new: the window could not be shown.", ex);
        }
    }

    /// <summary>
    /// Reads the content and makes the window. A window the user asked for shows at once then; one that is due waits for the timer,
    /// since the moment may have passed meanwhile. Never throws.
    /// </summary>
    /// <returns>A task completing when the window is made, or could not be.</returns>
    private async Task MakeWhatsNewWindowAsync()
    {
        whatsNewBeingMade = true;
        try
        {
            var time = Stopwatch.StartNew();

            // The interface's, at every opening: the button that turns the window into English and back is this window's alone.
            var language = UiText.Current;
            string? seenBefore = Settings.Current.WhatsNewSeen;
            var pages = await Task.Run(() => ReadWhatsNew(language.Tag)).ConfigureAwait(true);
            if (ClosingDown)
            {
                return;
            }

            if (pages.Count == 0)
            {
                // Only a build whose version is older than all content: the list on GitHub is what there is.
                AppLog.Warn($"What's new: there is no content for {Version}.");
                StopWaitingWithWhatsNew();
                if (whatsNewWanted)
                {
                    whatsNewWanted = false;
                    OpenWebLink(ReleasesPage);
                }

                return;
            }

            int missing = pages.Sum(page => page.MissingPictures);
            if (missing > 0)
            {
                AppLog.Warn($"What's new: {missing} picture(s) are missing beside the program; their places stay empty.");
            }

            var window = new WhatsNewWindow(this, pages, language, seenBefore, updatedOn == DateOnly.FromDateTime(DateTime.Now));
            window.Closed += OnWhatsNewWindowClosed;
            whatsNewWindow = window;
            AppLog.Info($"What's new: the window with {pages.Count} version(s) was made in {time.ElapsedMilliseconds} ms.");
        }
        catch (Exception ex)
        {
            // A window that only tells of news must never take the app down, nor come back to fail again at every pause.
            AppLog.Error("What's new: the window could not be made.", ex);
            StopWaitingWithWhatsNew();
            whatsNewWanted = false;
        }
        finally
        {
            whatsNewBeingMade = false;
        }

        if (!ClosingDown && whatsNewWanted && whatsNewWindow is not null)
        {
            await PresentWhatsNewAsync();
        }
    }

    /// <summary>Reads every version this program can show, with the files of its pictures. Runs on the thread pool.</summary>
    /// <param name="language">The interface language's tag.</param>
    /// <returns>The versions, the newest first. One whose content is damaged is left out (logged): the others still show.</returns>
    private static List<WhatsNewPage> ReadWhatsNew(string language)
    {
        var pages = new List<WhatsNewPage>();
        if (!SemanticVersion.TryParse(Version, out var running))
        {
            return pages;
        }

        foreach (var version in WhatsNewCatalog.Versions(running))
        {
            try
            {
                pages.Add(WhatsNewCatalog.Load(version, language, AppContext.BaseDirectory));
            }
            catch (InvalidDataException ex)
            {
                AppLog.Error($"What's new: the content of {version} cannot be shown.", ex);
            }
        }

        return pages;
    }

    /// <summary>Reads the versions a window shows in another language, for its button that turns it into English and back.</summary>
    /// <remarks>
    /// The same versions in the same order, whatever happens: the window counts on it, its list stays as it is and only changes its
    /// words. Reads files, so it runs on the thread pool.
    /// </remarks>
    /// <param name="pages">What the window shows.</param>
    /// <param name="language">The language it is to show.</param>
    /// <returns>
    /// A page for each of <paramref name="pages"/>. One whose content cannot be read in that language stays as it is (logged): the
    /// others still change.
    /// </returns>
    internal static Task<IReadOnlyList<WhatsNewPage>> ReadWhatsNewAsync(IReadOnlyList<WhatsNewPage> pages, UiLanguage language) =>
        Task.Run<IReadOnlyList<WhatsNewPage>>(() =>
        {
            var translated = new List<WhatsNewPage>(pages.Count);
            foreach (var page in pages)
            {
                try
                {
                    translated.Add(WhatsNewCatalog.Load(page.Release.Version, language.Tag, AppContext.BaseDirectory));
                }
                catch (InvalidDataException ex)
                {
                    AppLog.Error($"What's new: the content of {page.Release.Version} cannot be shown in {language}.", ex);
                    translated.Add(page);
                }
            }

            return translated;
        });

    /// <summary>The window shows: its newest version counts as seen from now on.</summary>
    /// <param name="how">How it came up, for the log.</param>
    private void NoteWhatsNewShown(string how)
    {
        AppLog.Info($"What's new: the window shows, {how}.");
        if (SemanticVersion.TryParse(Version, out var running) && WhatsNewCatalog.Versions(running) is [var newest, ..])
        {
            NoteWhatsNewSeen(newest);
        }
    }

    /// <summary>Notes a version as seen, unless a newer one is noted already (a program that went back to an older version).</summary>
    /// <param name="version">The version.</param>
    private void NoteWhatsNewSeen(SemanticVersion version)
    {
        if (!SemanticVersion.TryParse(Settings.Current.WhatsNewSeen, out var seen) || version > seen)
        {
            Settings.Update(settings => settings with { WhatsNewSeen = version.ToString() });
        }
    }

    /// <summary>
    /// The window closed: forget it, and give back its memory: the pictures by a collection, what WinUI keeps of it (some 30 MB,
    /// measured) by the silent restart that Settings has too (CLAUDE.md §2.46).
    /// </summary>
    /// <param name="sender">The closed window.</param>
    /// <param name="args">Close data.</param>
    private void OnWhatsNewWindowClosed(object sender, WindowEventArgs args)
    {
        // Taken off for the reason OnSettingsWindowClosed names: a handler keeps a closed window alive.
        if (sender is WhatsNewWindow closed)
        {
            closed.Closed -= OnWhatsNewWindowClosed;
        }

        whatsNewWindow = null;
        RequestMemoryReclaim("the What's new window closed", SettingsClosedReclaimDelay);
        RestartWhenQuiet();
    }

    /// <summary>"Open the panel" beside a story: at the mouse, as from the tray icon's menu.</summary>
    internal void ShowPanelFromWhatsNew() => ShowFlyout(ForegroundContext.CursorOnly());

    /// <summary>
    /// Opens Settings, at one of its cards: a story's button or link (CLAUDE.md §2.96). The card is shown as a click in the side
    /// menu shows it.
    /// </summary>
    /// <param name="card">The card's English title; <see langword="null"/> opens Settings as it is.</param>
    internal void ShowSettingsCard(string? card)
    {
        ShowSettings();

        // Null while another window comes before Settings (ShowSettings shows that one).
        if (card is not null)
        {
            settingsWindow?.ShowCard(card);
        }
    }
}
