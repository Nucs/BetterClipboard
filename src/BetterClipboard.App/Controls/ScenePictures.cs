using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The pictures of one version in the What's new window (CLAUDE.md §2.96), decoded for the size they are drawn at: a tile gets a
/// small one, the story below it a large one, and two places of about the same size share one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not one decoded picture for all.</b> WinUI shrinks a bitmap while drawing without smoothing it, so the letters of a
/// panel drawn at half its size break up. Windows' own decoder smooths, and a small picture decoded small also takes a fraction
/// of the memory.
/// </para>
/// <para>
/// Lives as long as its version's page and is given up with it; nothing else holds the bitmaps. UI thread only (the files are read
/// off it).
/// </para>
/// </remarks>
internal sealed class ScenePictures
{
    /// <summary>How much larger than needed a decoded picture may be and still serve: less is not worth a second one.</summary>
    private const double Shared = 1.2;

    private readonly IReadOnlyDictionary<string, WhatsNewPicture> files;
    private readonly Dictionary<string, List<(int Width, Task<BitmapImage?> Bitmap)>> decoded = new(StringComparer.Ordinal);

    /// <summary>Makes the pictures of a page; nothing is read before the first one is asked for.</summary>
    /// <param name="files">The page's picture files (<see cref="WhatsNewPage.Pictures"/>).</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is <see langword="null"/>.</exception>
    public ScenePictures(IReadOnlyDictionary<string, WhatsNewPicture> files, double pixelScale)
    {
        ArgumentNullException.ThrowIfNull(files);
        this.files = files;
        PixelScale = pixelScale;
    }

    /// <summary>
    /// The screen's pixels per DIP. Whoever changes it (the window went to another screen) asks for the pictures anew: the ones
    /// there stay as they are.
    /// </summary>
    public double PixelScale { get; set; }

    /// <summary>A picture's size as its scenes count it.</summary>
    /// <param name="name">The picture's name.</param>
    /// <returns>Width and height in DIPs; 0 for a picture whose file is missing.</returns>
    public (double Width, double Height) SizeOf(string name) => files.TryGetValue(name, out var file) ? (file.Width, file.Height) : (0, 0);

    /// <summary>Moves a place to the nearest whole pixel of the screen: a picture between two pixels is drawn blurred.</summary>
    /// <param name="place">The place in DIPs.</param>
    /// <returns>The nearest place on a pixel's edge.</returns>
    public double Snap(double place) => Math.Round(place * PixelScale) / PixelScale;

    /// <summary>A picture for the size it is drawn at.</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="scale">Its size as drawn, a multiple of <see cref="SizeOf"/>.</param>
    /// <returns>The picture, once it is there; <see langword="null"/> when its file is missing or damaged. Never faults.</returns>
    public Task<BitmapImage?> GetAsync(string name, double scale)
    {
        if (!files.TryGetValue(name, out var file))
        {
            return Task.FromResult<BitmapImage?>(null);
        }

        if (!decoded.TryGetValue(name, out var made))
        {
            decoded[name] = made = [];
        }

        int width = file.DecodeWidth(scale, PixelScale);
        foreach (var (have, bitmap) in made)
        {
            if (have >= width && have <= width * Shared)
            {
                return bitmap;
            }
        }

        var task = DecodeAsync(file, width);
        made.Add((width, task));
        return task;
    }

    /// <summary>
    /// Forgets what is decoded, before the pictures are asked for in another size (the window was resized): those that show stay
    /// until their successors are there, the rest is given back.
    /// </summary>
    public void Forget() => decoded.Clear();

    /// <summary>Reads and decodes a picture.</summary>
    /// <param name="file">Its file.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged).</returns>
    private static async Task<BitmapImage?> DecodeAsync(WhatsNewPicture file, int width)
    {
        try
        {
            byte[] bytes = await Task.Run(() => File.ReadAllBytes(file.File)).ConfigureAwait(true);
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            if (width < file.PixelWidth)
            {
                // Left at 0 for the file's own size, which needs no scaling and no smoothing.
                bitmap.DecodePixelWidth = width;
            }

            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception ex)
        {
            // One picture less in a window that only shows news: its place stays empty, everything else goes on. The name is the
            // program's own, no user's.
            AppLog.Warn($"What's new: the picture {Path.GetFileName(file.File)} could not be shown ({ex.GetType().Name}: {ex.Message}).");
            return null;
        }
    }
}
