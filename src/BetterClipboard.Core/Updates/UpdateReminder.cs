using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Updates;

/// <summary>
/// Where the update tip's reminders stand for the version they are about, as the settings keep it: which version the
/// current series is for, when its tip was first shown (day 1 of the series), and when it was last shown.
/// </summary>
/// <remarks>
/// All three come from the settings file (<c>AppSettings.UpdateReminderVersion</c>, <c>UpdateReminderFirstShownUtc</c>,
/// <c>UpdateReminderShownUtc</c>), so any of them may be missing or wrong (an older version drops the first two when it
/// saves the file; a hand edit can write anything). <see cref="UpdateReminder"/> reads a record it cannot continue as the
/// start of a new series, never as a reason to stay silent for long.
/// </remarks>
/// <param name="Version">
/// The offered version the series is about, as <see cref="SemanticVersion.ToString"/> writes it; <see langword="null"/>
/// when no series was ever started.
/// </param>
/// <param name="FirstShownUtc">When the series' first reminder was shown: its day 1. <see langword="null"/> for none.</param>
/// <param name="LastShownUtc">When the user was last reminded of that version. <see langword="null"/> for never.</param>
public readonly record struct UpdateReminderRecord(string? Version, DateTimeOffset? FirstShownUtc, DateTimeOffset? LastShownUtc)
{
    /// <summary>Reads the reminders' state from the settings.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The state they keep.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static UpdateReminderRecord From(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.UpdateReminderVersion, settings.UpdateReminderFirstShownUtc, settings.UpdateReminderShownUtc);
    }

    /// <summary>Returns a copy of <paramref name="settings"/> that keeps this state, every other value as it was.</summary>
    /// <param name="settings">The settings to copy.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public AppSettings ApplyTo(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings with
        {
            UpdateReminderVersion = Version,
            UpdateReminderFirstShownUtc = FirstShownUtc,
            UpdateReminderShownUtc = LastShownUtc,
        };
    }
}

/// <summary>
/// When the panel suggests an update that waits: a tip at the update button, on day 1 (the first summon after an update
/// was found), on day 3, on day 7 and every seventh day after that, until the user updates or skips the version. This
/// class is the rule; showing the tip is the panel's job (<c>ClipboardFlyout.UpdateReminder.cs</c>, CLAUDE.md §2.30).
/// </summary>
/// <remarks>
/// <para>
/// <b>The owner's schedule</b> (2026-12-10): "We should suggest to update with dialog on day 1 / 1st time since update
/// available, then on day 3's first win+v then on day 7 and every 7 days on and on". Day 1 is the summon that shows the
/// first tip of a version; its days are calendar days in the user's time zone from there, so day 3 is two calendar days
/// later, whatever the hour, and the first summon of that day shows the tip. Then days 7, 14, 21, 28 and on.
/// </para>
/// <para>
/// <b>Missed days</b> (<see cref="IsDue"/>): a reminder day without a summon waits for the next summon, once. A user back
/// after a month sees one tip, not a pile of them, and the series goes on from its calendar: the next tip comes on the next
/// seventh day.
/// </para>
/// <para>
/// <b>"Later" waits for the next day of the list.</b> Showing the tip counts once it was on screen long enough to be read,
/// or at once when the user acts on it; opening the update dialog counts too (<see cref="Note"/>). The next tip then comes
/// on the series' next reminder day after the day it counted on.
/// </para>
/// <para>
/// <b>What ends a series.</b> "Update and restart" (the update replaces this copy), "Skip this version"
/// (<see cref="UpdateSnapshot.IsSkipped"/>: nothing more for that version). A newer version starts its own series at day 1.
/// </para>
/// <para>
/// <b>No switch of its own, on purpose.</b> The reminders follow what the user already decided (<see cref="IsWanted"/>):
/// </para>
/// <list type="bullet">
/// <item>
/// "Check for updates automatically" off (<see cref="UpdateSnapshot.AutomaticChecks"/>): never. Whoever told the app not to
/// look for updates by itself is not told about them by itself either (the owner: "if we disable check updates we never get
/// this"), and the same holds for copies that never check: a Chocolatey copy, a copy installed for every user, an isolated
/// test instance. The Microsoft Store edition has no update service at all.
/// </item>
/// <item>"Skip this version" (<see cref="UpdateSnapshot.IsSkipped"/>): nothing for that version; a newer one starts over.</item>
/// <item>An approved update that is on its way (<see cref="UpdateSnapshot.IsInstalling"/>): nothing left to suggest.</item>
/// <item>
/// A development build (<see cref="UpdateSnapshot.IsDevBuild"/>, since 2026-11-08): never. Its button is lit on purpose
/// whenever the release list is known — GitHub's latest release is always offered to it as the way back
/// (<see cref="UpdateCatalog"/>) — and whoever runs one publishes its builds themselves, so a tip would only nag.
/// </item>
/// </list>
/// <para>
/// <b>The clock.</b> A remembered time more than <see cref="ClockSlack"/> in the future cannot be right (the clock was
/// wrong when it was written, or the file was edited); believing it would silence the tips until then, possibly for years,
/// so such a record starts a new series instead (<see cref="StartsNewSeries"/>). A time only a little ahead (a clock set
/// back by minutes) is believed, so a correction right after a tip does not show it twice.
/// </para>
/// <para>Pure and clock-injected (time and time zone are parameters), so every rule here is unit-tested.</para>
/// </remarks>
public static class UpdateReminder
{
    /// <summary>The series' second reminder day: day 3, two calendar days after the first tip.</summary>
    public const int SecondReminderDay = 3;

