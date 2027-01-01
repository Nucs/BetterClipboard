using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.Windows.Updates;

/// <summary>
/// What the old version asked the helper to do (<see cref="PortableUpdate"/>'s command line, parsed).
/// </summary>
/// <param name="TargetDirectory">The portable folder to update: the running copy's folder.</param>
/// <param name="ProcessId">The running copy's process id.</param>
/// <param name="ProcessStartTicks">Its start time in UTC ticks, so a stranger that got the id later is not mistaken for it.</param>
/// <param name="ResultPath">Where the outcome goes (<see cref="UpdateResult"/>), read by the app at its next start.</param>
/// <param name="LogPath">Where the helper writes what it did.</param>
public sealed record PortableUpdateRequest(string TargetDirectory, int ProcessId, long ProcessStartTicks, string ResultPath, string LogPath);

/// <summary>
/// The command line of a portable copy's update helper (<c>BetterClipboard.exe --apply-portable-update …</c>, run from the
/// new version's staging folder), and the cleanup of what an update leaves in the portable folder.
/// </summary>
/// <remarks>
/// Recognized by <c>Program.Main</c> before anything else: the helper takes no single-instance lock, starts no XAML and
/// opens no store; it only replaces files and reports (<see cref="PortableUpdateHelper"/>).
/// </remarks>
public static class PortableUpdateCommand
{
    /// <summary>Exit code: the update is in place and the new version was started.</summary>
    public const int Updated = 0;

    /// <summary>Exit code: the command line is not the contract's (nothing was done, not even a result written).</summary>
    public const int BadArguments = 2;

    /// <summary>Exit code: the target is not a BetterClipboard folder; the running copy was not disturbed.</summary>
    public const int NotAnAppFolder = 3;

    /// <summary>Exit code: the running copy did not close; nothing was replaced.</summary>
    public const int AppDidNotClose = 4;

    /// <summary>Exit code: a file could not be replaced; the previous version was put back and started again.</summary>
    public const int RolledBack = 5;

    /// <summary>Exit code: a file could not be replaced and the previous version could not be put back completely.</summary>
    public const int RollbackIncomplete = 6;

    /// <summary>Whether a command line asks for the helper.</summary>
    /// <param name="args">The process's arguments.</param>
    /// <returns><see langword="true"/> when the first argument is <see cref="PortableUpdate.ApplySwitch"/>.</returns>
    public static bool Matches(IReadOnlyList<string> args) =>
        args is { Count: > 0 } && string.Equals(args[0], PortableUpdate.ApplySwitch, StringComparison.Ordinal);

    /// <summary>
    /// Reads the helper's command line: <see cref="PortableUpdate.ApplySwitch"/> followed by the four switches with their
    /// values, in any order, each exactly once. Unknown switches are ignored, so a later release may pass more.
    /// </summary>
    /// <param name="args">The process's arguments.</param>
    /// <param name="request">The parsed request.</param>
    /// <returns><see langword="true"/> when every switch has a usable value: full paths, and a process as <c>pid:ticks</c>.</returns>
    public static bool TryParse(IReadOnlyList<string> args, [NotNullWhen(true)] out PortableUpdateRequest? request)
    {
        request = null;
        if (!Matches(args))
        {
            return false;
        }

        string? target = null, waitFor = null, result = null, log = null;
        for (int i = 1; i < args.Count; i++)
        {
            string name = args[i];
            if (name is not (PortableUpdate.TargetSwitch or PortableUpdate.WaitForSwitch or PortableUpdate.ResultSwitch or PortableUpdate.LogSwitch))
            {
                continue; // a switch of a later release, or its value
            }

            if (i + 1 >= args.Count)
            {
                return false;
            }

            string value = args[++i];

            // Given twice: not the contract, and no way to tell which one was meant.
            bool repeated = name switch
            {
                PortableUpdate.TargetSwitch => !Set(ref target, value),
                PortableUpdate.WaitForSwitch => !Set(ref waitFor, value),
                PortableUpdate.ResultSwitch => !Set(ref result, value),
                _ => !Set(ref log, value),
            };
            if (repeated)
            {
                return false;
            }
        }

        if (!IsFullPath(target) || !IsFullPath(result) || !IsFullPath(log) || !TryParseProcess(waitFor, out int id, out long ticks))
        {
            return false;
        }

        request = new PortableUpdateRequest(Path.TrimEndingDirectorySeparator(target!), id, ticks, result!, log!);
        return true;
    }

