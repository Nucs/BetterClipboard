using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// The patience of somebody whose texts the history cannot take right now (a full drive, a repair, a file another program
/// holds): the history is left alone for a while, longer each time, and asked again for as long as it takes.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it is for.</b> A failure to store says nothing about the text, and nothing tells when the drive has room again. So
/// whoever stores keeps what was refused, or knows how to read it again, and this says when to try. The log has one line when
/// that begins and one when it is over, however often it was tried in between.
/// </para>
/// <para>
/// <b>Not for several threads at once:</b> it belongs to the one that stores (Notepad++'s tabs, the prompts of an agent). The
/// screenshots, which come from many threads, have a rest of their own (<see cref="ScreenshotIntake"/>).
/// </para>
/// </remarks>
internal sealed class HistoryRest
{
    private readonly string what;
    private readonly TimeProvider time;

    /// <summary>When the first of these refusals came (<see cref="TimeProvider.GetTimestamp"/>, which no change of the clock moves); <see langword="null"/> for none.</summary>
    private long? since;

    /// <summary>Until when the history is left alone.</summary>
    private long until;

    /// <summary>Creates it; nothing was refused yet.</summary>
    /// <param name="what">What is stored, as the log's line begins ("Notepad++'s tabs"): in the plural, without content.</param>
    /// <param name="time">The clock.</param>
    public HistoryRest(string what, TimeProvider time)
    {
        this.what = what;
        this.time = time;
    }

    /// <summary>Whether something was refused and has to come again.</summary>
    public bool IsOwed => since is not null;

    /// <summary>How long the history is left alone yet; zero when it may be asked.</summary>
    public TimeSpan Left
    {
        get
        {
            long now = time.GetTimestamp();
            return since is null || now >= until ? TimeSpan.Zero : time.GetElapsedTime(now, until);
        }
    }

    /// <summary>The history could not store: it is left alone for an eighth of the time since that began (<see cref="SettledPaths.PauseAfter"/>).</summary>
    /// <param name="why">Why, for the log: an exception's type or a few words, never a name or a text.</param>
    public void Refused(string why)
    {
        long now = time.GetTimestamp();
        if (since is null)
        {
            since = now;
            AppLog.Warn($"{what} could not be stored ({why}); they are tried again until they can be.");
        }

        until = now + (long)(SettledPaths.PauseAfter(time.GetElapsedTime(since.Value, now)).TotalSeconds * time.TimestampFrequency);
    }

    /// <summary>The history stores again, as something else has just shown: what is owed may come at once.</summary>
    public void End() => until = 0;

    /// <summary>Everything that was owed is stored.</summary>
    public void Settled()
    {
        if (since is not null)
        {
            since = null;
            AppLog.Info($"{what} that could not be stored are in now.");
        }
    }
}
