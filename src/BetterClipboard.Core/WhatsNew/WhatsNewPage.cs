using System.Buffers.Binary;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>A version with everything the What's new window draws: its words, and where each of its pictures lies on this PC.</summary>
/// <param name="Release">The words and the scenes.</param>
/// <param name="Pictures">The pictures by the names the scenes use; one whose file is missing is not here.</param>
/// <param name="MissingPictures">
/// How many pictures a scene names and no file holds: a damaged copy of the program. Their places stay empty, and the log says
/// how many; the words are all there.
/// </param>
public sealed record WhatsNewPage(WhatsNewRelease Release, IReadOnlyDictionary<string, WhatsNewPicture> Pictures, int MissingPictures);

/// <summary>A picture file beside the program.</summary>
/// <param name="File">Its full path.</param>
/// <param name="Width">Its width as the scenes count it, in the pixels of a screen at 100 %.</param>
/// <param name="Height">Its height, counted the same way.</param>
/// <param name="PixelWidth">Its width in the file: more than <paramref name="Width"/> where it was taken on a finer screen.</param>
/// <param name="Over">
/// The full path of what the reader's language changes in it: a picture of the same size, transparent wherever the two are alike, to
/// be laid over <paramref name="File"/> before either is scaled; <see langword="null"/> when the file is the whole picture. Shown
/// without it, the picture is the English one.
/// </param>
public sealed record WhatsNewPicture(string File, double Width, double Height, int PixelWidth, string? Over = null)
{
    /// <summary>
    /// How many pixels wide to decode the picture for the size it is drawn at. Decoded larger, Windows would shrink it while
    /// drawing, without smoothing the letters in it, and it would take several times the memory; decoded smaller it is blurred.
    /// </summary>
    /// <param name="scale">The size it is drawn at, a multiple of <see cref="Width"/>.</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <returns>The width, at least 1 and never more than the file has.</returns>
    public int DecodeWidth(double scale, double pixelScale) =>
        (int)Math.Clamp(Math.Ceiling((Width * scale * pixelScale) - 0.01), 1, Math.Max(1, PixelWidth));
}

/// <summary>Finds a version's picture files.</summary>
internal static class WhatsNewPictureFiles
{
    /// <summary>A PNG file's first bytes: its signature, then its first chunk with the size at 16 and 20.</summary>
    private const int HeaderLength = 24;

    /// <summary>Finds the pictures of a version, in the reader's language where there is one.</summary>
    /// <param name="version">The version.</param>
    /// <param name="sizes">The pictures' sizes as the scenes count them, by name.</param>
    /// <param name="languageTag">The interface language's tag.</param>
    /// <param name="programFolder">The folder of the running program.</param>
    /// <returns>The pictures found, by name.</returns>
    public static Dictionary<string, WhatsNewPicture> Find(
        SemanticVersion version,
        IReadOnlyDictionary<string, IReadOnlyList<double>> sizes,
        string languageTag,
        string programFolder)
    {
        var found = new Dictionary<string, WhatsNewPicture>(StringComparer.Ordinal);
        foreach (var (name, size) in sizes)
        {
            foreach (string relative in WhatsNewCatalog.PictureFiles(version, name, languageTag))
            {
                string file = InFolder(relative);
                if (ReadSize(file) is { } pixels)
                {
                    // Only over the English picture, and only in its size: anything else belongs to another picture, and the English
                    // words are better than a mixture of both.
                    string over = InFolder(WhatsNewCatalog.PictureOverlay(version, name, languageTag));
                    bool isEnglish = relative == WhatsNewCatalog.PictureFiles(version, name, string.Empty)[0];
                    found[name] = new WhatsNewPicture(file, size[0], size[1], pixels.Width, isEnglish && ReadSize(over) == pixels ? over : null);
                    break;
                }
            }
        }

        return found;

        string InFolder(string relative) => Path.Combine(programFolder, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Reads a PNG file's size from its header.</summary>
    /// <param name="file">The file.</param>
    /// <returns>Width and height in pixels; <see langword="null"/> when there is no such file, or it is no PNG, or cannot be read.</returns>
    internal static (int Width, int Height)? ReadSize(string file)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.ReadExactly(header);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not there (the usual case for a language without pictures of its own), cut off, or held by a virus scanner:
            // the next candidate is tried, and at worst one picture's place stays empty.
            return null;
        }

        if (!header[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return null;
        }

        int width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        int height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        return width > 0 && height > 0 ? (width, height) : null;
    }
}
