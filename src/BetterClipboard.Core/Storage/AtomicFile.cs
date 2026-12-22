using System.Text;

namespace BetterClipboard.Core.Storage;

/// <summary>
/// Writes a small file in one step: whoever opens it, and whatever happens to the PC, finds the old content or the new one,
/// never a part of either. For the files BetterClipboard cannot do without (<c>settings.json</c>, <c>history.key</c>).
/// </summary>
/// <remarks>
/// <para>
/// The content goes into a temporary file beside the target, is <b>flushed to the drive</b>, and then takes the target's
/// name. The flush is the part that is easily forgotten: Windows records a rename at once but writes the content later, so
/// a power cut in between leaves a file with the right name, the right length and nothing but zeros in it.
/// </para>
/// <para>
/// Costs about 3 ms on a solid-state drive (0.5 ms without the flush), which no user action here is close enough to feel.
/// Not for large files: the content is held in memory.
/// </para>
/// </remarks>
internal static class AtomicFile
{
    /// <summary>What the temporary file's name adds to the target's.</summary>
    private const string TemporarySuffix = ".tmp";

    /// <summary>Writes <paramref name="text"/> as UTF-8 without a byte order mark (see the class remarks).</summary>
    /// <param name="path">The target file; its folder must exist.</param>
    /// <param name="text">The whole new content.</param>
    /// <param name="overwrite">
    /// Whether an existing target is replaced. With <see langword="false"/> it is left alone and the write fails, which is
    /// what a file that must never be replaced by accident (a key) needs.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file could not be written, or the target is in use or exists already; the target is unchanged.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or the target is not writable; the target is unchanged.</exception>
    public static void WriteAllText(string path, string text, bool overwrite = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        WriteAllBytes(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text), overwrite);
    }

    /// <summary>Writes <paramref name="content"/> (see the class remarks).</summary>
    /// <param name="path">The target file; its folder must exist.</param>
    /// <param name="content">The whole new content.</param>
    /// <param name="overwrite">Whether an existing target is replaced (see <see cref="WriteAllText"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file could not be written, or the target is in use or exists already; the target is unchanged.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or the target is not writable; the target is unchanged.</exception>
    public static void WriteAllBytes(string path, byte[] content, bool overwrite = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);
        string temporary = path + TemporarySuffix;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The target is as it was; the temporary file would only lie around until the next write. It may be the very file
            // that could not be written, so a failure here says nothing new.
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }
}
