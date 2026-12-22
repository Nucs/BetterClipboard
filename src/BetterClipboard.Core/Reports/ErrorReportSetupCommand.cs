using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Startup;

namespace BetterClipboard.Core.Reports;

/// <summary>
/// <c>BetterClipboard.exe --set-error-reports off|ask|automatic</c>: answers the error-report question
/// (<see cref="AppSettings.ErrorReports"/>, CLAUDE.md §2.86) through the app's own settings store, before the app ever asks —
/// the installer's way to install with reports off (<c>install.ps1 -NoErrorReports</c>), so the question never shows.
/// </summary>
/// <remarks>
/// <para>
/// Headless, like <c>--set-update-check</c> (<see cref="Updates.UpdateSetupCommand"/>): the app's entry point runs it before
/// the single-instance lock and before any XAML, and the process ends with the command's exit code. Output is one line
/// <c>error-reports: off</c> (or <c>ask</c>, <c>automatic</c>) on success, a line starting with <c>error:</c> otherwise.
/// </para>
/// <para>
/// <c>ask</c> and <c>automatic</c> are the person installing's answer for the PC's user (SignPath's sentence allows a
/// transfer "requested by the person installing"): an administrator who rolls BetterClipboard out may want reports.
/// </para>
/// <para>
/// Saving refuses while that data folder's BetterClipboard runs (it holds the settings in memory and would overwrite the file
/// with its next change). Footgun: versions from before this command start normally on the unknown argument, so the installer
/// runs it only for a release that has it.
/// </para>
/// </remarks>
public static class ErrorReportSetupCommand
{
    /// <summary>The switch that selects this command; it must be the first argument.</summary>
    public const string Switch = "--set-error-reports";

    /// <summary>Exit code: the answer was saved.</summary>
    public const int ExitOk = 0;

    /// <summary>Exit code: the argument after the switch is not <c>off</c>, <c>ask</c> or <c>automatic</c>.</summary>
    public const int ExitInvalid = 2;

    /// <summary>Exit code: BetterClipboard runs with this data folder, so nothing was saved.</summary>
    public const int ExitAppRunning = 3;

    /// <summary>Exit code: the settings file could not be written, or could not be read first.</summary>
    public const int ExitSaveFailed = 4;

    /// <summary>Whether <paramref name="args"/> start this command.</summary>
    /// <param name="args">The process's arguments.</param>
    /// <returns><see langword="true"/> when the first argument is <see cref="Switch"/> (any case).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="args"/> is <see langword="null"/>.</exception>
    public static bool Matches(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count > 0 && string.Equals(args[0], Switch, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Runs the command.</summary>
    /// <param name="args">The process's arguments: <see cref="Switch"/>, then <c>off</c>, <c>ask</c> or <c>automatic</c> (any case).</param>
    /// <param name="output">Where the answer or the <c>error:</c> line goes.</param>
    /// <param name="settingsPath">The data folder's <c>settings.json</c>.</param>
    /// <param name="isAppRunning">Whether BetterClipboard runs with that data folder (asked only before saving).</param>
    /// <param name="heldFileWait">
    /// How long to wait for a settings file another program holds; <see langword="null"/> for <see cref="HeldFile.CommandWait"/>.
    /// Still held then, nothing is saved: the defaults would replace settings nobody has read (CLAUDE.md §2.88).
    /// </param>
    /// <returns><see cref="ExitOk"/>, <see cref="ExitInvalid"/>, <see cref="ExitAppRunning"/> or <see cref="ExitSaveFailed"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="args"/> does not start with <see cref="Switch"/>, or <paramref name="settingsPath"/> is blank.</exception>
    public static int Run(IReadOnlyList<string> args, TextWriter output, string settingsPath, Func<bool> isAppRunning, TimeSpan? heldFileWait = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        ArgumentNullException.ThrowIfNull(isAppRunning);
        if (!Matches(args))
        {
            throw new ArgumentException($"The arguments must start with {Switch}.", nameof(args));
        }

        // Exactly one of the three words: Parse would read anything else as "off", which must be a choice, never a typo.
        string? name = args.Count == 2 ? args[1].Trim().ToLowerInvariant() : null;
        if (name is not (ErrorReportChoice.OffName or ErrorReportChoice.AskName or ErrorReportChoice.AutomaticName))
        {
            output.WriteLine($"error: say what BetterClipboard does with error reports: {Switch} off, {Switch} ask, or {Switch} automatic");
            return ExitInvalid;
        }

        if (isAppRunning())
        {
            output.WriteLine("error: BetterClipboard is running. Close it first, or use Settings > Privacy > Error reports.");
            return ExitAppRunning;
        }

        try
        {
            // Load first: the change keeps every other setting, and a corrupt file is set aside exactly as the app would.
            var store = new SettingsStore(settingsPath);
            if (!store.TryLoad(heldFileWait ?? HeldFile.CommandWait))
            {
                output.WriteLine("error: the settings could not be saved: another program keeps settings.json from being read.");
                return ExitSaveFailed;
            }

            store.Update(s => s with { ErrorReports = name });

            // The change applies in this process alone, which ends now: saved or not is all that counts here.
            if (store.SaveFailure is { } failure)
            {
                output.WriteLine($"error: the settings could not be saved: {failure.Message}");
                return ExitSaveFailed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"error: the settings could not be saved: {ex.Message}");
            return ExitSaveFailed;
        }

        AppLog.Info($"Error reports set to \"{name}\" from the command line (the installer's answer).");
        output.WriteLine($"error-reports: {name}");
        return ExitOk;
    }
}
