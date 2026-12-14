using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Reports;

namespace BetterClipboard.App;

/// <summary>
/// Writes the error report of a .NET exception that ends the app (CLAUDE.md §2.86), from <c>App</c>'s
/// <c>AppDomain.UnhandledException</c> handler, on the crashing thread, just before the process ends. The app's next start
/// (started again by the crash watcher, or by the user) offers or sends it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Set up ahead of time.</b> A crashing process should do as little as it can: the folder and the copy's stamp are given
/// by <see cref="Configure"/> at the start, and again whenever the answer changes, so the handler only builds one report and
/// writes one small file. Until it is configured, or while the user turned reports off, it writes nothing.
/// </para>
/// <para>
/// Only failures that end the process come here: an exception in a XAML callback is logged and the app goes on
/// (<c>Application.UnhandledException</c>, CLAUDE.md §2.84), and the Microsoft Store does not count it as a failure either.
/// </para>
/// </remarks>
internal static class ErrorReportCapture
{
    /// <summary>Where a report goes and which copy it names; <see langword="null"/> while nothing is kept.</summary>
    private static volatile Target? target;

    /// <summary>
    /// Sets where reports of a crash are kept (UI thread, at the start and when the answer changes): <see langword="null"/>
    /// keeps none (reports off, or a copy that sends none).
    /// </summary>
    /// <param name="folder">The reports' folder, or <see langword="null"/> to keep none.</param>
    /// <param name="stamp">The copy's stamp; ignored without a folder.</param>
    public static void Configure(ErrorReportFolder? folder, ErrorReportStamp? stamp) =>
        target = folder is not null && stamp is not null ? new Target(folder, stamp) : null;

    /// <summary>
    /// Writes the report of an exception that ends the app (see the class remarks). Never throws: the process is going down
    /// anyway, and a second exception here would only hide the first one's log line.
    /// </summary>
    /// <param name="exception">The exception, or <see langword="null"/> when .NET handed over something that is not one.</param>
    public static void SaveUnhandled(Exception? exception)
    {
        if (exception is null || target is not { } where)
        {
            return;
        }

        try
        {
            var report = ErrorReportBuilder.FromException(exception, where.Stamp, DateTimeOffset.UtcNow);
            where.Folder.Save(report, Environment.ProcessId);
        }
        catch (Exception ex)
        {
            // Anything at all: an out-of-memory crash may fail again here, and nothing may leave this handler.
            AppLog.Warn($"The error report of the crash could not be kept ({ex.GetType().Name}).");
        }
    }

    /// <summary>Where a report goes and which copy it names.</summary>
    /// <param name="Folder">The reports' folder.</param>
    /// <param name="Stamp">The copy's stamp.</param>
    private sealed record Target(ErrorReportFolder Folder, ErrorReportStamp Stamp);
}
