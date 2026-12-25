using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BetterClipboard.Core.Reports;

/// <summary>A report kept on disk until the user decides (<see cref="ErrorReportFolder"/>).</summary>
/// <param name="Path">Its file.</param>
/// <param name="Report">The report.</param>
/// <param name="ProcessId">The id of the BetterClipboard process that failed (the crash watcher tells by it whether the app wrote a report of its own end).</param>
/// <param name="Approved">
/// Whether the user already pressed "Send" for it: a report whose sending failed (no network) is sent by itself at a later
/// start, without asking again.
/// </param>
public sealed record PendingErrorReport(string Path, ErrorReport Report, int ProcessId, bool Approved);

/// <summary>
/// The reports kept on this PC until the user decides, or until the next start sends them (CLAUDE.md §2.86): one small file
/// each in <c>%LOCALAPPDATA%\BetterClipboard\error-reports</c> (<see cref="DirectoryName"/> in the data folder), written by
/// the app as it goes down and by the crash watcher after a freeze or a native fault.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two writers, no lock.</b> The app writes as it crashes, and the watcher only once the app has ended; the next app reads
/// the folder at its start, after both. Every file is written under a temporary name and then renamed, so a reader never sees
/// half a report, and each name is unique (its time, kind, process and four random digits), so the writers never write one
/// file.
/// </para>
/// <para>
/// <b>What the running app changes takes turns</b> (one object for the whole app): approving a report writes and renames its
/// file, and without turns "Don't send" could delete everything between the two and still leave a report behind.
/// <see cref="Save"/> waits for nobody: it runs in a process that is going down, maybe with another thread stopped in here.
/// </para>
/// <para>
/// <b>Bounded:</b> at most <see cref="MaxKept"/> reports (a crash loop writes five in ten minutes, then the watcher gives up),
/// none older than <see cref="MaxAge"/> (the Worker refuses reports older than 90 days), so a PC that is never online or a
/// question never answered leaves no growing folder. <see cref="Prune"/> keeps that.
/// </para>
/// <para>
/// File names: <c>20261214T140503.123Z-crash-1234-9f3a.json</c>, and <c>….approved.json</c> once the user pressed "Send".
/// The content is <see cref="ErrorReport.ToFileText"/>, with the user's note once approved with one. Beside them, at most
/// one <see cref="NoteFileName"/>: a note written before any failure, waiting for the next report (<see cref="SaveNote"/>).
/// </para>
/// </remarks>
public sealed class ErrorReportFolder
{
    /// <summary>The folder's name inside the app's data folder.</summary>
    public const string DirectoryName = "error-reports";

    /// <summary>The most reports kept; older ones go first.</summary>
    public const int MaxKept = 20;

    /// <summary>The oldest report kept.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>A report file's extension.</summary>
    private const string Extension = ".json";

    /// <summary>What a report the user approved carries before its extension.</summary>
    private const string ApprovedMark = ".approved";

    /// <summary>A file being written, never read as a report.</summary>
    private const string TemporaryExtension = ".tmp";

    /// <summary>The time format at the start of a name: sortable, UTC, milliseconds.</summary>
    private const string TimeFormat = "yyyyMMdd'T'HHmmss'.'fff'Z'";

    /// <summary>Held while the running app renames or deletes files here (see the class remarks); never by <see cref="Save"/>.</summary>
    private readonly Lock changing = new();

    /// <summary>Creates the folder object (nothing is touched on disk until a report is saved or read).</summary>
    /// <param name="directory">The folder (<c>&lt;data&gt;\error-reports</c>).</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is blank or not a full path.</exception>
    public ErrorReportFolder(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!System.IO.Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException("The error report folder must be a full path.", nameof(directory));
        }

