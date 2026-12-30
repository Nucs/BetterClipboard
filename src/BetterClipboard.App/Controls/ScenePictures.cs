using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Imaging;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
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
/// <b>In another language</b> most pictures are the English ones with that language's changes laid over them
/// (<see cref="WhatsNewPicture.Over"/>). They are put together here, so nothing that draws knows of two files.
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

    /// <summary>
    /// Lets a few pictures at a time be put together from two files. A page asks for all of its pictures at once, and each has some
    /// 15 MB of pixels in hand while its turn lasts: together they would take several hundred MB for a moment.
    /// </summary>
    private static readonly SemaphoreSlim Together = new(4);

    private readonly IReadOnlyDictionary<string, WhatsNewPicture> files;
    private readonly Dictionary<string, List<(int Width, Task<ImageSource?> Bitmap)>> decoded = new(StringComparer.Ordinal);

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

    /// <summary>The size to draw a picture in, pixel for pixel as it is decoded for a scale (<see cref="WhatsNewPicture.DrawnSize"/>).</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="scale">Its size as drawn, a multiple of <see cref="SizeOf"/>.</param>
    /// <returns>Width and height before the scale; 0 for a picture whose file is missing.</returns>
    public (double Width, double Height) DrawnSize(string name, double scale) =>
        files.TryGetValue(name, out var file) ? file.DrawnSize(scale, PixelScale) : (0, 0);

    /// <summary>Moves a place to the nearest whole pixel of the screen: a picture between two pixels is drawn blurred.</summary>
    /// <param name="place">The place in DIPs.</param>
    /// <returns>The nearest place on a pixel's edge.</returns>
    public double Snap(double place) => Math.Round(place * PixelScale) / PixelScale;

    /// <summary>A picture for the size it is drawn at.</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="scale">Its size as drawn, a multiple of <see cref="SizeOf"/>.</param>
    /// <returns>The picture, once it is there; <see langword="null"/> when its file is missing or damaged. Never faults.</returns>
    public Task<ImageSource?> GetAsync(string name, double scale)
    {
        if (!files.TryGetValue(name, out var file))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        if (!decoded.TryGetValue(name, out var made))
        {
            decoded[name] = made = [];
        }

        var (width, height) = file.DecodeSize(scale, PixelScale);
        foreach (var (have, bitmap) in made)
        {
            if (have >= width && have <= width * Shared)
            {
                return bitmap;
            }
        }

        var task = DecodeAsync(file, width, height);
        made.Add((width, task));
        return task;
    }

    /// <summary>
    /// Forgets what is decoded, before the pictures are asked for in another size (the window was resized): those that show stay
    /// until their successors are there, the rest is given back.
    /// </summary>
    public void Forget() => decoded.Clear();

    /// <summary>Reads and decodes a picture, with what the reader's language changes in it.</summary>
    /// <param name="file">Its files.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <param name="height">How many pixels high.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged).</returns>
    private static async Task<ImageSource?> DecodeAsync(WhatsNewPicture file, int width, int height)
    {
        if (file.Over is { } over)
        {
            try
            {
                // Never disposed: WinUI keeps the bitmap and draws from it again when the picture comes back into the window, which every scene
                // of a story does once a round, or when the graphics device was lost. With a disposed one the app ended (0xC000027B) in
                // the first story's second round. The bitmap goes with the source that holds it.
                var together = await Task.Run(() => PutTogetherAsync(file.File, over, width, height)).ConfigureAwait(true);
                var source = new SoftwareBitmapSource();
                await source.SetBitmapAsync(together);
                return source;
            }
            catch (Exception ex)
            {
                // The English picture then: its words are better than an empty place.
                AppLog.Warn($"What's new: {Path.GetFileName(over)} could not be laid over the English picture, which shows alone ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        return await DecodeWholeAsync(file, width, height).ConfigureAwait(true);
    }

    /// <summary>
    /// Puts a picture together from its two files, in its turn (<see cref="Together"/>). Runs on the thread pool from beginning to end: the
    /// UI thread is busy making the page then, and every turn that passed through it made the window wait.
    /// </summary>
    /// <param name="english">The English picture's file.</param>
    /// <param name="over">The file with the language's changes.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <param name="height">How many pixels high.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="Exception">A file cannot be read or is damaged, or the two do not belong together.</exception>
    private static async Task<SoftwareBitmap> PutTogetherAsync(string english, string over, int width, int height)
    {
        await Together.WaitAsync().ConfigureAwait(false);
        try
        {
            byte[] below = await File.ReadAllBytesAsync(english).ConfigureAwait(false);
            byte[] above = await File.ReadAllBytesAsync(over).ConfigureAwait(false);
            return await ImageCodec.LayOverAsync(below, above, width, height, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Together.Release();
        }
    }

    /// <summary>Reads and decodes a picture that is one file.</summary>
    /// <param name="file">Its file.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <param name="height">How many pixels high.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged).</returns>
    private static async Task<ImageSource?> DecodeWholeAsync(WhatsNewPicture file, int width, int height)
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
                // Left at 0 for the file's own size, which needs no scaling and no smoothing. The height too: left to itself, it follows from
                // the rounded width and can be a row off (WhatsNewPicture.DecodeSize).
                bitmap.DecodePixelWidth = width;
                bitmap.DecodePixelHeight = height;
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
