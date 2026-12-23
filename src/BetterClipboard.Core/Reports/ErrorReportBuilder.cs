using System.Globalization;
using System.Text;
using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.Reports;

/// <summary>
/// Makes a report (<see cref="ErrorReport"/>, CLAUDE.md §2.86) out of each of the three things that can end BetterClipboard
/// against its will: a .NET exception nobody caught (the app writes it as it goes down), a freeze (the crash watcher writes it
/// with where the UI thread stood), and a native fault that ended the process before .NET could say anything (the crash
/// watcher writes it from the exit code). Pure: no file, clock or network.
/// </summary>
/// <remarks>
/// The words a report carries (its message for a freeze or a native fault) are English on purpose, like the log (CLAUDE.md §4,
/// "Logs and bclip stay English"): they are read by the developer in a GitHub issue, not by the user, and a translated text
/// would split one failure into one issue per language. The one exception is never sent: <see cref="Example"/>.
/// </remarks>
public static class ErrorReportBuilder
{
    /// <summary>How many inner exceptions a report follows (an <see cref="AggregateException"/> may hold hundreds).</summary>
    public const int MaxInnerExceptions = 4;

    /// <summary>The names of the native faults that end a Windows process, for a report's type (see <see cref="ExitCodeName"/>).</summary>
    private static readonly Dictionary<uint, (string Name, string Words)> KnownCodes = new()
    {
        [0xC0000005] = ("STATUS_ACCESS_VIOLATION", "an access violation"),
        [0xC000027B] = ("STATUS_STOWED_EXCEPTION", "a fail-fast of WinUI: an error inside a XAML callback"),
        [0xC00000FD] = ("STATUS_STACK_OVERFLOW", "a stack overflow"),
        [0xC0000409] = ("STATUS_STACK_BUFFER_OVERRUN", "a fail-fast: Environment.FailFast, or a broken stack cookie"),
        [0xC0000602] = ("STATUS_FAIL_FAST_EXCEPTION", "a fail-fast exception"),
        [0xC0000374] = ("STATUS_HEAP_CORRUPTION", "a corrupted heap"),
        [0xC000001D] = ("STATUS_ILLEGAL_INSTRUCTION", "an illegal instruction"),
        [0xC0000017] = ("STATUS_NO_MEMORY", "no memory left"),
        [0xC000009A] = ("STATUS_INSUFFICIENT_RESOURCES", "insufficient system resources"),
        [0xC0000135] = ("STATUS_DLL_NOT_FOUND", "a missing DLL"),
        [0xC0000142] = ("STATUS_DLL_INIT_FAILED", "a DLL that failed to start"),
        [0x80000003] = ("STATUS_BREAKPOINT", "a breakpoint"),
        [0xE0434352] = ("CLR_EXCEPTION", "a .NET exception that its handler did not report"),
        [0xE0464645] = ("CLR_FAILFAST", "a fail-fast of .NET: an error inside a Windows callback"),
    };