    /// <summary>
    /// The length of a week in days: day 7 is the third reminder day, and every multiple of it after that is one more.
    /// </summary>
    public const int DaysPerWeek = 7;

    /// <summary>
    /// How far ahead of "now" a remembered time may lie before it is taken for a mistake (<see cref="StartsNewSeries"/>).
    /// A day is more than any time-zone or daylight-saving confusion and any clock correction, and less than the two days
    /// between day 1 and day 3.
    /// </summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromDays(1);

    /// <summary>
    /// Whether this state calls for reminders at all, whatever the calendar says: an update is offered that the user did
    /// not skip, nothing is being installed, this copy checks for updates by itself, and it is not a development build.
    /// </summary>
    /// <param name="snapshot">The update state, or <see langword="null"/> when the update system did not start.</param>
    /// <returns><see langword="true"/> when a tip may be shown once one is due.</returns>
    public static bool IsWanted(UpdateSnapshot? snapshot) =>
        snapshot is { AutomaticChecks: true, IsUpdateAvailable: true, IsSkipped: false, IsInstalling: false, IsDevBuild: false };

    /// <summary>
    /// Which day of a series a moment falls on: 1 on the calendar day of the series' first tip, 2 on the next calendar day,
    /// and so on, in <paramref name="zone"/>. Days are calendar days, not 24-hour spans: a tip shown at 23:50 makes the next
    /// morning day 2.
    /// </summary>
    /// <param name="first">When the series' first tip was shown.</param>
    /// <param name="when">The moment to place.</param>
    /// <param name="zone">The time zone whose calendar counts (the user's: <see cref="TimeZoneInfo.Local"/>).</param>
    /// <returns>The day number; 0 or less for a moment on a calendar day before <paramref name="first"/>'s.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public static int DayOf(DateTimeOffset first, DateTimeOffset when, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        // The local calendar dates of both moments. ConvertTime keeps the result inside DateTimeOffset's range, so even a
        // hand-edited year 1 or 9999 converts without throwing.
        var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(first, zone).DateTime);
        var whenDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(when, zone).DateTime);
        return whenDate.DayNumber - firstDate.DayNumber + 1;
    }

    /// <summary>
    /// The latest reminder day at or before <paramref name="day"/>: 1, 3, 7, 14, 21… A reminder is due when this day is
    /// later than the day the tip was last shown on (<see cref="IsDue"/>).
    /// </summary>
    /// <param name="day">A day of the series (<see cref="DayOf"/>).</param>
    /// <returns>The reminder day; 0 for a day before the series began.</returns>
    public static int ReminderDayAtOrBefore(int day) => day switch
    {
        < 1 => 0,
        < SecondReminderDay => 1,
        < DaysPerWeek => SecondReminderDay,
        _ => day - (day % DaysPerWeek),
    };

    /// <summary>The first reminder day after <paramref name="day"/>: what the log names as the next tip's day.</summary>
    /// <param name="day">A day of the series (<see cref="DayOf"/>), usually the one a tip was just shown on.</param>
    /// <returns>
    /// 1, 3, 7, 14, 21…; <see cref="int.MaxValue"/> past the last representable multiple of a week (a day no calendar
    /// reaches: <see cref="DateOnly"/> spans fewer than four million days).
    /// </returns>
    public static int NextReminderDay(int day) => day switch
    {
        < 1 => 1,
        < SecondReminderDay => SecondReminderDay,
        < DaysPerWeek => DaysPerWeek,

        // In 64 bits: the next multiple of a week after int.MaxValue - 6 does not fit an int.
        _ => (int)Math.Min(int.MaxValue, ((long)(day / DaysPerWeek) + 1) * DaysPerWeek),
    };

    /// <summary>
    /// Whether <paramref name="record"/> cannot be continued for what is offered now, so the next tip is day 1 of a new
    /// series: there was no series, it is about another version, or its times cannot be right (more than
    /// <see cref="ClockSlack"/> in the future).
    /// </summary>
    /// <param name="record">The reminders' state from the settings.</param>
    /// <param name="snapshot">The update state.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when the record starts over; also when nothing is offered (there is nothing to continue).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public static bool StartsNewSeries(UpdateReminderRecord record, UpdateSnapshot snapshot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Offer is not { } offer || record.Version is null || record.FirstShownUtc is not { } first)
        {
            return true;
        }

        // The version as the settings wrote it: SemanticVersion prints one canonical spelling, and the case of a pre-release
        // tag edited by hand is not worth a new series.
        if (!string.Equals(record.Version, offer.Release.Version.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // A time far ahead would keep the series' days from ever coming (class remarks).
        return first - now > ClockSlack || (record.LastShownUtc is { } last && last - now > ClockSlack);
    }

    /// <summary>
    /// The day of its series on which <paramref name="record"/>'s tip was last shown: at least 1 (a last time missing, or
    /// earlier than the first, counts as the first day).
    /// </summary>
    /// <param name="record">The reminders' state.</param>
    /// <param name="zone">The time zone whose calendar counts.</param>
    /// <returns>The day; 0 when the record holds no series (no first time).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public static int ShownDay(UpdateReminderRecord record, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return record.FirstShownUtc is { } first ? Math.Max(1, DayOf(first, record.LastShownUtc ?? first, zone)) : 0;
    }

    /// <summary>
    /// Whether the panel should show the tip now: the state calls for one (<see cref="IsWanted"/>), and either a new series
    /// starts (<see cref="StartsNewSeries"/>: day 1) or a reminder day of the series came after the day the tip was last
    /// shown on. A missed reminder day is therefore shown once, at the next summon, however many were missed.
    /// </summary>
    /// <param name="snapshot">The update state, or <see langword="null"/> when the update system did not start.</param>
    /// <param name="record">The reminders' state from the settings.</param>
    /// <param name="now">The current time.</param>
    /// <param name="zone">The time zone whose calendar counts (the user's: <see cref="TimeZoneInfo.Local"/>).</param>
    /// <returns><see langword="true"/> when the panel should show the tip.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public static bool IsDue(UpdateSnapshot? snapshot, UpdateReminderRecord record, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!IsWanted(snapshot) || snapshot is null)
        {
            return false;
        }

        if (StartsNewSeries(record, snapshot, now) || record.FirstShownUtc is not { } first)
        {
            return true;
        }

        // A clock set back since the last tip makes today earlier than that day: nothing is due until the calendar catches up.
        return ReminderDayAtOrBefore(DayOf(first, now, zone)) > ShownDay(record, zone);
    }

    /// <summary>
    /// The state after the user was told about the offered update now — the tip counted as shown, or the update dialog
    /// opened: day 1 of a new series when the record cannot be continued (<see cref="StartsNewSeries"/>), else the same
    /// series with a new last time.
    /// </summary>
    /// <remarks>
    /// The last time never moves back within <see cref="ClockSlack"/>: after a clock correction of minutes, noting again
    /// must not make the series believe its last tip came a day earlier, which would show the same reminder day twice.
    /// </remarks>
    /// <param name="record">The reminders' state from the settings.</param>
    /// <param name="snapshot">The update state; it must offer a version (callers ask <see cref="IsWanted"/> first).</param>
    /// <param name="now">The current time; kept in UTC.</param>
    /// <returns>The state to keep.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Nothing is offered.</exception>
    public static UpdateReminderRecord Note(UpdateReminderRecord record, UpdateSnapshot snapshot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var offer = snapshot.Offer ?? throw new ArgumentException("Nothing is offered.", nameof(snapshot));
        var utc = now.ToUniversalTime();
        if (StartsNewSeries(record, snapshot, now))
        {
            return new UpdateReminderRecord(offer.Release.Version.ToString(), utc, utc);
        }

        return record with { LastShownUtc = record.LastShownUtc is { } last && last > utc ? last : utc };
    }
}
