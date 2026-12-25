using System.Text;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Windows.Packaging;

/// <summary>
/// The two files the Microsoft Store edition's update switch leaves for the next BetterClipboard (CLAUDE.md §2.47): the
/// marker the helper's File Explorer fallback writes (<see cref="StoreUpdateMarker"/>), and the helper's own log
/// (<see cref="StoreUpdateSwitch.LogFileName"/>). Each is taken once: read, then deleted. Neither method throws for a file
/// that is missing, held or unreadable, since both run during a start, where a failure would cost more than the file is
/// worth.
/// </summary>
public static class StoreUpdateFiles
{
    /// <summary>
    /// How much of the helper's log is read at most, from its end: a whole attempt writes about 2 KB, so this holds the
    /// last <see cref="StoreUpdateRestart.MaxLogLines"/> lines of any helper, and a start never reads megabytes of a log that
    /// grew over many attempts nobody took.
    /// </summary>
    public const int MaxLogBytes = 256 * 1024;

    /// <summary>
    /// Takes the marker: reads its arguments (<see cref="StoreUpdateMarker.TryRead"/>), then deletes the file, so the next
    /// start without arguments (the user's own, from the Start menu) is a plain start again.
    /// </summary>
    /// <param name="path">The marker's path (<see cref="StoreUpdateMarker.FileName"/> in the data folder).</param>
    /// <param name="nowUtc">The current time (UTC), against which the marker's age is judged.</param>
    /// <returns>The arguments to start with, or <see langword="null"/> for no marker, a stale or invalid one, or one that
    /// could not be read.</returns>
    /// <remarks>
    /// <para>
    /// <b>Deleted once read, whatever it held:</b> a stale or invalid marker would never count again, so it goes too. A
    /// file that could not be read (another process holds it without sharing) stays; it ages out within
    /// <see cref="StoreUpdateMarker.MaxAge"/> anyway.
    /// </para>
    /// <para>
    /// <b>Size first:</b> a valid marker is ASCII, so a file of more bytes than <see cref="StoreUpdateMarker.MaxLength"/>
    /// characters is none; it is deleted without being read.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string>? TakeMarker(string path, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(path);
        string? text = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length <= StoreUpdateMarker.MaxLength)
            {
                using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false);
                text = reader.ReadToEnd();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Missing (FileNotFoundException and DirectoryNotFoundException are IOExceptions), or held: no marker now.
            return null;
        }

        TryDelete(path);
        return StoreUpdateMarker.TryRead(text, nowUtc);
    }

    /// <summary>
    /// Takes the helper's log: reads its end (at most <see cref="MaxLogBytes"/>), deletes the file, and parses the lines
    /// (<see cref="StoreUpdateRestart.ParseLog"/>) for the app to log again.
    /// </summary>
    /// <param name="path">The log's path (<see cref="StoreUpdateSwitch.LogFileName"/> in the log folder).</param>
    /// <returns>The lines, oldest first; empty for no log, or one that could not be read (which then stays for the next
    /// start).</returns>
    /// <remarks>
    /// <b>Call it once the helper is done</b> (the app does: some seconds after a start, or after the helper of a switch that
    /// did not go has ended). A line the helper appended between the read and the delete would be lost: the helper writes
    /// each line by opening, appending and closing the file, so nothing here can hold it out.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<StoreUpdateLogLine> TakeHelperLog(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string text;
        bool startedMidFile;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, stream.Length - MaxLogBytes);
            startedMidFile = start > 0;
            stream.Seek(start, SeekOrigin.Begin);

            // Starting mid-file may split a character: its replacement lands in the first line, which ParseLog drops when told.
            using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        TryDelete(path);
        return StoreUpdateRestart.ParseLog(text, startedMidFile);
    }

    /// <summary>Deletes a file if it can; one that stays is read again by a later start, which costs nothing.</summary>
    /// <param name="path">The file.</param>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Held or protected: left for a later start.
        }
    }
}
