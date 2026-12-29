using BetterClipboard.Core.Localization;
using System.Diagnostics;
using BetterClipboard.Core;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Updates;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// The update system's half of the controller: owns the <see cref="UpdateService"/>, decides which copy may check and
/// install by itself, and offers the panel's update dialog and the Settings card what they need.
/// </summary>
/// <remarks>
/// <para>
/// <b>What leaves this PC.</b> While <see cref="AppSettings.CheckForUpdates"/> is on, one request a day for this
/// project's public release list on GitHub (no account, no identifier; the request names only the app version), plus the
/// package and its checksum list once the user approves an update. Nothing else in BetterClipboard uses the network.
/// </para>
/// <para>
/// <b>Which copy does what</b> (<see cref="UpdateInstallKind"/>): a copy installed by <c>install.ps1</c> checks by itself
/// and can replace itself; one extracted by hand checks but is sent to the download page (an update swaps the whole
/// folder, which is only safe for a folder the installer made); a Chocolatey copy does neither — its package manager
/// owns its files — and neither does a copy <c>install.ps1 -AllUsers</c> installed for every user, whose folder only an
/// administrator may change (its dialog gives the command to run as administrator). An isolated instance (<see cref="AppPaths.DataDirectoryVariable"/>) never checks by itself, so tests
/// and dev runs do not use up the user's request allowance at GitHub; only such an instance may be pointed at a stand-in
/// feed (<see cref="UpdateSource.FeedVariable"/>), so a variable set in the user's environment cannot redirect the
/// installed app's updates.
/// </para>
/// <para>
/// <b>Local builds</b> (since 2026-11-08). A copy installed by <c>install.ps1</c> also reads the dev-builds folder in its
/// data directory (<see cref="AppPaths.DevBuildsDirectory"/>), where <c>tools/release/publish-dev.ps1</c> publishes
/// development builds, and offers a newer one there before anything from GitHub (<see cref="UpdateCatalog"/>). A
/// <see cref="LocalBuildsWatcher"/> tells the service when the folder changed, so the update button lights up as soon as
/// a build is published. Nothing creates the folder but that script: on any other PC this costs one look at a folder that
/// does not exist, and one watch on the data folder for its name.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>
    /// The installer's transcript in the log folder. The name matches the app log's pattern, so the 14-day log cleanup
    /// removes it too.
    /// </summary>
    private const string UpdateLogFileName = "betterclipboard-update.log";

    /// <summary>How old the release list may be when the update dialog opens before it is asked for again.</summary>
    private static readonly TimeSpan UpdateDialogFreshness = TimeSpan.FromMinutes(5);

    /// <summary>The longest installer message shown in a notification; Windows cuts balloon text at 255 characters.</summary>
    private const int MaxNotificationText = 220;

    /// <summary>The update service (created in <see cref="Start"/>, disposed on exit); <see langword="null"/> when it could not start.</summary>
    private UpdateService? updates;

    /// <summary>Where releases come from: GitHub, or a stand-in feed for an isolated test instance.</summary>
    private UpdateSource updateSource = UpdateSource.GitHub;

    /// <summary>
    /// Watches the dev-builds folder for a copy that reads it (one the installer installed); <see langword="null"/> for
    /// every other copy and when the update system did not start. Disposed with the update service.
    /// </summary>
    private LocalBuildsWatcher? localBuildsWatcher;

    /// <summary>
    /// The update tip's series as <see cref="NoteUpdateReminderShown"/> last noted it in this session, or
    /// <see langword="null"/> before the first note. The settings get the same state a moment later (a queued write); until
    /// then, and if that write fails, this is what keeps the tip from showing twice on one reminder day. UI thread only.
    /// </summary>
    private UpdateReminderRecord? updateReminderNoted;

    /// <summary>
    /// Raised on the UI thread when anything about updates changed: a check started or ended, an update was found, a
    /// download moved on (up to ten times a second), or the settings changed what is offered.
    /// </summary>
    public event EventHandler? UpdateStatusChanged;

    /// <summary>
    /// What is known about updates right now, or <see langword="null"/> when the update system did not start (the panel
    /// then has no update button and Settings says so). Cheap to read from any thread.
    /// </summary>
    public UpdateSnapshot? UpdateStatus => updates?.Current;

    /// <summary>The page that lists every release, for "Open download page" and "View on GitHub".</summary>
    public Uri ReleasesPage => updateSource.ReleasesPage;

    /// <summary>Where the installer of an approved update writes what it did.</summary>
    public string UpdateLogPath => Path.Combine(paths.LogDirectory, UpdateLogFileName);

    /// <summary>
    /// Creates and starts the update service, and tells the user how an update that ran before this start ended. A
    /// failure is logged and leaves the app without updates: capture, paste and the tabs do not depend on them.
    /// </summary>
    private void StartUpdates()
    {
        // The Microsoft Store updates its edition (CLAUDE.md §2.47): no update service, so no request to GitHub, no update
        // button in the panel, and a card in Settings that says where updates come from. What this edition does instead
        // is ask Windows to start it again after the Store closed it for an update (Windows older than 11 24H2), and, where
        // Windows holds an update back while it runs, restart itself into that update at a quiet moment
        // (AppController.StoreUpdate.cs).
        if (IsStoreEdition)
        {
            AppLog.Info("Updates: this copy is the Microsoft Store edition; the Store updates it, and BetterClipboard itself asks nobody about updates.");
            RegisterRestartAfterStoreUpdate();
            StartStoreUpdates();
            return;
        }

        try
        {
            if (!SemanticVersion.TryParse(Version, out var current))
            {
                AppLog.Warn($"Updates are unavailable: this build's version ({Version}) is not a release version.");
                return;
            }

            updateSource = ResolveUpdateSource();
            var appDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var kind = InstalledCopyLocator.Detect(appDirectory, paths.InstallerStatePath, isolatedInstance: paths.InstanceScope is not null);

            // A copy extracted by hand updates itself in its own folder when this user may write there (CLAUDE.md §2.29);
            // one in Program Files without administrator rights, or on read-only media, keeps the download page.
            bool portableInPlace = kind == UpdateInstallKind.Portable && PortableUpdateInstaller.CanUpdateFolder(appDirectory);
            if (portableInPlace && PortableUpdateCommand.CleanLeftovers(appDirectory) is > 0 and var removed)
            {
                AppLog.Info($"Updates: removed {removed} backup folder(s) an earlier update left in this copy's folder.");
            }

            if (kind == UpdateInstallKind.Portable && PortableUpdateCommand.CountPreviousFiles(appDirectory) is > 0 and var notPutBack)
            {
                AppLog.Warn($"Updates: an update of this copy did not finish; {notPutBack} file(s) of the version before it are still in its folder ({PortableUpdate.PreviousFilesFolderPrefix}-…), so it may be a mix of two versions. The next update that succeeds removes them.");
            }

            // Only a copy that can install a build by itself reads the dev-builds folder: the others could only point at
            // a download page, and a local build has none.
            var localBuilds = kind == UpdateInstallKind.Installer ? paths.DevBuildsDirectory : null;
            var service = new UpdateService(
                new UpdateClient(updateSource, Version),
                new UpdateServiceOptions
                {
                    CurrentVersion = current,
                    Architecture = InstalledCopyLocator.OsArchitecture,
                    InstallKind = kind,
                    InstallDirectory = appDirectory,
                    WorkDirectory = paths.UpdatesDirectory,
                    InstallerLogPath = UpdateLogPath,

                    // While the user's settings could not be read (CLAUDE.md §2.88), nobody knows whether they want the app to
                    // ask GitHub by itself: it does not, and the check follows their switch once the file is back.
                    Settings = () => Settings.HasUnreadFile ? Settings.Current with { CheckForUpdates = false } : Settings.Current,

                    // Chocolatey updates its own copy, and an administrator the copy installed for every user (whose users
                    // may not be able to install anything). An isolated instance stays silent unless a test gave it a feed.
                    AllowAutomaticChecks = kind is not (UpdateInstallKind.Chocolatey or UpdateInstallKind.AllUsers) && (paths.InstanceScope is null || updateSource.IsOverride),
                    Installer = kind switch
                    {
                        UpdateInstallKind.Installer => new ScriptUpdateInstaller(),
                        UpdateInstallKind.Portable when portableInPlace => new PortableUpdateInstaller(),
                        _ => null,
                    },
                    PortableInPlace = portableInPlace,
                    LocalBuildsDirectory = localBuilds,
                });
            service.Changed += (_, _) => ui.TryEnqueueGuarded(() => UpdateStatusChanged?.Invoke(this, EventArgs.Empty));

            // Before Start, which empties the working folder: the installer's report of the update that led to this start.
            var last = service.TakeLastResult();
            updates = service;
            service.Start();
            StartLocalBuildsWatcher(localBuilds);
            var snapshot = service.Current;

            // What the start already offers (from the cached release list or the dev-builds folder): the next check may be
            // a day away, and without this line a lit update button has no trace in the log until then.
            var offered = snapshot.Offer is { } offer
                ? $"; offered from what is known: BetterClipboard {offer.Release.Version} ({(snapshot.IsLocalOffer ? "a local build" : snapshot.OffersOlderVersion ? "the way back to the latest release" : "an update")})"
                : string.Empty;
            AppLog.Info($"Updates: this copy is {DescribeInstallKind(kind, portableInPlace)}; automatic check {(snapshot.AutomaticChecks ? "on" : "off")}{(snapshot.IsDevBuild ? "; a development build (GitHub's latest release is always offered as the way back)" : string.Empty)}{offered}.");
            if (last is not null)
            {
                ReportLastUpdate(last);
            }
        }
        catch (Exception ex)
        {
            // Optional like the integrations: the rest of the app keeps working without it.
            AppLog.Error("Starting the update system failed.", ex);
        }
    }

    /// <summary>
    /// Watches the dev-builds folder and has the update service look into it whenever it changed. A failure only costs the
    /// immediacy: the service still looks hourly, at every check and when the update dialog opens.
    /// </summary>
    /// <param name="directory">The dev-builds folder, or <see langword="null"/> for a copy that does not read it.</param>
    private void StartLocalBuildsWatcher(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try
        {
            var watcher = new LocalBuildsWatcher(directory);

            // The watcher reports on a pool thread, where the service's folder read belongs; its change event then reaches
            // the UI thread through the subscription above.
            watcher.Changed += (_, _) => updates?.RefreshLocalBuilds();
            watcher.Start();
            localBuildsWatcher = watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            AppLog.Info($"The dev-builds folder is not watched ({ex.GetType().Name}); local builds are looked at hourly and when the update dialog opens.");
        }
    }

    /// <summary>
    /// Picks the release feed: GitHub, unless this is an isolated instance that a test pointed at a stand-in feed.
    /// </summary>
    /// <returns>The source to use.</returns>
    private UpdateSource ResolveUpdateSource()
    {
        var feed = Environment.GetEnvironmentVariable(UpdateSource.FeedVariable);
        if (string.IsNullOrWhiteSpace(feed))
        {
            return UpdateSource.GitHub;
        }

        if (paths.InstanceScope is null)
        {
            // The installed app only ever takes updates from GitHub, whatever its environment says.
            AppLog.Warn($"{UpdateSource.FeedVariable} is ignored: only an isolated instance ({AppPaths.DataDirectoryVariable}) may use a stand-in update feed.");
            return UpdateSource.GitHub;
        }

        if (UpdateSource.TryCreateOverride(feed) is { } standIn)
        {
            AppLog.Info("Updates: this isolated instance uses a stand-in release feed.");
            return standIn;
        }

        AppLog.Warn($"{UpdateSource.FeedVariable} is not a usable feed address (https, or http on this PC) and is ignored.");
        return UpdateSource.GitHub;
    }

    /// <summary>Words an install kind for the log, in English whatever the interface language: the log is the developer's.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="portableInPlace">For a portable copy: whether it can write its folder, and so update itself there.</param>
    /// <returns>A short description.</returns>
    private static string DescribeInstallKind(UpdateInstallKind kind, bool portableInPlace) => kind switch
    {
        UpdateInstallKind.Installer => "installed by the installer (it can update itself)",
        UpdateInstallKind.Chocolatey => "a Chocolatey install (Chocolatey updates it)",
        UpdateInstallKind.AllUsers => "installed for every user of this PC (an administrator updates it)",
        _ when portableInPlace => "not installed by the installer (it updates itself in its own folder)",
        _ => "not installed by the installer, in a folder it may not change (updates come from the download page)",
    };

    /// <summary>
    /// Tells the user how the update that restarted the app ended: the installer ran after the old version closed, so
    /// its report (<see cref="UpdateResult"/>) is the only way the outcome reaches them.
    /// </summary>
    /// <param name="result">The installer's report.</param>
    private void ReportLastUpdate(UpdateResult result)
    {
        if (result.Succeeded)
        {
            AppLog.Info($"The update to {Version} was installed.");
            updateWasAskedFor = true;
            updatedOn = DateOnly.FromDateTime(DateTime.Now);

            // The What's new window tells it better, with the version's pictures, and is about to open (AppController.WhatsNew.cs).
            // Where it is switched off, or has nothing for this version, the notification tells it and a click opens the window.
            if (!WhatsNewWillOpen)
            {
                tray?.ShowNotification(UiText.Format($"BetterClipboard was updated to {Version}"), UiText.Translate("Click here to see what is new."), WhatsNewNotificationTag);
            }

            return;
        }

        // The log keeps English; the notification below follows the interface language.
        AppLog.Warn($"The update{(result.Version.Length > 0 ? $" to {result.Version}" : string.Empty)} was not installed: {result.Error}");
        var version = result.Version.Length > 0 ? UiText.Format($" to {result.Version}") : string.Empty;

        // A portable copy's helper words its reasons with the update system's templates, which translate; an installer's
        // own report (install.ps1, English only) matches none and stays as it came.
        var error = UiText.TranslateFormatted(result.Error, UpdateMessages.Templates);
        var reason = error.Length > MaxNotificationText ? error[..MaxNotificationText] + "…" : error;
        tray?.ShowNotification(
            UiText.Format($"The update{version} was not installed"),
            reason.Length > 0 ? reason : UiText.Format($"The installed version is unchanged. Details: {UpdateLogPath}"));
    }

    /// <summary>"Check now": asks the feed for the release list at once, whatever the automatic setting says.</summary>
    /// <returns>A task completing when the check ended; it never fails (a failure is in <see cref="UpdateStatus"/>).</returns>
    public Task CheckForUpdatesAsync() => updates?.CheckAsync(userInitiated: true) ?? Task.CompletedTask;

    /// <summary>
    /// Makes the release list current for the update dialog (asked again when older than five minutes). Requests nothing
    /// while this copy does not check by itself: opening a dialog must not undo "never ask GitHub".
    /// </summary>
    /// <returns>A task completing when the list is fresh enough or the check ended; it never fails.</returns>
    public Task RefreshUpdatesForDialogAsync() => updates?.EnsureFreshAsync(UpdateDialogFreshness) ?? Task.CompletedTask;

    /// <summary>
    /// The user approved the offered update: download, verify, then the installer closes the app and starts the new
    /// version. Does nothing when this copy cannot install updates or none is offered.
    /// </summary>
    /// <returns>A task completing when the attempt ended inside this process (failure or cancellation); it never fails.</returns>
    public Task InstallUpdateAsync() => updates?.InstallAsync() ?? Task.CompletedTask;

    /// <summary>Cancels an approved update while it downloads or is verified; too late once the installer runs.</summary>
    public void CancelUpdate() => updates?.CancelInstall();

    /// <summary>
    /// Skips the offered version (the update button stops being highlighted for it; a newer one highlights it again), or
    /// stops skipping it.
    /// </summary>
    /// <param name="skip"><see langword="true"/> to skip the offered version, <see langword="false"/> to offer it again.</param>
    public void SkipOfferedUpdate(bool skip)
    {
        var offered = updates?.Current.Offer?.Release.Version.ToString();
        if (skip && offered is null)
        {
            return;
        }

        Settings.Update(s => s with { SkippedUpdateVersion = skip ? offered! : string.Empty });
    }

    /// <summary>
    /// The update tip's series as it stands: what this session noted last (<see cref="updateReminderNoted"/>), else what the
    /// settings keep. UI thread only.
    /// </summary>
    private UpdateReminderRecord CurrentReminderRecord => updateReminderNoted ?? UpdateReminderRecord.From(Settings.Current);

    /// <summary>
    /// Whether the panel should show its update tip now (CLAUDE.md §2.30): an update waits that the user did not skip, this
    /// copy checks for updates by itself, it is not a development build, and today is a reminder day of the offered
    /// version's series the tip has not shown on yet — day 1 (the first summon after the update was found), day 3, day 7
    /// and every seventh day after that; a missed day comes at the next summon, once (<see cref="UpdateReminder.IsDue"/>).
    /// Cheap: it reads two snapshots. UI thread only.
    /// </summary>
    public bool IsUpdateReminderDue =>
        !exiting && UpdateReminder.IsDue(UpdateStatus, CurrentReminderRecord, DateTimeOffset.UtcNow, TimeZoneInfo.Local);

    /// <summary>
    /// Notes that the user has just been told about the offered update — the panel's update tip was on screen long enough
    /// to be read or was acted on, or they opened the update dialog — so the next tip waits for the series' next reminder
    /// day (<see cref="UpdateReminder.Note"/>: day 1 of a new series when the offer is another version than the one the
    /// settings remember). Does nothing while no tip is wanted (nothing is offered, the version is skipped, this copy does
    /// not check by itself, a development build): there is no series to keep then, and the settings file is left alone.
    /// UI thread only.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The settings file is written at low priority on the UI thread, not inside this call: the callers are in the middle
    /// of showing something (a tip while the user may be typing, a dialog that is opening), and a file write has no place
    /// there. <see cref="IsUpdateReminderDue"/> answers from the new state at once (<see cref="updateReminderNoted"/>).
    /// </para>
    /// <para>
    /// A failed write is logged and costs one extra tip after the next start: this session does not show it again.
    /// </para>
    /// </remarks>
    /// <param name="byReminder">
    /// <see langword="true"/> when the tip itself was shown, which is logged once per reminder day (the line names the
    /// offered version and the series' days, nothing else); <see langword="false"/> when the user opened the update dialog.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the showing was noted; <see langword="false"/> when no tip is wanted, so nothing changed
    /// (the update dialog then asks once more when it closes, in case an offer arrived meanwhile).
    /// </returns>
    public bool NoteUpdateReminderShown(bool byReminder)
    {
        if (exiting || !UpdateReminder.IsWanted(UpdateStatus) || UpdateStatus is not { } snapshot)
        {
            return false;
        }

        var record = CurrentReminderRecord;
        var now = DateTimeOffset.UtcNow;
        var next = UpdateReminder.Note(record, snapshot, now);
        updateReminderNoted = next;

        // One line per reminder day the tip showed on: an action on a tip that already counted notes the same day again,
        // and the dialog's notes are not the tip's.
        if (byReminder)
        {
            var zone = TimeZoneInfo.Local;
            int day = UpdateReminder.ShownDay(next, zone);
            if (UpdateReminder.StartsNewSeries(record, snapshot, now) || day != UpdateReminder.ShownDay(record, zone))
            {
                AppLog.Info($"Update tip shown (BetterClipboard {next.Version} waits; day {day} of its reminders); the next one is due on day {UpdateReminder.NextReminderDay(day)}.");
            }
        }

        ui.TryEnqueueGuarded(DispatcherQueuePriority.Low, () => Settings.Update(s => next.ApplyTo(s)));
        return true;
    }

    /// <summary>
    /// Opens a web link from the update dialog (a release page, a link inside release notes) in the default browser.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only http and https: release notes are text from the network, and a link in them must never start a program or
    /// open a local file. The Markdown parser already keeps other schemes out; this is the second lock on the same door.
    /// </para>
    /// <para>
    /// The browser is started from a thread-pool thread and not awaited: a start through the shell runs Windows' own
    /// message loop, which must not run inside a XAML event on the UI thread (CLAUDE.md §4), and a browser that is slow
    /// to answer the shell must not hold the panel or Settings. Any thread may call this: the update tip calls it from
    /// the pool already. The rights to bring the browser forward are the process's, so its window still comes to the front.
    /// </para>
    /// </remarks>
    /// <param name="link">The link.</param>
    /// <returns>
    /// <see langword="true"/> when the link is a web link and its start was queued (a failure is logged);
    /// <see langword="false"/> for anything else.
    /// </returns>
    public bool OpenWebLink(Uri? link)
    {
        if (link is not { IsAbsoluteUri: true } || (link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        string address = link.AbsoluteUri;
        _ = Task.Run(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                // Content-free: the reason Windows gave, never the address. Nothing awaits this start, so every failure
                // is caught here; one that escaped would reach only the unobserved-task log.
                AppLog.Warn($"Opening a link in the browser failed: {ex.Message}");
            }
        });
        return true;
    }

    /// <summary>
    /// Puts a command on the clipboard (the dialog's "Copy command" for copies that do not update themselves). Written
    /// through the clipboard monitor, so it counts as BetterClipboard's own write and is not recorded as a new copy.
    /// </summary>
    /// <param name="text">The text to copy.</param>
    /// <returns>A task completing when the text is on the clipboard; failures are logged, never thrown.</returns>
    public async Task CopyTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text) || monitor is null)
        {
            return;
        }

        try
        {
            await monitor.WriteAsync([new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(text))]);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Copying a command to the clipboard failed: {ex.Message}");
        }
    }

    /// <summary>Opens the panel with the update dialog showing (the tray menu's "Update…" entry).</summary>
    public void ShowUpdate()
    {
        if (ClosingDown || updates is null)
        {
            return;
        }

        // The first start's language picker comes before the panel, whose labels would be in a language not chosen yet: brought
        // forward instead, as for Win+V (ShowFlyout).
        if (languageWindow is not null)
        {
            languageWindow.Present();
            return;
        }

        if (!TryGetPanel(ShowUpdate, out var window))
        {
            return;
        }

        if (window.IsOpen)
        {
            // A pinned panel may wait behind another app (CLAUDE.md §2.55): it takes the keyboard first, so its dialog opens
            // in front and keys reach it. A panel already in front is unchanged by this.
            window.BringForward();
        }

        window.OpenUpdateDialogWhenShown();
        if (window.IsOpen)
        {
            return;
        }

        ShowFlyout(ForegroundContext.CursorOnly());
    }

    /// <summary>Follows a settings change: whether this copy checks by itself, and whether the offered version is skipped.</summary>
    private void ApplyUpdateSettings() => updates?.ApplySettings();

    /// <summary>
    /// Stops the schedule and cancels a check or download in flight. A started installer keeps running: it is what asked
    /// the app to exit.
    /// </summary>
    /// <returns>A task completing when nothing of the update service runs any more.</returns>
    private async Task DisposeUpdatesAsync()
    {
        // The watcher first: a report arriving after this point must not reach a service that is going away.
        localBuildsWatcher?.Dispose();
        localBuildsWatcher = null;
        if (updates is { } service)
        {
            updates = null;
            await service.DisposeAsync();
        }
    }
}
