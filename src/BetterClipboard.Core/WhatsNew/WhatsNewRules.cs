using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>What a start finds about the What's new window.</summary>
/// <param name="Show">The version to open the window for; <see langword="null"/> for none.</param>
/// <param name="MarkSeen">The version to note as seen without showing it (a first install); <see langword="null"/> for none.</param>
public readonly record struct WhatsNewDue(SemanticVersion? Show, SemanticVersion? MarkSeen);

/// <summary>
/// What the app knows when it asks whether the What's new window may come up now (CLAUDE.md §2.96). Captured on the UI thread
/// in one go, so the decision sees one moment.
/// </summary>
public sealed record WhatsNewState
{
    /// <summary>The app is exiting or restarting.</summary>
    public bool Exiting { get; init; }

    /// <summary>
    /// Another window of the app shows or waits for an answer: Settings, the language picker, the error-report window, the
    /// Microsoft Store edition's setup.
    /// </summary>
    public bool OtherWindowOpen { get; init; }

    /// <summary>The clipboard panel is on screen.</summary>
    public bool PanelOpen { get; init; }

    /// <summary>Several cards are being pasted: the window would take the place of the one they go into.</summary>
    public bool PasteInProgress { get; init; }

    /// <summary>An update is being installed: the next start shows the newer version's news.</summary>
    public bool UpdateInProgress { get; init; }

    /// <summary>Windows reports a full-screen app or game, or a presentation (<c>SHQueryUserNotificationState</c>).</summary>
    public bool UserBusy { get; init; }

    /// <summary>
    /// The user pressed <em>Update and restart</em> for this version, so they wait for it: the window need not wait until
    /// they touch something again.
    /// </summary>
    public bool UpdateWasAskedFor { get; init; }

    /// <summary>How long the app has run.</summary>
    public TimeSpan SinceStart { get; init; }

    /// <summary>How long ago the user last touched keyboard or mouse, anywhere in the session.</summary>
    public TimeSpan SinceInput { get; init; }

    /// <summary>A modifier key or a mouse button is held down right now.</summary>
    public bool KeysOrButtonsHeld { get; init; }
}

/// <summary>
/// When the What's new window opens by itself (CLAUDE.md §2.96; the owner, 2026-12-29: "After every update"): once per
/// version, after silent updates too, as soon as the user is there and pauses. Pure: the caller gathers the facts and owns the
/// timer.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is the one window a background start opens by itself without a question to ask</b>, so it is careful about the
/// moment: never over a full-screen app, never beside another window of the app, never in the middle of a sentence
/// (<see cref="Pause"/>), and after an update nobody was there for only once somebody is (<see cref="Presence"/>). It also
/// never takes the keyboard (<c>WhatsNewWindow.ShowBesideWork</c>).
/// </para>
/// <para>
/// <b>Once per version</b>, not per build: a development build of a version whose news was seen shows nothing, and neither does
/// a version that brings no content of its own.
/// </para>
/// </remarks>
public static class WhatsNewRules
{
    /// <summary>How long after its start the app leaves the user alone: the start's own work goes first.</summary>
    public static readonly TimeSpan AfterStart = TimeSpan.FromSeconds(5);

    /// <summary>How long nobody must have touched keyboard or mouse: longer than the gaps inside a sentence.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5);

    /// <summary>After this long without a touch nobody is taken to be there: the window waits for them.</summary>
    public static readonly TimeSpan Presence = TimeSpan.FromSeconds(30);

    /// <summary>How often the app asks again.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>What a start does: open the window, or only note the version as seen.</summary>
    /// <param name="current">The running version.</param>
    /// <param name="seen">The newest version whose news was shown (<c>AppSettings.WhatsNewSeen</c>); <see langword="null"/> or unreadable for never.</param>
    /// <param name="usedBefore">
    /// Whether BetterClipboard was used before this start (a history was there). Without it, everything is new to the user and
    /// nothing is news; a version from before this window leaves no mark but a history.
    /// </param>
    /// <param name="wanted">Whether the user wants the window after updates (<c>AppSettings.ShowWhatsNew</c>).</param>
    /// <returns>What to do. A window that is not wanted leaves the mark alone, so switching it on again shows the version that runs then.</returns>
    public static WhatsNewDue Find(SemanticVersion current, string? seen, bool usedBefore, bool wanted)
    {
        var versions = WhatsNewCatalog.Versions(current);
        if (versions.Count == 0)
        {
            return default;
        }

        var newest = versions[0];
        bool everSeen = SemanticVersion.TryParse(seen, out var last);
        if (everSeen && last >= newest)
        {
            return default;
        }

        if (!everSeen && !usedBefore)
        {
            return new WhatsNewDue(null, newest);
        }

        return wanted ? new WhatsNewDue(newest, null) : default;
    }

    /// <summary>
    /// Whether a version carries the word "New" in the list: the newest one always, and every other that came since the user last
    /// saw the window (an update may skip several versions, and all of them are news then).
    /// </summary>
    /// <param name="version">The version of the row.</param>
    /// <param name="newest">The newest version in the list.</param>
    /// <param name="seenBefore">What was seen before the window opened (<c>AppSettings.WhatsNewSeen</c>); <see langword="null"/> or unreadable for never.</param>
    /// <returns>Whether it is new to the user.</returns>
    public static bool IsNew(SemanticVersion version, SemanticVersion newest, string? seenBefore) =>
        version == newest || (SemanticVersion.TryParse(seenBefore, out var seen) && version > seen);

    /// <summary>
    /// What the window waits for, in English for the log; <see langword="null"/> when it may open now.
    /// </summary>
    /// <param name="state">The facts of this moment.</param>
    /// <returns>The reason, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static string? WaitingFor(WhatsNewState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        // From the most to the least lasting reason, so the log names what really holds it back.
        return state.Exiting ? "the app is exiting"
            : state.UpdateInProgress ? "an update is being installed"
            : state.OtherWindowOpen ? "another window of BetterClipboard is open"
            : state.PanelOpen ? "the panel is open"
            : state.PasteInProgress ? "several cards are being pasted"
            : state.UserBusy ? "a full-screen app or a presentation is running"
            : state.SinceStart < AfterStart ? "the app has only just started"
            : !state.UpdateWasAskedFor && state.SinceInput > Presence ? "nobody is at the PC"
            : state.KeysOrButtonsHeld ? "a key or mouse button is held down"
            : state.SinceInput < Pause ? "keyboard or mouse was used a moment ago"
            : null;
    }
}