        DirectoryPath = directory;
    }

    /// <summary>The folder.</summary>
    public string DirectoryPath { get; }

    /// <summary>
    /// Keeps a report: written under a temporary name, then renamed (see the class remarks). Called by a crashing process, so
    /// it does as little as it can: one small file, no reading of the others.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <param name="processId">The id of the process that failed.</param>
    /// <returns>The kept report.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The folder or the file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This account may not write the folder.</exception>
    public PendingErrorReport Save(ErrorReport report, int processId)
    {
        ArgumentNullException.ThrowIfNull(report);
        Directory.CreateDirectory(DirectoryPath);
        string name = string.Create(CultureInfo.InvariantCulture,
            $"{report.Occurred.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture)}-{ErrorReport.KindName(report.Kind)}-{processId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(2))}{Extension}");
        string path = System.IO.Path.Combine(DirectoryPath, name);
        string temporary = path + TemporaryExtension;
        File.WriteAllText(temporary, report.ToFileText(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, path, overwrite: false);
        return new PendingErrorReport(path, report, processId, Approved: false);
    }

    /// <summary>
    /// The kept reports, oldest first. A file that cannot be read as a report (torn by a power cut, written by hand) is
    /// deleted; one that cannot be opened right now is skipped and tried at the next look.
    /// </summary>
    /// <returns>The reports; empty when the folder does not exist.</returns>
    public IReadOnlyList<PendingErrorReport> List()
    {
        var found = new List<PendingErrorReport>();
        foreach (var path in Files())
        {
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Held by another process this moment (a scanner): read at the next look.
                continue;
            }

            if (ErrorReport.TryParse(text) is { } report && TryReadName(path, out int processId, out bool approved))
            {
                found.Add(new PendingErrorReport(path, report, processId, approved));
            }
            else
            {
                TryDelete(path);
            }
        }

        // The names start with the time, so the name order is the time order; sorted on the report's own time anyway, in
        // case a name was changed by hand.
        found.Sort((a, b) => a.Report.Occurred.CompareTo(b.Report.Occurred));
        return found;
    }

    /// <summary>
    /// Whether a report of a process is kept: the crash watcher asks it after a crash, and writes a report from the exit code
    /// only when the app wrote none of its own as it went down (the app's has the error and its stack).
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <param name="notBefore">The process's start (UTC): a report of an older process that had the same id does not count.</param>
    /// <returns><see langword="true"/> when one is kept.</returns>
    public bool HasReportOfProcess(int processId, DateTimeOffset notBefore)
    {
        foreach (var path in Files())
        {
            if (TryReadName(path, out int id, out _) && id == processId && TryReadTime(path, out var at) && at >= notBefore)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Marks a report as approved by the user (its sending failed, so a later start sends it without asking), with the note
    /// the user sent it with (<see cref="ErrorReport.Note"/> of <paramref name="report"/>), which the later start sends too.
    /// A report that was deleted meanwhile stays deleted.
    /// </summary>
    /// <param name="report">The report, carrying the user's note when they wrote one.</param>
    /// <returns>The report under its new name; the same one when it was approved already, is gone, or could not be renamed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.</exception>
    public PendingErrorReport Approve(PendingErrorReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (changing)
        {
            // Writing the note below creates the file, so a deleted report would be back, note and all.
            return report.Approved || !File.Exists(report.Path) ? report : ApproveKept(report);
        }
    }

    /// <summary>The work of <see cref="Approve"/> for a report that is there; the caller holds <see cref="changing"/>.</summary>
    /// <param name="report">The report.</param>
    /// <returns>The report under its new name; the same one when it could not be renamed.</returns>
    private static PendingErrorReport ApproveKept(PendingErrorReport report)
    {
        string approvedPath = report.Path[..^Extension.Length] + ApprovedMark + Extension;
        string temporary = report.Path + TemporaryExtension;
        try
        {
            // The note goes into the file first, in place (the file holds the report as the crash wrote it, without one).
            // Two steps, each atomic: a failure between them leaves an unapproved report that carries the note, which is
            // asked about again, the safe side, with the note filled in.
            if (ErrorReport.NoteAsSent(report.Report.Note).Length > 0)
            {
                File.WriteAllText(temporary, report.Report.ToFileText(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(temporary, report.Path, overwrite: true);
            }

            File.Move(report.Path, approvedPath, overwrite: false);
            return report with { Path = approvedPath, Approved = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not marked: the next start asks about it again, which is the safe side. A temporary copy goes now, or with a prune.
            TryDelete(temporary);
            return report;
        }
    }

    /// <summary>
    /// The file of the note that waits for the next report (<see cref="SaveNote"/>), in the folder. Not a report's extension,
    /// so <see cref="List"/> never reads it as a torn report (and deletes it) and <see cref="Prune"/> never takes it for a
    /// report without a time.
    /// </summary>
    public const string NoteFileName = "note.txt";

    /// <summary>The note's full path.</summary>
    private string NotePath => System.IO.Path.Combine(DirectoryPath, NoteFileName);

    /// <summary>
    /// The note that waits for the next report: written in the error-report question over its example, when no failure had
    /// happened yet (the owner's choice: it goes with the next real report). Read where that report shows (its window, filled
    /// in with it) or goes by itself ("Automatically").
    /// </summary>
    /// <returns>
    /// The note as it would be sent (<see cref="ErrorReport.NoteAsSent"/>); empty when none waits, or when it cannot be read
    /// this moment (the report then goes without it, as with none).
    /// </returns>
    public string ReadNote()
    {
        try
        {
            return File.Exists(NotePath) ? ErrorReport.NoteAsSent(File.ReadAllText(NotePath, Encoding.UTF8)) : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held by another process this moment (a scanner): no note this time; it stays for the next look.
            return string.Empty;
        }
    }

    /// <summary>
    /// Keeps a note for the next report (see <see cref="ReadNote"/>), replacing one that waits; a blank one deletes it.
    /// Written under a temporary name and then put in place, so a reader never sees half a note. Never throws.
    /// </summary>
    /// <param name="note">The note as typed.</param>
    /// <returns>Whether the note is kept (for a blank one: whether none waits any more).</returns>
    public bool SaveNote(string? note)
    {
        string text = ErrorReport.NoteAsSent(note);
        if (text.Length == 0)
        {
            return DeleteNote();
        }

        string temporary = NotePath + TemporaryExtension;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temporary, NotePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not kept: the next report goes without it. A temporary file left by a failed move goes now, or with a prune.
            TryDelete(temporary);
            return false;
        }
    }

    /// <summary>Deletes the note that waits (it went with a report, or showed in a window the user answered). Never throws.</summary>
    /// <returns>Whether none waits any more (also when none waited, or the folder does not exist).</returns>
    public bool DeleteNote() => !File.Exists(NotePath) || TryDelete(NotePath);

    /// <summary>Deletes a report (sent, refused by the Worker, or turned down by the user).</summary>
    /// <param name="report">The report.</param>
    /// <returns>Whether it is gone (also when it was gone already).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="report"/> is <see langword="null"/>.</exception>
    public bool Delete(PendingErrorReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return TryDelete(report.Path);
    }

    /// <summary>
    /// Deletes every kept report, every leftover temporary file and the note that waits for the next report (the answer
    /// "Don't send": nothing the user wrote stays behind either).
    /// </summary>
    /// <returns>
    /// How many report and temporary files were deleted. The note is not counted, so the callers' log lines ("deleted N kept
    /// report file(s)") stay about reports.
    /// </returns>
    public int DeleteAll()
    {
        int deleted = 0;

        // Listed and deleted in one turn: a report approved between the two would keep its new name.
        lock (changing)
        {
            foreach (var path in Files(includeTemporary: true))
            {
                if (TryDelete(path))
                {
                    deleted++;
                }
            }

            DeleteNote();
        }

        return deleted;
    }

    /// <summary>
    /// Keeps the folder within its bounds (see the class remarks): deletes reports older than <see cref="MaxAge"/>, the
    /// oldest beyond <see cref="MaxKept"/>, and temporary files a crash left behind more than an hour ago.
    /// </summary>
    /// <param name="now">The time now (UTC).</param>
    /// <returns>How many files were deleted.</returns>
    public int Prune(DateTimeOffset now)
    {
        int deleted = 0;
        foreach (var temporary in Files(includeTemporary: true).Where(p => p.EndsWith(TemporaryExtension, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                // An hour: long past any write, so a file still being written by the watcher right now is never taken.
                if (now - File.GetLastWriteTimeUtc(temporary) > TimeSpan.FromHours(1) && TryDelete(temporary))
                {
                    deleted++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again at the next prune.
            }
        }

        var reports = Files().Select(path => (Path: path, Ok: TryReadTime(path, out var at), At: at)).ToList();
        foreach (var (path, ok, at) in reports)
        {
            if ((!ok || now - at > MaxAge) && TryDelete(path))
            {
                deleted++;
            }
        }

        var kept = reports.Where(r => r.Ok && now - r.At <= MaxAge).OrderByDescending(r => r.At).Skip(MaxKept);
        foreach (var (path, _, _) in kept)
        {
            if (TryDelete(path))
            {
                deleted++;
            }
        }

        return deleted;
    }

    /// <summary>The report files (and with <paramref name="includeTemporary"/> the temporary ones); none when the folder is missing.</summary>
    /// <param name="includeTemporary">Whether to list files still being written, or left by a crash while written.</param>
    /// <returns>Full paths.</returns>
    private IEnumerable<string> Files(bool includeTemporary = false)
    {
        string[] files;
        try
        {
            files = Directory.Exists(DirectoryPath) ? Directory.GetFiles(DirectoryPath) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return files.Where(path =>
            path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            || (includeTemporary && path.EndsWith(TemporaryExtension, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Reads the process id and the approval from a report's name.</summary>
    /// <param name="path">The file.</param>
    /// <param name="processId">The process id.</param>
    /// <param name="approved">Whether the name carries the approval.</param>
    /// <returns>Whether the name is a report's.</returns>
    private static bool TryReadName(string path, out int processId, out bool approved)
    {
        processId = 0;
        string name = System.IO.Path.GetFileName(path);
        approved = name.EndsWith(ApprovedMark + Extension, StringComparison.OrdinalIgnoreCase);
        string stem = name[..^(approved ? ApprovedMark.Length + Extension.Length : Extension.Length)];

        // time-kind-pid-random: four parts, the pid third.
        var parts = stem.Split('-');
        return parts.Length == 4 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out processId) && processId > 0;
    }

    /// <summary>Reads the time from a report's name.</summary>
    /// <param name="path">The file.</param>
    /// <param name="at">The time (UTC).</param>
    /// <returns>Whether the name starts with one.</returns>
    private static bool TryReadTime(string path, out DateTimeOffset at)
    {
        string name = System.IO.Path.GetFileName(path);
        int dash = name.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && DateTime.TryParseExact(name[..dash], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time))
        {
            at = new DateTimeOffset(time, TimeSpan.Zero);
            return true;
        }

        at = default;
        return false;
    }

    /// <summary>Deletes a file, quietly.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Whether it is gone.</returns>
    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