    /// <summary>
    /// Removes what earlier updates left in a portable folder: folders (<see cref="PortableUpdate.LeftoverFolderPrefix"/>)
    /// of files nobody needs, which another program still held when the update ended (a DLL that a program loaded through
    /// the PATH). Run at the app's start; anything still in use stays for the next start.
    /// </summary>
    /// <remarks>
    /// Never the previous version's files an update could not put back (<see cref="PortableUpdate.PreviousFilesFolderPrefix"/>,
    /// counted by <see cref="CountPreviousFiles"/>), nor those of an update running at this moment.
    /// </remarks>
    /// <param name="appDirectory">The running copy's folder.</param>
    /// <returns>How many leftover folders were removed. Never throws.</returns>
    public static int CleanLeftovers(string appDirectory)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(appDirectory))
            {
                return 0;
            }

            foreach (var folder in Directory.EnumerateDirectories(appDirectory, PortableUpdate.LeftoverFolderPrefix + "*"))
            {
                try
                {
                    // Hidden while it was written; a hidden or read-only file inside is still deleted by Directory.Delete
                    // only when it is not read-only, so attributes are cleared first.
                    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(folder, recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Still held by another program; the next start tries again.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Nothing depends on a tidy folder.
        }

        return removed;
    }

    /// <summary>
    /// How many files of a previous version wait in a portable folder because an update that failed could not put them back,
    /// or was cut off (a power failure): this copy may then be a mix of two versions. For the log at the app's start, where
    /// someone looking into a copy that misbehaves finds it; the next update that succeeds removes them.
    /// </summary>
    /// <param name="appDirectory">The running copy's folder.</param>
    /// <returns>The count, also while an update is running; 0 when there are none or the folder cannot be read. Never throws.</returns>
    public static int CountPreviousFiles(string appDirectory)
    {
        try
        {
            return Directory.EnumerateDirectories(appDirectory, PortableUpdate.PreviousFilesFolderPrefix + "*")
                .Sum(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }

    /// <summary>Stores a switch's value unless the switch was given before.</summary>
    /// <param name="slot">The switch's value so far.</param>
    /// <param name="value">The new value.</param>
    /// <returns><see langword="false"/> when the switch already had a value (it is then left as it was).</returns>
    private static bool Set(ref string? slot, string value)
    {
        if (slot is not null)
        {
            return false;
        }

        slot = value;
        return true;
    }

    /// <summary>Whether a value is a full local or UNC path.</summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> for a full path.</returns>
    private static bool IsFullPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            return Path.IsPathFullyQualified(value);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Reads <c>pid:ticks</c>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="id">The process id.</param>
    /// <param name="ticks">Its start time in UTC ticks.</param>
    /// <returns><see langword="true"/> when both parts are positive numbers.</returns>
    private static bool TryParseProcess(string? value, out int id, out long ticks)
    {
        id = 0;
        ticks = 0;
        var parts = value?.Split(':') ?? [];
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ticks) && ticks > 0;
    }
}

/// <summary>
/// Applies a portable copy's update: run as the new version's <c>BetterClipboard.exe</c> from its staging folder
/// (<see cref="PortableUpdateCommand"/>), it asks the running copy to exit, waits for it, replaces the folder's files one
/// by one, writes the outcome for the app, and starts BetterClipboard again from the same path.
/// </summary>
/// <remarks>
/// <para>
/// <b>Replacing, not swapping.</b> An installer's update renames the whole folder aside and puts the new one in its place
/// (<c>install.ps1 -Update</c>). A portable folder may hold other things (a zip extracted into a shared tools folder), so
/// here only the files the release ships are touched: each old file is renamed into a folder of its own inside the portable
/// folder (a rename, so a DLL another program loaded through the PATH can still be moved), then the new file is copied
/// to its place. Files the release does not ship stay as they are — the user's own files, and also files an older
/// release had and this one no longer ships (no list of them exists). Only the pictures of the What's new window go, whose place tells
/// them (<see cref="RemovePastNews"/>): every release leaves those of one version behind.
/// </para>
/// <para>
/// <b>All or nothing.</b> A file that cannot be moved or written within <see cref="FileRetry"/> (a program holds it open
/// without sharing it) undoes every replacement made so far, the file's own included; the previous version then starts
/// again, and the result file says which file and why. The way back is more patient (<see cref="UndoRetry"/>), and a new
/// file that cannot be deleted because a program loaded it is renamed out of the way.
/// </para>
/// <para>
/// <b>The old files are never the ones that go.</b> Until the new version is completely in place, they wait under a name no
/// version removes (<see cref="PortableUpdate.PreviousFilesFolderPrefix"/>): not the old version's start after a failure or
/// in the middle of an update, and not the end of an update cut off by a power failure. When a file cannot be put back at
/// all, the folder holds a mix, the message says to extract the release over it, and the old copy stays in that folder, now
/// visible. (Until 0.2.16 it was deleted there and then.)
/// </para>
/// <para>
/// <b>A start by hand meanwhile</b> (a double click, since the app is gone from the notification area) runs the old version:
/// its program is replaced last. Its start removes what earlier updates left, which must not be this one's: the previous
/// files have a name of their own (above), and the staging folder this helper runs from is held open
/// (<see cref="HoldSource"/>). At the end that copy is asked to exit, so that the one started then is what the folder holds
/// (<see cref="CloseCopyStartedMeanwhile"/>).
/// </para>
/// <para>
/// <b>Logged</b> to the request's log file (the same file an installer's transcript goes to), with folder names but never
/// clipboard content. The helper is the new version, so its words are the new version's.
/// </para>
/// </remarks>
public sealed class PortableUpdateHelper
{
    /// <summary>The program at the root of a release, which must exist in both folders.</summary>
    private const string ProgramName = PortableUpdateInstaller.ProgramName;

    /// <summary>How long a copy that was started meanwhile and does not listen for commands yet is given to begin with it.</summary>
    private static readonly TimeSpan ListenWait = TimeSpan.FromSeconds(2);

    /// <summary>The staging folder holding the new version (the folder this helper runs from).</summary>
    public required string SourceDirectory { get; init; }

    /// <summary>The new version, as its program reports it (written into the result file).</summary>
    public required string Version { get; init; }

    /// <summary>
    /// Asks the running copy to exit (its instance's <c>Exit</c> event); <see langword="false"/> when no such instance listens.
    /// Asking one that is exiting already changes nothing, so it also tells whether that one is gone.
    /// </summary>
    public required Func<bool> RequestExit { get; init; }

    /// <summary>
    /// Starts BetterClipboard from a program path, in the background; <see langword="false"/> when Windows refused. By
    /// default a quiet start (<see cref="QuietProcess"/>) with <c>--background</c>, in the program's folder.
    /// </summary>
    public Func<string, bool> StartApp { get; init; } = StartInBackground;

    /// <summary>How long the running copy may take to exit by itself (it saves its queued copies first).</summary>
    public TimeSpan ExitWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long to wait after ending a copy that did not exit by itself.</summary>
    public TimeSpan KillWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long one file is retried while another program holds it (an antivirus scan, an editor).</summary>
    public TimeSpan FileRetry { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long the way back waits for files other programs hold, all of them together. Longer than <see cref="FileRetry"/>:
    /// giving up on a new file costs one update, giving up on an old one leaves a folder that is neither version.
    /// </summary>
    public TimeSpan UndoRetry { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The pause between two tries of a held file.</summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The other copies of BetterClipboard that run in this session (<see cref="RunningCopies.ListOthers"/>); asked at the
    /// end, for one the user started while the update worked. Tests give their own.
    /// </summary>
    internal Func<IReadOnlyList<RunningCopy>> ListRunning { get; init; } = RunningCopies.ListOthers;

    /// <summary>
    /// Copies one file of the new version (from, to) to a place that is free; by default <see cref="File.Copy(string, string)"/>.
    /// Tests fail here, or do meanwhile what another program would.
    /// </summary>
    internal Action<string, string> CopyFile { get; init; } = File.Copy;

    /// <summary>
    /// Runs the update.
    /// </summary>
    /// <param name="request">What to update, and where to report.</param>
    /// <returns>One of <see cref="PortableUpdateCommand"/>'s exit codes.</returns>
    /// <remarks>
    /// Never throws: every failure ends up in the result file and the log, and the app (whichever version is then in the
    /// folder) is started again unless the running copy never closed.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    public int Run(PortableUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var log = HelperLog.Open(request.LogPath);
        log.Write($"BetterClipboard {Version}: updating the portable copy in {request.TargetDirectory} from {SourceDirectory}.");
        var target = request.TargetDirectory;
        var program = Path.Combine(target, ProgramName);
        bool closed = false;
        var source = new List<FileStream>();
        try
        {
            // Before the running copy is disturbed: a folder without the program is not what the old version meant to
            // update, and a staging folder without one could not start afterwards.
            if (!File.Exists(program) || !File.Exists(Path.Combine(SourceDirectory, ProgramName)) || SameFolder(target, SourceDirectory))
            {
                log.Write("The target holds no BetterClipboard.exe (or is the staging folder itself): nothing was touched.");
                Report(request, log, ok: false, UpdateMessages.Format(UpdateMessages.PortableNotAppFolder, target));
                return PortableUpdateCommand.NotAnAppFolder;
            }

            HoldSource(source);
            closed = CloseRunningCopy(request, log);
            if (!closed)
            {
                Report(request, log, ok: false, UpdateMessages.PortableAppDidNotClose);
                return PortableUpdateCommand.AppDidNotClose;
            }

            var outcome = Replace(target, log);
            if (outcome.Failure is null)
            {
                Report(request, log, ok: true, string.Empty);
                return PortableUpdateCommand.Updated;
            }

            var message = outcome.RestoredCompletely
                ? UpdateMessages.Format(UpdateMessages.PortableFileNotReplaced, outcome.FailedFile!, outcome.Failure)
                : UpdateMessages.Format(UpdateMessages.PortableRestoreIncomplete, outcome.FailedFile!, outcome.Failure, target);
            Report(request, log, ok: false, message);
            return outcome.RestoredCompletely ? PortableUpdateCommand.RolledBack : PortableUpdateCommand.RollbackIncomplete;
        }
        catch (Exception ex)
        {
            // A bug or an unexpected system error: report it rather than vanish, so the next start can say something.
            log.Write($"Unexpected failure: {ex}");
            Report(request, log, ok: false, UpdateMessages.UpdateFailedUnexpectedly);
            return PortableUpdateCommand.RollbackIncomplete;
        }
        finally
        {
            // Once the running copy was closed, BetterClipboard starts again whatever happened: the new version on
            // success, the previous one after a rollback. Its start reads the result file and says what happened.
            if (closed)
            {
                CloseCopyStartedMeanwhile(target, log);
            }

            // Let go right before the start, whose first work is to remove this folder (some 190 MB).
            source.ForEach(file => file.Dispose());
            if (closed)
            {
                log.Write(StartApp(program) ? "Started BetterClipboard again from its folder." : "BetterClipboard could not be started again; start it by hand.");
            }
        }
    }

    /// <summary>
    /// Opens every file of the staging folder in a way that lets others read but not delete them, for as long as this helper
    /// needs them: every version removes staging folders at its start, also one the user starts by hand while this runs, and
    /// took the new files, and libraries of the helper itself, away in the middle of an update (found 2026-12-22).
    /// </summary>
    /// <param name="held">Receives the open files; the caller closes them.</param>
    private void HoldSource(List<FileStream> held)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(SourceDirectory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    held.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Not held, then; when it cannot be read either, its copying says so.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Listed again for the copying, which reports what is wrong.
        }
    }

    /// <summary>
    /// Asks a BetterClipboard that was started while its files were replaced to exit, and waits for it. It holds the place of
    /// the one that is started next, which would end at once, and it is neither version: the old program with whichever
    /// libraries were there at that moment.
    /// </summary>
    /// <remarks>
    /// Which copy that is, its folder tells, not its version: a program that was running when it was renamed says one thing
    /// and the libraries it loaded another. A copy from elsewhere is asked by the rule of a newer copy started by hand
    /// (<see cref="InstanceTakeover"/>), so one that is not older, or the Microsoft Store's, is left alone. Never throws:
    /// without this, the copy that runs goes on, and what the folder holds starts the next time.
    /// </remarks>
    /// <param name="target">The portable folder.</param>
    /// <param name="log">The helper's log.</param>
    private void CloseCopyStartedMeanwhile(string target, HelperLog log)
    {
        try
        {
            // Also in its subfolders: the program that ran when it was replaced lies in one of them now.
            var others = ListRunning();
            string inside = Path.TrimEndingDirectorySeparator(target) + Path.DirectorySeparatorChar;
            if (!others.Any(copy => copy.ExecutablePath?.StartsWith(inside, StringComparison.OrdinalIgnoreCase) == true)
                && !(SemanticVersion.TryParse(Version, out var own) && InstanceTakeover.ShouldTakeOver(own, Path.Combine(SourceDirectory, ProgramName), others)))
            {
                return;
            }

            var watch = Stopwatch.StartNew();
            bool listened = false;
            while (watch.Elapsed < ExitWait)
            {
                bool listens = RequestExit();
                if (listens && !listened)
                {
                    listened = true;
                    log.Write("BetterClipboard was started while its files were replaced; asked it to exit, so that what is in the folder now runs.");
                }

                // It stopped listening: it is gone. One that never did may be another instance, or still starting.
                if (!listens && (listened || watch.Elapsed >= ListenWait))
                {
                    return;
                }

                Thread.Sleep(RetryInterval);
            }

            log.Write($"It did not exit within {ExitWait.TotalSeconds:0} s; what is in the folder now runs from its next start on.");
        }
        catch (Exception ex)
        {
            log.Write($"Looking for a copy started meanwhile failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Asks the running copy to exit and waits for it; ends it when it does not exit in time.
    /// </summary>
    /// <param name="request">Names the process.</param>
    /// <param name="log">The helper's log.</param>
    /// <returns><see langword="true"/> once the process is gone.</returns>
    private bool CloseRunningCopy(PortableUpdateRequest request, HelperLog log)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(request.ProcessId);
            if (process.StartTime.ToUniversalTime().Ticks != request.ProcessStartTicks)
            {
                process.Dispose();
                log.Write("The copy that asked for the update has ended already.");
                return true; // a stranger with its id
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            log.Write("The copy that asked for the update has ended already.");
            return true;
        }

        using (process)
        {
            var watch = Stopwatch.StartNew();
            log.Write(RequestExit()
                ? $"Asked the running copy (process {request.ProcessId}) to exit."
                : $"The running copy (process {request.ProcessId}) does not listen for an exit request; waiting for it anyway.");
            if (process.WaitForExit(ExitWait))
            {
                log.Write($"It exited after {watch.ElapsedMilliseconds} ms.");
                return true;
            }

            log.Write($"It did not exit within {ExitWait.TotalSeconds:0} s; ending it.");
            try
            {
                process.Kill();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                log.Write($"Ending it failed: {ex.Message}");
            }

            if (process.WaitForExit(KillWait))
            {
                return true;
            }

            log.Write("It is still running: nothing was replaced.");
            return false;
        }
    }

    /// <summary>
    /// Replaces the folder's files with the staging folder's, all or nothing.
    /// </summary>
    /// <param name="target">The portable folder.</param>
    /// <param name="log">The helper's log.</param>
    /// <returns>What happened.</returns>
    internal ReplaceOutcome Replace(string target, HelperLog log)
    {
        var watch = Stopwatch.StartNew();

        // The program last: until every other file is in place, a start from this folder (a sign-in entry, a double click)
        // runs the old program, which never loads a half-new set of files by name.
        var files = Directory.EnumerateFiles(SourceDirectory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(SourceDirectory, file))
            .OrderBy(relative => string.Equals(relative, ProgramName, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(relative => relative, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var run = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var previous = Path.Combine(target, $"{PortableUpdate.PreviousFilesFolderPrefix}-{run}");
        var leftovers = Path.Combine(target, $"{PortableUpdate.LeftoverFolderPrefix}-{run}");
        try
        {
            Directory.CreateDirectory(previous);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder cannot be written (it could when the update was offered): nothing was touched yet.
            log.Write($"The folder for the previous version's files could not be created: {ex.Message}");
            return new ReplaceOutcome(ProgramName, ex.Message.TrimEnd('.'), RestoredCompletely: true);
        }

        TrySetHidden(previous, hidden: true);
        log.Write($"Replacing {files.Count:N0} files; the previous ones are kept in {previous} until the end.");

        var done = new List<Replacement>(files.Count);
        var createdFolders = new List<string>();
        foreach (var relative in files)
        {
            var newFile = Path.Combine(target, relative);
            var aside = Path.Combine(previous, relative);
            try
            {
                if (Directory.Exists(newFile))
                {
                    // Worded from the update's templates: it becomes the reason inside the failure the app translates.
                    throw new IOException(UpdateMessages.FolderInTheWay);
                }

                bool existed = File.Exists(newFile);
                if (existed)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(aside)!);

                    // A rename: it works for a file another program has loaded (a DLL found through the PATH), and keeps
                    // the old bytes untouched for the way back.
                    Retry(() => File.Move(newFile, aside));
                }

                // Before the copying, not after it: from here on this file is out of its place too, and a failure below
                // must put it back like the ones before it, and count when that does not work.
                done.Add(new Replacement(newFile, relative, existed ? aside : null));
                EnsureFolder(Path.GetDirectoryName(newFile)!, createdFolders);
                Retry(() =>
                {
                    // A try that failed half-way leaves a partial file behind; the next try starts from nothing.
                    if (File.Exists(newFile))
                    {
                        File.Delete(newFile);
                    }

                    CopyFile(Path.Combine(SourceDirectory, relative), newFile);
                });
            }
            catch (Exception ex)
            {
                // Any failure, also one no file operation is known for: half a version must not stay.
                log.Write($"{relative} could not be replaced: {ex.Message} Putting the previous version back.");
                bool restored = Undo(done, createdFolders, leftovers, log);
                RemoveIfEmpty(leftovers);
                if (HoldsFiles(previous))
                {
                    // The only copies of these files. In plain sight, for whoever looks into the folder.
                    TrySetHidden(previous, hidden: false);
                    log.Write($"The previous version's files that could not be put back stay in {previous}.");
                }
                else
                {
                    RemoveIfEmpty(previous);
                }

                return new ReplaceOutcome(relative, ex.Message.TrimEnd('.'), restored);
            }
        }

        log.Write($"Replaced {files.Count:N0} files ({done.Count(step => step.Aside is null):N0} new) in {watch.ElapsedMilliseconds:N0} ms.");

        // The folder holds one whole version: the previous files of this update are of no use now, and neither are those an
        // earlier update that failed had to keep.
        bool removed = true;
        foreach (var folder in PreviousFilesFolders(target))
        {
            removed &= Discard(folder, leftovers);
        }

        RemoveIfEmpty(leftovers);
        log.Write(removed
            ? "Removed the previous version's files."
            : $"Some of the previous version's files are still in use by another program; they stay in {target} and are removed at a later start or update.");
        RemovePastNews(target, files, log);
        return new ReplaceOutcome(null, null, RestoredCompletely: true);
    }

    /// <summary>
    /// Takes the pictures out of the folder that the What's new window no longer shows (CLAUDE.md §2.96): it keeps the last few versions, so every
    /// update leaves those of one version behind, some 2 MB that nobody would ever remove.
    /// </summary>
    /// <remarks>
    /// Only pictures the new version does not ship, and only in folders named by a version (<see cref="WhatsNewCatalog.PicturesFolder"/>); anything
    /// else there is the user's and stays. Never throws, for the update is done: what cannot be removed costs room and nothing more.
    /// </remarks>
    /// <param name="target">The portable folder, in which the new version is complete.</param>
    /// <param name="shipped">The new version's files, relative to it.</param>
    /// <param name="log">The helper's log.</param>
    private static void RemovePastNews(string target, IEnumerable<string> shipped, HelperLog log)
    {
        try
        {
            string news = Path.Combine(target, WhatsNewCatalog.PicturesFolder.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(news))
            {
                return;
            }

            var ships = shipped.ToHashSet(StringComparer.OrdinalIgnoreCase);
            int removed = 0;
            foreach (var folder in Directory.GetDirectories(news))
            {
                // Behind a link lies somebody else's folder, whatever the link is called.
                if (!SemanticVersion.TryParse(Path.GetFileName(folder), out _) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                foreach (var picture in Directory.GetFiles(folder, "*.png").Where(picture => !ships.Contains(Path.GetRelativePath(target, picture))))
                {
                    File.Delete(picture);
                    removed++;
                }

                RemoveIfEmpty(folder);
            }

            if (removed > 0)
            {
                log.Write($"Removed {removed:N0} pictures that the What's new window no longer shows.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Pictures that the What's new window no longer shows stay: {ex.Message}");
        }
    }

    /// <summary>Whether a folder still holds a file, in it or below it.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns><see langword="true"/> also when it cannot be read: what is not known to be empty is not deleted.</returns>
    private static bool HoldsFiles(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Removes a folder of the update unless it holds a file; one that is missing is fine, and so is a failure.</summary>
    /// <param name="folder">The folder.</param>
    private static void RemoveIfEmpty(string folder)
    {
        if (!HoldsFiles(folder))
        {
            TryDeleteFolder(folder);
        }
    }

    /// <summary>The folders of previous files in a portable folder: this update's, and those of earlier ones that failed.</summary>
    /// <param name="target">The portable folder.</param>
    /// <returns>Their paths; none when the folder cannot be read (they then stay, which only costs space).</returns>
    private static string[] PreviousFilesFolders(string target)
    {
        try
        {
            return Directory.GetDirectories(target, PortableUpdate.PreviousFilesFolderPrefix + "*");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Removes a folder of previous files nobody needs any more. One a program still uses is renamed into the folder every
    /// version empties at its start, which works for a loaded DLL.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="leftovers">The folder for files in use (created when there is one).</param>
    /// <returns><see langword="true"/> when nothing of it is left, under either name.</returns>
    private static bool Discard(string folder, string leftovers)
    {
        if (TryDeleteFolder(folder))
        {
            return true;
        }

        try
        {
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                TryMoveToLeftovers(file, Path.GetRelativePath(folder, file), leftovers);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What could not be listed stays where it is; the next update that succeeds tries again.
        }

        TryDeleteFolder(folder);
        return false;
    }

    /// <summary>Renames a file nobody needs into the folder every version empties at its start.</summary>
    /// <param name="file">The file; another program may have it loaded.</param>
    /// <param name="relative">Its name in that folder. One that is taken gets a number.</param>
    /// <param name="leftovers">The folder, created hidden when it is missing.</param>
    /// <returns><see langword="false"/> when even a rename is refused (it is open without sharing its deletion).</returns>
    private static bool TryMoveToLeftovers(string file, string relative, string leftovers)
    {
        try
        {
            if (!Directory.Exists(leftovers))
            {
                Directory.CreateDirectory(leftovers);
                TrySetHidden(leftovers, hidden: true);
            }

            var place = Path.Combine(leftovers, relative);
            for (int number = 2; File.Exists(place); number++)
            {
                place = Path.Combine(leftovers, $"{relative}.{number.ToString(CultureInfo.InvariantCulture)}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(place)!);
            File.Move(file, place);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Undoes replacements: the new file goes, the old one is renamed back. Files another program holds are tried again until
    /// <see cref="UndoRetry"/> is over, all of them in every round, so one that stays held does not keep the others waiting.
    /// </summary>
    /// <param name="done">The replacements made, the one that failed included.</param>
    /// <param name="createdFolders">Folders created for new files, deepest last.</param>
    /// <param name="leftovers">The folder for new files that can be renamed but not deleted (a program loaded them).</param>
    /// <param name="log">The helper's log.</param>
    /// <returns><see langword="true"/> when every file is back as it was. The old copies of the others stay where they wait.</returns>
    private bool Undo(List<Replacement> done, List<string> createdFolders, string leftovers, HelperLog log)
    {
        bool complete = true;
        var watch = Stopwatch.StartNew();
        var waiting = done.AsEnumerable().Reverse().ToList();
        while (true)
        {
            // Asked before the round, so the last one always comes after the whole wait, and its failures are the final ones.
            bool last = watch.Elapsed >= UndoRetry;
            var held = new List<Replacement>();
            foreach (var step in waiting)
            {
                try
                {
                    PutBack(step, leftovers);
                }
                catch (Exception ex)
                {
                    if (last || ex is FileNotFoundException)
                    {
                        complete = false;
                        log.Write($"{step.Path} could not be put back: {ex.Message}");
                    }
                    else
                    {
                        held.Add(step);
                    }
                }
            }

            if (held.Count == 0)
            {
                break;
            }

            waiting = held;
            Thread.Sleep(RetryInterval);
        }

        // Folders made for files the old version did not have: removed when they are empty again.
        for (int i = createdFolders.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(createdFolders[i]) && !Directory.EnumerateFileSystemEntries(createdFolders[i]).Any())
                {
                    Directory.Delete(createdFolders[i]);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An empty folder left behind costs nothing.
            }
        }

        log.Write(complete ? "The previous version is back in place." : "The previous version could not be put back completely.");
        return complete;
    }

    /// <summary>
    /// Undoes one replacement. Tried again after a failure, it goes on where it stopped.
    /// </summary>
    /// <param name="step">The replacement.</param>
    /// <param name="leftovers">The folder for a new file that can be renamed but not deleted.</param>
    /// <exception cref="FileNotFoundException">
    /// The old copy is gone. The new file is then left in its place: a program with a newer file may start, one without the
    /// file cannot.
    /// </exception>
    /// <exception cref="IOException">A program holds one of the files.</exception>
    /// <exception cref="UnauthorizedAccessException">Windows refused.</exception>
    private static void PutBack(Replacement step, string leftovers)
    {
        if (step.Aside is not null && !File.Exists(step.Aside))
        {
            throw new FileNotFoundException("its old copy is gone; the new file stays.", step.Aside);
        }

        if (File.Exists(step.Path))
        {
            try
            {
                File.Delete(step.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A program that has loaded a DLL keeps it from being deleted, not from being renamed.
                if (!TryMoveToLeftovers(step.Path, step.Relative, leftovers))
                {
                    throw;
                }
            }
        }

        if (step.Aside is not null)
        {
            File.Move(step.Aside, step.Path);
        }
    }

    /// <summary>Creates a folder (and its parents), remembering each one that did not exist.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="created">Receives the folders created, parents first.</param>
    private static void EnsureFolder(string folder, List<string> created)
    {
        if (Directory.Exists(folder))
        {
            return;
        }

        var missing = new Stack<string>();
        for (var current = folder; current is not null && !Directory.Exists(current); current = Path.GetDirectoryName(current))
        {
            missing.Push(current);
        }

        while (missing.TryPop(out var next))
        {
            Directory.CreateDirectory(next);
            created.Add(next);
        }
    }

    /// <summary>
    /// Runs a file operation, trying again while another program holds the file, for at most <see cref="FileRetry"/>.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <exception cref="IOException">The last try's failure, after the time ran out.</exception>
    /// <exception cref="UnauthorizedAccessException">The last try's failure, after the time ran out.</exception>
    private void Retry(Action operation)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && watch.Elapsed < FileRetry)
            {
                // A file in use (an antivirus scanning a freshly written DLL, an editor): it is usually free a moment later.
                Thread.Sleep(RetryInterval);
            }
        }
    }

    /// <summary>Writes the result file; a failure to write it is logged (the app then says the installer wrote nothing).</summary>
    /// <param name="request">Names the file.</param>
    /// <param name="log">The helper's log.</param>
    /// <param name="ok">Whether the new version is in place.</param>
    /// <param name="error">The reason when it is not; empty otherwise.</param>
    private void Report(PortableUpdateRequest request, HelperLog log, bool ok, string error)
    {
        log.Write(ok ? $"Result: BetterClipboard {Version} is in place." : $"Result: not updated. {error}");
        try
        {
            new UpdateResult(Version, ok, error, DateTimeOffset.UtcNow).Write(request.ResultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            log.Write($"The result file could not be written: {ex.Message}");
        }
    }

    /// <summary>Starts BetterClipboard in the background from a program path, quietly (no busy pointer).</summary>
    /// <param name="program">The program's path.</param>
    /// <returns><see langword="true"/> when Windows started it.</returns>
    private static bool StartInBackground(string program)
    {
        try
        {
            using var started = QuietProcess.Start(program, "--background", Path.GetDirectoryName(program)!);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <summary>Whether two paths name the same folder (full paths, ignoring case and a trailing separator).</summary>
    /// <param name="first">One folder.</param>
    /// <param name="second">The other.</param>
    /// <returns><see langword="true"/> when they are the same.</returns>
    private static bool SameFolder(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Hides a folder of the update from Explorer while it is only the update's business, or shows it when it holds files the
    /// user may need; failures are ignored.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="hidden">Whether to hide it.</param>
    private static void TrySetHidden(string folder, bool hidden)
    {
        try
        {
            var attributes = File.GetAttributes(folder);
            File.SetAttributes(folder, hidden ? attributes | FileAttributes.Hidden : attributes & ~FileAttributes.Hidden);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Visible is only untidy, and hidden is named in the log.
        }
    }

    /// <summary>Removes a folder and its contents.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns><see langword="false"/> when something in it could not be removed (it is in use, or read-only); the rest is gone.</returns>
    private static bool TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>One replaced file.</summary>
    /// <param name="Path">The file in the portable folder (now the new version's, or missing or half written while it is copied).</param>
    /// <param name="Relative">The same, relative to the folder.</param>
    /// <param name="Aside">Where its old copy waits; <see langword="null"/> for a file the old version did not have.</param>
    private sealed record Replacement(string Path, string Relative, string? Aside);
}

/// <summary>What <see cref="PortableUpdateHelper.Replace"/> did.</summary>
/// <param name="FailedFile">The file (relative to the folder) that could not be replaced; <see langword="null"/> on success.</param>
/// <param name="Failure">Why, in the system's words; <see langword="null"/> on success.</param>
/// <param name="RestoredCompletely">After a failure: whether every file is back as it was. Always true on success.</param>
internal sealed record ReplaceOutcome(string? FailedFile, string? Failure, bool RestoredCompletely);

/// <summary>
/// The helper's log: one line per step with a time, written through at once, so a helper that is ended half-way still
/// leaves what it did. Never throws: a log that cannot be written is simply not kept.
/// </summary>
internal sealed class HelperLog : IDisposable
{
    private readonly StreamWriter? writer;

    /// <summary>Wraps an open writer, or none.</summary>
    /// <param name="writer">The writer; <see langword="null"/> when the log could not be opened.</param>
    private HelperLog(StreamWriter? writer) => this.writer = writer;

    /// <summary>Opens (replaces) the log file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The log; one that writes nothing when the file cannot be opened.</returns>
    public static HelperLog Open(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Shared for reading: the app, or the person troubleshooting, may look at it while the helper works.
            var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            return new HelperLog(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new HelperLog(null);
        }
    }

    /// <summary>Writes one line with the local time in front.</summary>
    /// <param name="message">The line.</param>
    public void Write(string message)
    {
        try
        {
            writer?.WriteLine($"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {message}");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // A full disk: the log stops, the update goes on.
        }
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => writer?.Dispose();
}
