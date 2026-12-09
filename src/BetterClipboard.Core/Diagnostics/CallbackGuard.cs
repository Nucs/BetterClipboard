using System.Globalization;

namespace BetterClipboard.Core.Diagnostics;

/// <summary>
/// Catches what the app's code throws inside a callback that would otherwise end the process without a trace, logs it, and
/// lets the app run on: a callback queued on WinUI's dispatcher, a dispatcher timer's tick, an <c>AppWindow</c> event, the
/// panel backdrop's connection (CLAUDE.md §2.84). The App project's <c>UiCallbacks</c> runs every such callback through
/// <see cref="Shared"/>; this class has no WinUI types, so its rules are unit-tested.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a guard of its own.</b> Measured with BetterClipboard's own Windows App SDK packages (WinUI 2.3.9): an exception
/// that leaves a <c>DispatcherQueue.TryEnqueue</c> callback or a <c>DispatcherQueueTimer.Tick</c> handler ends the process
/// with 0xC000027B in <c>CoreMessagingXP.dll</c>, and one that leaves an <c>AppWindow.Changed</c> or
/// <c>AppWindow.Closing</c> handler ends it with a CLR fail-fast (0xE0464645). Neither raises
/// <c>Application.UnhandledException</c> or <c>AppDomain.UnhandledException</c>, so the app's log, which writes both, says
/// nothing; the Microsoft Store only counts a crash, without a stack. An exception in <c>SystemBackdrop.OnTargetConnected</c>
/// is reported to <c>Application.UnhandledException</c>, and the process ends anyway. XAML events, async void methods,
/// <c>CompositionTarget.Rendering</c> and <c>Window.Closed</c> were routed to <c>Application.UnhandledException</c> and
/// survived, which the app already logs. Probe: <c>tools/probes/callback_exception_lab</c>.
/// </para>
/// <para>
/// <b>What is logged.</b> The first <see cref="FullReportsPerSite"/> failures of one site (its method, file and line) are
/// written in full, the exception's stack included, at error level: they are what a bug report needs. After that a site
/// that keeps failing (a timer's tick, every 50 ms) writes one line every <see cref="SummaryEvery"/> failures, with the
/// count and the exception's type only, so a loop of failures cannot fill the disk. Sites are counted separately: a
/// failure here does not silence the first report of another one. Content-free like every log line: what the app's code
/// put in an exception's message is never clipboard content (CLAUDE.md §4).
/// </para>
/// <para>
/// <b>Running on is the right answer</b> for the app's own callbacks: the history is in SQLite, whose transactions an
/// exception cannot leave half-written, and the UI's state is what one callback left, which the next summon resets
/// (CLAUDE.md §2.27). XAML's own events have been handled this way since the first version (<c>App.OnUnhandledException</c>
/// marks them handled); this extends the same policy to the callbacks WinUI does not route there.
/// </para>
/// <para>
/// Thread-safe: a callback may fail on any thread, and the counts are kept under a lock. The log writer must not throw; one
/// that does is ignored, so reporting a failure can never become one.
/// </para>
/// </remarks>
public sealed class CallbackGuard
{
    /// <summary>How many failures of one site are logged in full, with the exception and its stack.</summary>
    public const int FullReportsPerSite = 3;

    /// <summary>After the full reports, one line for every this many failures of the same site.</summary>
    public const int SummaryEvery = 100;

    /// <summary>The process's guard, writing to the app's log at error level.</summary>
    public static CallbackGuard Shared { get; } = new((message, exception) => AppLog.Error(message, exception));

    /// <summary>Writes one report: the message, and the exception when the report carries it.</summary>
    private readonly Action<string, Exception?> log;

    /// <summary>Failures counted per site (<see cref="Site"/>'s text), for the reports' throttle.</summary>
    private readonly Dictionary<string, int> failures = new(StringComparer.Ordinal);

    /// <summary>Guards <see cref="failures"/> against callbacks that fail on several threads at once.</summary>
    private readonly Lock gate = new();

    /// <summary>Creates a guard that reports through a writer of its own (tests; the app uses <see cref="Shared"/>).</summary>
    /// <param name="log">Writes one report: its message, and the exception for a full report (<see langword="null"/> for a
    /// summary line). Called outside the guard's lock; anything it throws is ignored.</param>
    /// <exception cref="ArgumentNullException"><paramref name="log"/> is <see langword="null"/>.</exception>
    public CallbackGuard(Action<string, Exception?> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        this.log = log;
    }

