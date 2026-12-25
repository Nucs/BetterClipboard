using BetterClipboard.Core.Integrations;

namespace BetterClipboard.Windows.Integrations;

/// <summary>
/// Reads a screenshot's file while others may still write to it, and tells whether it is all there: for ShareX's watcher and
/// that of Windows' own tools alike.
/// </summary>
/// <remarks>
/// <para>
/// <b>Never in anybody's way.</b> The file is opened with every sharing mode, so its writer can close and reopen it (WinRT's
/// StorageFile does), a program ShareX runs on a new screenshot can change it, and it can be renamed or deleted, all while it
/// is read. Denying writes would say for sure that nobody writes, at the price of making that program fail: ShareX's watcher
/// did so until 2026-12-23.
/// </para>
/// <para>
/// <b>So the bytes have to tell</b> (<see cref="WindowsScreenshots.LooksComplete"/>): PNG, JPEG, GIF and BMP say where they
/// end. For the few formats that do not (TIFF, WebP, JPEG XR), the file must have held still for a moment, and then nobody may
/// have it open for writing. That is asked by opening it for an instant in the way that does deny writing: only for these,
/// and never while the file is read.
/// </para>
/// </remarks>
internal static class ScreenshotReader
{
    /// <summary>Reads a file and says whether it is all there.</summary>
    /// <param name="info">The file, which exists, as it was a moment ago; refreshed by the reading.</param>
    /// <param name="turn">Its turn; remembers from one try to the next since when the file holds still.</param>
    /// <param name="still">How long a file in a format without an end marker must hold still.</param>
    /// <param name="token">Ends the reading.</param>
    /// <returns>
    /// The bytes, with a look that has the version they are of (<see cref="ScreenshotOutcome.Ready"/>, content included); or
    /// <see langword="null"/>, with the look that says why the file does not count yet.
    /// </returns>
    /// <exception cref="OperationCanceledException">The watcher is shutting down.</exception>
    public static async Task<(byte[]? Bytes, ScreenshotLook Look)> ReadAsync(FileInfo info, PathTurn turn, TimeSpan still, CancellationToken token)
    {
        var stamp = FileStamp.Of(info);
        if (stamp.Length == 0)
        {
            return (null, new ScreenshotLook(ScreenshotOutcome.Incomplete, stamp, Why: "empty file"));
        }

        byte[] bytes;
        try
        {
            bytes = await ReadSharedAsync(turn.Path, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A program that lets nobody read it meanwhile: its writer, a scanner, a backup.
            return (null, new ScreenshotLook(ScreenshotOutcome.Locked, stamp, Why: ex.GetType().Name));
        }

        // Nobody was kept out while it was read: the bytes count only if the file is as it was before. A version saved
        // meanwhile must not be taken for the one that was read, or its own event would find it dealt with.
        info.Refresh();
        if (!info.Exists || FileStamp.Of(info) != stamp || bytes.LongLength != stamp.Length)
        {
            return (null, new ScreenshotLook(ScreenshotOutcome.Incomplete, stamp, Why: "still changing"));
        }

        return IsAllThere(bytes, stamp, turn, still)
            ? (bytes, new ScreenshotLook(ScreenshotOutcome.Ready, stamp.WithContent(bytes)))
            : (null, new ScreenshotLook(ScreenshotOutcome.Incomplete, stamp, Why: "incomplete file"));
    }

    /// <summary>Whether a file is all there: by its own end marker, or because it stopped changing and nobody writes to it.</summary>
    /// <param name="bytes">The file as read.</param>
    /// <param name="stamp">Its version.</param>
    /// <param name="turn">Its turn.</param>
    /// <param name="still">How long it must hold still when its format has no end marker.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsAllThere(byte[] bytes, FileStamp stamp, PathTurn turn, TimeSpan still)
    {
        if (WindowsScreenshots.LooksComplete(bytes, turn.Path) is { } told)
        {
            return told;
        }

        // No end marker in this format: complete once size and write time stop changing, and its writer has let go.
        var notes = ScreenshotNotes.Of(turn);
        if (notes.Shape is { } seen && seen.Stamp == stamp)
        {
            return turn.Waited - seen.Since >= still && !IsBeingWritten(turn.Path);
        }

        notes.Shape = (stamp, turn.Waited);
        return false;
    }

    /// <summary>
    /// Whether a program has the file open for writing right now. Asked by opening it once in a way that denies writing, and
    /// closing it at once: only for a file that has been quiet for a while.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Whether one does; also when nobody can tell.</returns>
    private static bool IsBeingWritten(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Reads a whole file while granting every sharing mode, so a writer that has it open — or opens it now — is never
    /// refused because of this read.
    /// </summary>
    /// <param name="path">File.</param>
    /// <param name="token">Ends the read.</param>
    /// <returns>Its bytes as of the read.</returns>
    /// <exception cref="IOException">The file is held without any sharing, or vanished during the read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access is denied.</exception>
    /// <exception cref="OperationCanceledException">The watcher is shutting down.</exception>
    private static async Task<byte[]> ReadSharedAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.Asynchronous | FileOptions.SequentialScan);

        // The length can still grow while reading (a writer appending): copy what is there rather than a fixed count.
        using var copy = new MemoryStream(checked((int)Math.Min(stream.Length, int.MaxValue)));
        await stream.CopyToAsync(copy, token).ConfigureAwait(false);
        return copy.ToArray();
    }
}
