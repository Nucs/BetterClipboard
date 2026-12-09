using System.Diagnostics;
using System.Globalization;

namespace BetterClipboard.Core.Diagnostics;

/// <summary>
/// Minimal process-wide file logger (daily files, 14-day retention) plus debugger output.
/// </summary>
/// <remarks>
/// <para>
/// <b>Privacy rule:</b> never log clipboard <i>content</i> — only sizes, format names, app names and
/// errors. Logs are the first thing users paste into bug reports.
/// </para>
/// <para>
/// Before <see cref="Initialize"/> (or when the log directory is unwritable) messages go only to the
/// debugger, so logging can never crash or block startup. Writes are serialized with a lock and flushed
/// per line; the volume is tiny (a few lines per copy at most).
/// </para>
/// </remarks>
public static class AppLog
{
    private static readonly Lock Gate = new();
    private static string? directory;
    private static StreamWriter? writer;
    private static DateOnly writerDate;

    /// <summary>
    /// Starts writing log files into <paramref name="logDirectory"/> and deletes files older than 14 days.
    /// </summary>
    /// <param name="logDirectory">Directory for <c>betterclipboard-yyyyMMdd.log</c> files (created if missing).</param>
    public static void Initialize(string logDirectory)
    {
        lock (Gate)
        {
            directory = logDirectory;
            try
            {
                Directory.CreateDirectory(logDirectory);
                foreach (var old in Directory.EnumerateFiles(logDirectory, "betterclipboard-*.log"))
                {
                    if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-14))
                    {
                        File.Delete(old);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"[BetterClipboard] log init failed: {ex.Message}");
            }
        }
    }

    /// <summary>Logs an informational message.</summary>
    /// <param name="message">Content-free message text.</param>
    public static void Info(string message) => Write("INF", message, null);

    /// <summary>Logs a recoverable problem.</summary>
    /// <param name="message">Content-free message text.</param>
    public static void Warn(string message) => Write("WRN", message, null);

    /// <summary>Logs a failure, with the exception's type, message and stack.</summary>
    /// <param name="message">Content-free message text.</param>
    /// <param name="exception">The exception, if any.</param>
    public static void Error(string message, Exception? exception = null) => Write("ERR", message, exception);

    /// <summary>Closes the current log file (call on exit so the last lines are flushed).</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    /// <summary>
    /// Appends one line to the day's log in <paramref name="logDirectory"/> from a process that is not the app, opening and
    /// closing the file for that line alone: crash recovery's watcher (CLAUDE.md §2.85), which writes only while no
    /// BetterClipboard process runs.
    /// </summary>
    /// <param name="logDirectory">The app's log folder (created if missing).</param>
    /// <param name="level">Three-letter level tag (<c>INF</c>, <c>WRN</c>).</param>
    /// <param name="message">Content-free message text.</param>
    /// <remarks>
    /// <para>
    /// <b>Why not <see cref="Info"/>.</b> This class keeps its file open with its own position, so two processes that both
    /// keep it open write over each other's lines (CLAUDE.md §6). A file opened for one line starts at the file's true end,
    /// and a BetterClipboard started afterwards opens its own writer after that line. So the watcher never calls
    /// <see cref="Initialize"/>: lines of shared code (the tray icon's) go nowhere in its process.
    /// </para>
    /// <para>Never throws: an I/O failure drops the line, as every log write does.</para>
    /// </remarks>
    public static void AppendFromOtherProcess(string logDirectory, string level, string message)
    {
        var line = FormatLine(level, message);
        Debug.WriteLine(line);
        try
        {
            Directory.CreateDirectory(logDirectory);
            var path = Path.Combine(logDirectory, $"betterclipboard-{DateOnly.FromDateTime(DateTime.UtcNow):yyyyMMdd}.log");

            // FileMode.Append positions at the end as the file is now; ReadWrite sharing as the app's own writer asks, so a
            // log viewer or the app's writer never blocks it.
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var lineWriter = new StreamWriter(stream);
            lineWriter.WriteLine(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Debug.WriteLine($"[BetterClipboard] log write failed: {ex.Message}");
        }
    }

    /// <summary>One log line: UTC time, level, managed thread id and the message, as every line of the log is written.</summary>
    /// <param name="level">Three-letter level tag.</param>
    /// <param name="message">Message text.</param>
    /// <returns>The line, without a line break.</returns>
    private static string FormatLine(string level, string message) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{level}] [{Environment.CurrentManagedThreadId,3}] {message}");

    /// <summary>Formats and writes one line; swallows I/O failures by design.</summary>
    /// <param name="level">Three-letter level tag.</param>
    /// <param name="message">Message text.</param>
    /// <param name="exception">Optional exception.</param>
    private static void Write(string level, string message, Exception? exception)
    {
        var line = FormatLine(level, message);
        if (exception is not null)
        {
            line += Environment.NewLine + "    " + exception.ToString().Replace(Environment.NewLine, Environment.NewLine + "    ", StringComparison.Ordinal);
        }

        Debug.WriteLine(line);
        lock (Gate)
        {
            if (directory is null)
            {
                return;
            }

            try
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                if (writer is null || writerDate != today)
                {
                    writer?.Dispose();
                    var path = Path.Combine(directory, $"betterclipboard-{today:yyyyMMdd}.log");
                    // FileShare.ReadWrite so users can tail the log while the app runs.
                    writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                    writerDate = today;
                }

                writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging must never take the app down; drop the line and retry the file next time.
                writer = null;
                Debug.WriteLine($"[BetterClipboard] log write failed: {ex.Message}");
            }
        }
    }
}
