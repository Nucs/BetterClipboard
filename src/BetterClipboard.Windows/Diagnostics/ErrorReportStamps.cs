using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Reports;
using BetterClipboard.Windows.Packaging;
using Microsoft.Win32;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// The facts of this copy that every error report carries (<see cref="ErrorReportStamp"/>, CLAUDE.md §2.86): its version,
/// the Store package's version, Windows' version with its update revision, and the architecture. The edition comes from the
/// caller: the app works it out (an install kind needs the app's folder and the installer's record), and the crash watcher is
/// told it on its command line, since it opens nothing of the app's.
/// </summary>
public static class ErrorReportStamps
{
    /// <summary>Where Windows keeps its build and update revision.</summary>
    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>The stamp of the copy this process runs (the app and its crash watcher are the same program).</summary>
    /// <param name="edition">How the copy was installed (<see cref="ErrorReportStamp.Editions"/>).</param>
    /// <returns>The stamp.</returns>
    /// <exception cref="ArgumentException"><paramref name="edition"/> is not one of <see cref="ErrorReportStamp.Editions"/>.</exception>
    public static ErrorReportStamp ForThisCopy(string edition)
    {
        if (!ErrorReportStamp.IsEdition(edition))
        {
            throw new ArgumentException($"'{edition}' is not an edition an error report can name.", nameof(edition));
        }

        return new ErrorReportStamp(AppVersion(), PackageVersion(), edition, WindowsVersion(), Architecture());
    }

    /// <summary>
    /// The app's version as its informational version says, without the commit after <c>+</c> (<c>0.2.16</c>,
    /// <c>0.2.16-dev.3</c>): every assembly of the app carries the same one.
    /// </summary>
    /// <returns>The version; <c>0.0.0</c> when the build has none.</returns>
    public static string AppVersion() =>
        typeof(ErrorReportStamp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>The Microsoft Store package's version, read from the package's full name (<c>Name_1.2.16.0_x64__publisher</c>).</summary>
    /// <returns>The four-part version, or <see langword="null"/> for a copy that is not packaged.</returns>
    public static string? PackageVersion()
    {
        var parts = PackageIdentity.FullName?.Split('_');
        return parts is { Length: >= 2 } && Version.TryParse(parts[1], out var version) && version.Revision >= 0
            ? version.ToString(4)
            : null;
    }

    /// <summary>
    /// Windows' version with its update revision (<c>10.0.26200.7462</c>): the build alone does not tell a month's update from
    /// another's, and a failure that started with one is told by it.
    /// </summary>
    /// <returns>The version; without the revision when the registry does not say it.</returns>
    public static string WindowsVersion()
    {
        var os = Environment.OSVersion.Version;
        string build = string.Create(CultureInfo.InvariantCulture, $"{os.Major}.{os.Minor}.{os.Build}");
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(CurrentVersionKey);
            return key?.GetValue("UBR") is int revision && revision >= 0
                ? string.Create(CultureInfo.InvariantCulture, $"{build}.{revision}")
                : build;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return build;
        }
    }

    /// <summary>The process's architecture as a report names it.</summary>
    /// <returns><c>x64</c>, <c>arm64</c> or <c>x86</c>.</returns>
    public static string Architecture() => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        _ => "x64",
    };
}
