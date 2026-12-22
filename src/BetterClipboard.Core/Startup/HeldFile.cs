using System.Diagnostics;

namespace BetterClipboard.Core.Startup;

/// <summary>
/// Whether another program keeps one of BetterClipboard's own files (<c>settings.json</c>, <c>history.key</c>,
/// <c>history.db</c>) from being opened right now, and how long the different starts wait for it to let go.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> A backup, a virus scanner or an editor that holds a file for a moment is no reason to treat it as lost. A
/// start that met a held <c>settings.json</c> used to run on the defaults and write them over the user's file at the next
/// change, and one that met a held <c>history.key</c> ended without a word. A held file is waited for instead
/// (CLAUDE.md §2.88); the owner's number is 300 s, then the start falls back.
/// </para>
/// <para>
/// "Held" is about opening a file that exists: a missing file is never held, and a file whose content is broken is not held
/// either (that is damage, which waiting cannot mend). A file nobody holds but this user may not read, or one on a bad
/// sector, looks the same from here as a held one and is waited for in the same way.
/// </para>
/// <para>
/// Footgun: the answer is true at the moment it is given. A program may take the file a millisecond later, so whoever opens
/// the file next still has to cope with a failure.
/// </para>
/// </remarks>
public static class HeldFile
{
    /// <summary>
    /// How long a start of BetterClipboard waits for a file it needs: 300 s, the owner's choice. Long enough for a backup or
    /// a virus scan of a slow drive at sign-in; nothing is recorded meanwhile, which is why it is not longer.
    /// </summary>
    public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(300);

    /// <summary>
    /// How long the installer's commands (<c>--set-hotkeys</c> and its siblings) wait: 10 s. A person sits in front of the
    /// installer, and a command that gives up only leaves one choice unsaved, which it reports.
    /// </summary>
    public static readonly TimeSpan CommandWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How often a wait looks again: every 250 ms. An open that fails costs well under a millisecond, and a start should go
    /// on as soon as it can.
    /// </summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Windows' error for a file another program opened without sharing it (<c>ERROR_SHARING_VIOLATION</c>).</summary>
    private const int SharingViolation = unchecked((int)0x80070020);

    /// <summary>Windows' error for a part of a file another program locked (<c>ERROR_LOCK_VIOLATION</c>).</summary>
    private const int LockViolation = unchecked((int)0x80070021);

    /// <summary>
    /// Whether <paramref name="path"/> exists and cannot be opened for <paramref name="access"/> now.
    /// </summary>
    /// <remarks>
    /// Asks for read access with every sharing mode, so the check itself never gets in another program's way for more than
    /// the moment it takes. With <see cref="FileAccess.Read"/> the file is read to its end (a program may lock bytes and not
    /// the file), so use it for small files only; for a database ask for <see cref="FileAccess.ReadWrite"/>, which opens it
    /// and reads nothing.
    /// </remarks>
    /// <param name="path">The file.</param>
    /// <param name="access">What the caller needs: reading for a settings or key file, reading and writing for a database.</param>
    /// <returns><see langword="true"/> when the file is there but cannot be opened; <see langword="false"/> when it can, or does not exist.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    public static bool IsHeld(string path, FileAccess access = FileAccess.Read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            if (access == FileAccess.Read)
            {
                Span<byte> buffer = stackalloc byte[4096];
                while (stream.Read(buffer) > 0)
                {
                }
            }

            return false;
        }
        catch (Exception ex) when (IsHeldError(ex))
        {
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Deleted between the look and the open: missing, which is not held.
            return false;
        }
    }

    /// <summary>
    /// Whether an exception from opening or reading a file means "not now" (<see cref="IsHeld"/>): any I/O or access failure
    /// except that the file is not there.
    /// </summary>
    /// <param name="exception">What the file access threw.</param>
    /// <returns><see langword="true"/> when trying again later may work.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static bool IsHeldError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is UnauthorizedAccessException
            || (exception is IOException and not (FileNotFoundException or DirectoryNotFoundException));
    }

    /// <summary>
    /// Whether an exception says that another program has the file open or locked, as opposed to "access denied" or a drive
    /// that cannot read it: only the first kind ends by itself when that program is done.
    /// </summary>
    /// <param name="exception">What the file access threw.</param>
    /// <returns><see langword="true"/> for Windows' sharing and lock violations.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static bool IsSharingError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is IOException { HResult: SharingViolation or LockViolation };
    }

    /// <summary>
    /// Waits on this thread until a file is free, for code that runs before anything else of the app does (the checks before
    /// the single-instance lock, the installer's commands). The app itself waits without blocking its window thread
    /// (<c>AppController.StartWait.cs</c>).
    /// </summary>
    /// <param name="isHeld">Whether the file is still held; asked every <see cref="PollInterval"/>.</param>
    /// <param name="timeout">How long to wait at most, e.g. <see cref="StartWait"/>.</param>
    /// <returns><see langword="true"/> once the file is free; <see langword="false"/> when it was still held at the end.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isHeld"/> is <see langword="null"/>.</exception>
    public static bool Wait(Func<bool> isHeld, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(isHeld);
        var waited = Stopwatch.StartNew();
        while (isHeld())
        {
            var left = timeout - waited.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                return false;
            }

            Thread.Sleep(left < PollInterval ? left : PollInterval);
        }

        return true;
    }
}
