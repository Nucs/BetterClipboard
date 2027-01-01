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
    /// What a picture may lack at an edge or reach beyond it, in the screen's pixels, before that counts: a hundredth of a pixel is nothing
    /// anybody sees, and the numbers' own rounding would add a column for it.
    /// </summary>
    private const double Sliver = 0.01;

    /// <summary>
    /// How many pixels to decode the picture to for the size it is drawn at: the nearest whole ones, each way by itself. Decoded larger,
    /// Windows would shrink it while drawing, without smoothing the letters in it, and it would take several times the memory; decoded
    /// smaller it is blurred.
    /// </summary>
    /// <remarks>
    /// A height that follows from the rounded width, as decoders take it by themselves, can be a whole row off: 1,191 rows for a place of
    /// 1,190 at 125 %, and halfway down every letter lies between two rows of the screen.
    /// </remarks>
    /// <param name="scale">The size it is drawn at, a multiple of <see cref="Width"/>.</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <returns>Width and height, at least 1 and never more than the file has.</returns>
    public (int Width, int Height) DecodeSize(double scale, double pixelScale)
    {
        int fileWidth = Math.Max(1, PixelWidth);
        int fileHeight = Math.Max(1, (int)Math.Round(Height * fileWidth / Width));
        double pixels = Math.Max(0, scale * pixelScale);
        double width = Math.Round(Width * pixels, MidpointRounding.AwayFromZero);

        // From the file's own width on it is taken as it is: nothing to scale, nothing to smooth.
        return width >= fileWidth
            ? (fileWidth, fileHeight)
            : ((int)Math.Max(1, width), (int)Math.Clamp(Math.Round(Height * pixels, MidpointRounding.AwayFromZero), 1, fileHeight));
    }

    /// <summary>
    /// The size to draw the decoded picture in so that each of its pixels is one of the screen's: its own size but for less than a
    /// pixel, because a picture is decoded to whole ones. In its own size a tile's picture of 531 rows is squeezed into 530.5, and its
    /// letters get softer from row to row. For a picture that stands alone; one that has to fit onto another has <see cref="PlaceOn"/>.
    /// </summary>
    /// <param name="scale">The size it is drawn at, a multiple of <see cref="Width"/>.</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <returns>
    /// Width and height as the scenes count them, before the scale. The picture's own size where its file has no more pixels than the
    /// screen takes: then nothing is scaled down, or it is enlarged and soft anyway.
    /// </returns>
    public (double Width, double Height) DrawnSize(double scale, double pixelScale)
    {
        var (width, height) = DecodeSize(scale, pixelScale);
        double pixels = scale * pixelScale;
        return pixels <= 0 || width >= PixelWidth ? (Width, Height) : (width / pixels, height / pixels);
    }

    /// <summary>
    /// The pixels of the screen the picture falls on when it lies on a surface among others, wherever that is: drawn on them, made by
    /// <see cref="PictureSampler"/>, it is sharp and fits onto what lies under it. As long as the surface itself begins on a whole pixel, which
    /// is where a stage puts it while it stands.
    /// </summary>
    /// <param name="x">Its left edge on the surface, in the surface's pixels.</param>
    /// <param name="y">Its upper edge.</param>
    /// <param name="scale">The size the surface is drawn at, a multiple of its own.</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <returns>
    /// The place; <see langword="null"/> where the file has no more pixels than the screen takes. Then there is nothing to make smaller, and
    /// the picture is drawn as it is: at 200 % and in its own size each of its pixels is one of the screen's anyway, and enlarged it is soft
    /// wherever it lies.
    /// </returns>
    public PixelPlace? PlaceOn(double x, double y, double scale, double pixelScale)
    {
        double pixels = scale * pixelScale;
        if (pixels <= 0 || Width <= 0 || Height <= 0)
        {
            return null;
        }

        int fileHeight = Math.Max(1, (int)Math.Round(Height * PixelWidth / Width));
        double stepX = PixelWidth / (Width * pixels);
        double stepY = fileHeight / (Height * pixels);
        if (stepX <= 1 || stepY <= 1)
        {
            return null;
        }

        var (left, width) = Covered(x * pixels, (x + Width) * pixels);
        var (top, height) = Covered(y * pixels, (y + Height) * pixels);
        return new PixelPlace(left, top, width, height, (left - (x * pixels)) * stepX, (top - (y * pixels)) * stepY, stepX, stepY);

        // Every pixel it touches: one more at each side at most, which shows what the picture has at its edge.
        static (int First, int Count) Covered(double from, double to)
        {
            int first = (int)Math.Floor(from + Sliver);
            return (first, Math.Max(1, (int)Math.Ceiling(to - Sliver) - first));
        }
    }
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