    /// <summary>
    /// Runs one callback's work; an exception it throws is reported (<see cref="Report"/>) and goes no further.
    /// </summary>
    /// <param name="work">The callback's work.</param>
    /// <param name="member">The method that set the callback up (<c>CallerMemberName</c>), for the report.</param>
    /// <param name="file">Its source file (<c>CallerFilePath</c>); only the file's name is reported.</param>
    /// <param name="line">Its line (<c>CallerLineNumber</c>).</param>
    /// <returns><see langword="true"/> when the work finished; <see langword="false"/> when it threw and was reported.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// An async void <paramref name="work"/> returns at its first await, and what it throws later goes to its
    /// synchronization context, not here: WinUI routes that to <c>Application.UnhandledException</c>, which the app logs
    /// (class remarks). Nothing is lost by running one through this method; nothing is caught after its first await either.
    /// </remarks>
    public bool Run(Action work, string member, string file, int line)
    {
        ArgumentNullException.ThrowIfNull(work);
        try
        {
            work();
            return true;
        }
        catch (Exception exception)
        {
            // Every exception, on purpose: the alternative is the end of the process (class remarks). What cannot be
            // caught at all (a stack overflow, an access violation) ends it either way.
            Report(exception, member, file, line);
            return false;
        }
    }

    /// <summary>
    /// Counts one failure of a site and writes its report when the throttle allows: the first
    /// <see cref="FullReportsPerSite"/> in full, then every <see cref="SummaryEvery"/>th as one line (class remarks).
    /// </summary>
    /// <param name="exception">What the callback threw.</param>
    /// <param name="member">The method that set the callback up, for the report.</param>
    /// <param name="file">Its source file; only the file's name is reported.</param>
    /// <param name="line">Its line.</param>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public void Report(Exception exception, string member, string file, int line)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string site = Site(member, file, line);
        int count;
        lock (gate)
        {
            failures.TryGetValue(site, out count);
            // Saturates instead of wrapping: a timer that fails every 50 ms for years must not start the full reports again.
            count = count == int.MaxValue ? count : count + 1;
            failures[site] = count;
        }

        string? message = Describe(site, count, exception);
        if (message is null)
        {
            return;
        }

        try
        {
            log(message, count <= FullReportsPerSite ? exception : null);
        }
        catch
        {
            // The writer's own failure must not become a second one: the report is dropped, the callback stays caught.
        }
    }

    /// <summary>How many failures of a site this guard has counted (tests, and nothing else reads it).</summary>
    /// <param name="member">The method that set the callback up.</param>
    /// <param name="file">Its source file.</param>
    /// <param name="line">Its line.</param>
    /// <returns>The count; 0 for a site that never failed.</returns>
    public int FailuresAt(string member, string file, int line)
    {
        string site = Site(member, file, line);
        lock (gate)
        {
            return failures.TryGetValue(site, out int count) ? count : 0;
        }
    }

    /// <summary>
    /// A site's name for the log: the method, then the source file's name and line, e.g. <c>StartCore (AppController.cs:410)</c>.
    /// The folder is left out (a build machine's path says nothing to a reader); a blank part is left out with its brackets.
    /// </summary>
    /// <param name="member">The method that set the callback up.</param>
    /// <param name="file">Its source file, full or relative, with either kind of separator.</param>
    /// <param name="line">Its line; 0 or less is left out.</param>
    /// <returns>The site's name, never empty.</returns>
    public static string Site(string? member, string? file, int line)
    {
        string name = string.IsNullOrWhiteSpace(member) ? "a callback" : member.Trim();
        // GetFileName splits at both '\' and '/' on Windows; deterministic builds write paths as "/_/src/...".
        string fileName = string.IsNullOrWhiteSpace(file) ? "" : Path.GetFileName(file.Replace('\\', '/').TrimEnd('/'));
        if (fileName.Length == 0)
        {
            return name;
        }

        return line > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{name} ({fileName}:{line})")
            : $"{name} ({fileName})";
    }

    /// <summary>
    /// The report of a site's <paramref name="count"/>th failure, or <see langword="null"/> when the throttle writes none:
    /// a full report for the first <see cref="FullReportsPerSite"/> (the last of them says what follows), then a count line
    /// for every <see cref="SummaryEvery"/>th. English, as every log line (CLAUDE.md §2.37).
    /// </summary>
    /// <param name="site">The site's name (<see cref="Site"/>).</param>
    /// <param name="count">Which failure of the site this is, from 1.</param>
    /// <param name="exception">What the callback threw; a summary line names only its type.</param>
    /// <returns>The line to log, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="site"/> or <paramref name="exception"/> is
    /// <see langword="null"/>.</exception>
    public static string? Describe(string site, int count, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(exception);
        if (count <= 0)
        {
            return null;
        }

        if (count <= FullReportsPerSite)
        {
            string first = count == 1
                ? $"A callback failed in {site}; BetterClipboard caught it and keeps running (WinUI would have ended the app there without a word)."
                : string.Create(CultureInfo.InvariantCulture, $"A callback failed again in {site} ({count} times); BetterClipboard caught it and keeps running.");
            return count == FullReportsPerSite
                ? string.Create(CultureInfo.InvariantCulture, $"{first} Further failures there are logged once every {SummaryEvery} times.")
                : first;
        }

        return count % SummaryEvery == 0
            ? string.Create(CultureInfo.InvariantCulture, $"A callback in {site} has failed {count:N0} times; BetterClipboard keeps running. The last one: {exception.GetType().FullName}.")
            : null;
    }
}