    /// <summary>
    /// A report of a .NET exception nobody caught (the app's <c>AppDomain.UnhandledException</c>, just before the process
    /// ends): the exception's type, its message, and its stack followed by its inner exceptions'.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <param name="stamp">The copy that failed.</param>
    /// <param name="occurred">When (UTC).</param>
    /// <returns>The report.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> or <paramref name="stamp"/> is <see langword="null"/>.</exception>
    public static ErrorReport FromException(Exception exception, ErrorReportStamp stamp, DateTimeOffset occurred)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(stamp);
        return new ErrorReport(
            ErrorReportKind.Crash,
            occurred.ToUniversalTime(),
            stamp,
            TypeNameOf(exception.GetType()),
            ErrorReport.Cut(exception.Message ?? string.Empty, ErrorReport.MaxMessage),
            ErrorReport.Cut(StackOf(exception), ErrorReport.MaxStack));
    }

    /// <summary>
    /// A report of a freeze (the crash watcher, once it ended the app): how long it went without answering, and where its UI
    /// thread stood when it was read.
    /// </summary>
    /// <param name="stack">The UI thread's stack (<c>FrozenStackReader</c>); <see langword="null"/> or empty when it could not be read.</param>
    /// <param name="problem">Why the stack could not be read (English, from the reader); <see langword="null"/> when unknown or when there is a stack.</param>
    /// <param name="frozenFor">How long the app had gone without a heartbeat.</param>
    /// <param name="stamp">The copy that failed.</param>
    /// <param name="occurred">When the watcher ended it (UTC).</param>
    /// <returns>The report, with an empty type (a freeze has no error of its own).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stamp"/> is <see langword="null"/>.</exception>
    public static ErrorReport FromFreeze(string? stack, string? problem, TimeSpan frozenFor, ErrorReportStamp stamp, DateTimeOffset occurred)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        bool hasStack = !string.IsNullOrWhiteSpace(stack);

        // The reader's reason goes into the message: a freeze report without a stack is only worth something to the developer
        // when it says why (an elevated app, a runtime from another installation), which tells whether to fix the reader.
        string unread = string.IsNullOrWhiteSpace(problem)
            ? " Where its UI thread stood could not be read."
            : $" Where its UI thread stood could not be read: {problem.Trim().TrimEnd('.')}.";
        string message = string.Create(CultureInfo.InvariantCulture,
            $"BetterClipboard stopped responding for {Math.Max(0, frozenFor.TotalSeconds):0} s, and its crash watcher ended it.")
            + (hasStack ? " The stack is its UI thread's at that moment." : unread);
        return new ErrorReport(ErrorReportKind.Freeze, occurred.ToUniversalTime(), stamp, string.Empty, message, hasStack ? ErrorReport.Cut(stack!, ErrorReport.MaxStack) : string.Empty);
    }

    /// <summary>
    /// A report of a native fault that ended the app before .NET could report it (a WinUI fail-fast, an access violation, a
    /// stack overflow): only the exit code tells what happened, so it is the report's type.
    /// </summary>
    /// <param name="exitCode">The process's exit code (from 0x80000000 up: a crash, <c>CrashWatch.Classify</c>).</param>
    /// <param name="stamp">The copy that failed.</param>
    /// <param name="occurred">When the watcher saw the end (UTC).</param>
    /// <returns>The report, with no stack.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stamp"/> is <see langword="null"/>.</exception>
    public static ErrorReport FromExitCode(uint exitCode, ErrorReportStamp stamp, DateTimeOffset occurred)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        string words = KnownCodes.TryGetValue(exitCode, out var known) ? known.Words : "a native fault";
        string message = string.Create(CultureInfo.InvariantCulture,
            $"BetterClipboard ended with exit code 0x{exitCode:X8} ({words}) before .NET could report an error; its crash watcher saw the end.");
        return new ErrorReport(ErrorReportKind.Crash, occurred.ToUniversalTime(), stamp, ExitCodeName(exitCode), message, string.Empty);
    }

    /// <summary>
    /// The example the question about error reports shows while no failure happened yet: this copy's real values and a made-up
    /// error, so the user sees what a report would hold before agreeing to any.
    /// </summary>
    /// <remarks>
    /// Its message speaks to the user, not to the developer, and the example is never sent: it is the one report text in the
    /// interface language. A person who reads no English could otherwise take the made-up error for a real one.
    /// </remarks>
    /// <param name="stamp">This copy.</param>
    /// <param name="now">The time now; the example's failure is the start of this second, since a report has no fractions.</param>
    /// <returns>The example.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stamp"/> is <see langword="null"/>.</exception>
    public static ErrorReport Example(ErrorReportStamp stamp, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        var utc = now.ToUniversalTime();
        return new ErrorReport(
            ErrorReportKind.Crash,
            utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerSecond)),
            stamp,
            "System.InvalidOperationException",
            UiText.Translate("This is an example. A real report has the error's own message here."),
            "   at BetterClipboard.Example.Run()");
    }

    /// <summary>
    /// The name a report gives a native fault: the Windows status's name for the codes BetterClipboard has met
    /// (<c>STATUS_STOWED_EXCEPTION</c> for 0xC000027B), <c>NTSTATUS_0xC0000135</c>-like for every other.
    /// </summary>
    /// <param name="exitCode">The exit code.</param>
    /// <returns>A name the Worker accepts as a type (letters, digits and underscores).</returns>
    public static string ExitCodeName(uint exitCode) =>
        KnownCodes.TryGetValue(exitCode, out var known) ? known.Name : string.Create(CultureInfo.InvariantCulture, $"NTSTATUS_0x{exitCode:X8}");

    /// <summary>
    /// A type's name as a report gives it: the full name (<c>System.IO.IOException</c>, a nested type with <c>+</c>), or for
    /// a generic or otherwise unusual type its namespace and simple name (<c>System.Collections.Generic.KeyNotFoundException</c>,
    /// <c>MyApp.Box`1</c>). A generic instance's full name carries assembly names with <c>=</c>, which the Worker refuses.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The name, never empty (<c>System.Exception</c> when nothing usable is known).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    public static string TypeNameOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.FullName is { } full && IsTypeName(full))
        {
            return full;
        }

        string simple = string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Namespace}.{type.Name}";
        return IsTypeName(simple) ? simple : "System.Exception";
    }

    /// <summary>
    /// An exception's stack as a report keeps it: its own frames, then each inner exception's (at most
    /// <see cref="MaxInnerExceptions"/>), each under a line naming its type and message. The first frames stay the outer
    /// exception's, which is what the Worker and the GitHub issue name the error by.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The lines, with <c>\n</c> ends; empty when no exception in the chain was ever thrown.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static string StackOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var text = new StringBuilder();
        AppendLines(text, exception.StackTrace);

        // Breadth first over the chain: an AggregateException's own list, then each one's inner exception, so a task that
        // failed for a reason deep inside still shows that reason.
        var queue = new Queue<Exception>(Inner(exception));
        int followed = 0;
        while (queue.Count > 0 && followed < MaxInnerExceptions)
        {
            var inner = queue.Dequeue();
            followed++;
            text.Append("   --- Caused by: ").Append(TypeNameOf(inner.GetType())).Append(": ")
                .Append((inner.Message ?? string.Empty).ReplaceLineEndings(" ")).Append(" ---\n");
            AppendLines(text, inner.StackTrace);
            foreach (var next in Inner(inner))
            {
                queue.Enqueue(next);
            }
        }

        return text.ToString().TrimEnd('\n');
    }

    /// <summary>The exceptions an exception wraps: an <see cref="AggregateException"/>'s list, or the one inner exception.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>Its inner exceptions (none for a plain one).</returns>
    private static IEnumerable<Exception> Inner(Exception exception) => exception switch
    {
        AggregateException aggregate => aggregate.InnerExceptions,
        { InnerException: { } inner } => [inner],
        _ => [],
    };

    /// <summary>Appends a stack trace's lines, each ended by <c>\n</c>, whatever line ends it came with.</summary>
    /// <param name="text">Where to append.</param>
    /// <param name="stack">The stack trace; <see langword="null"/> for an exception that was never thrown.</param>
    private static void AppendLines(StringBuilder text, string? stack)
    {
        if (string.IsNullOrEmpty(stack))
        {
            return;
        }

        foreach (var line in stack.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.Length > 0)
            {
                text.Append(line).Append('\n');
            }
        }
    }

    /// <summary>Whether a name is one the Worker takes as a type (its pattern: a letter or underscore, then up to 299 of the allowed signs).</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when the Worker would take it.</returns>
    internal static bool IsTypeName(string name)
    {
        if (name.Length is 0 or > 300 || !(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        foreach (char c in name)
        {
            // \w in the Worker's JavaScript pattern is [A-Za-z0-9_]: ASCII only, so a non-ASCII letter is refused there too.
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '`' or '+' or '<' or '>' or '[' or ']' or ',' or ' '))
            {
                return false;
            }
        }

        return true;
    }
}
