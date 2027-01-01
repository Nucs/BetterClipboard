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
/// small one, the story below it a large one, and only two places of the very same size share one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not one decoded picture for all.</b> WinUI shrinks a bitmap while drawing without smoothing it, so the letters of a
/// panel drawn at half its size break up. Windows' own decoder smooths, and a small picture decoded small also takes a fraction
/// of the memory.
/// </para>
/// <para>
/// <b>What lies on a surface with others</b>, as all of a recording does, is made for the very pixels it falls on
/// (<see cref="PlaceOn"/>): its place is no whole pixel at most sizes, and moved to one it would not fit onto what is under it.
/// </para>
/// <para>
/// <b>In another language</b> most pictures are the English ones with that language's changes laid over them
/// (<see cref="WhatsNewPicture.Over"/>). They are put together here, so nothing that draws knows of two files.
/// </para>
/// <para>
/// Lives as long as its version's page and is given up with it; nothing else holds the bitmaps. UI thread only (the files are read
/// off it).
/// </para>
/// <para>
/// <b>What is still being made when the window closes</b> is left where it is. At the app's exit WinUI is gone a moment later, every step
/// with it fails then, and a warning about a picture nobody looks at stood in the log (one of some forty exits right after a press of
/// the language button, 2026-12-31).
/// </para>
/// </remarks>
internal sealed class ScenePictures
{
    /// <summary>
    /// Lets a few pictures at a time be made in their files' own size: put together from two of them, or made for the pixels they fall on. A
    /// page asks for all of its pictures at once, and each has some 15 MB of pixels in hand while its turn lasts: together they would take
    /// several hundred MB for a moment.
    /// </summary>
    private static readonly SemaphoreSlim Together = new(4);

    private readonly IReadOnlyDictionary<string, WhatsNewPicture> files;
    private readonly CancellationToken closed;

    /// <summary>
    /// The pictures that stand alone, by the size they are decoded to. Until 2026-12-30 one up to a fifth larger than needed served too: at a
    /// quarter of all window widths a tile or its story was drawn from the other's, and its letters were soft.
    /// </summary>
    private readonly Dictionary<(string Name, int Width, int Height), Task<ImageSource?>> decoded = [];

    /// <summary>The pictures made for a place: a tile and its story share one where both draw the surface in the same size.</summary>
    private readonly Dictionary<(string Name, PixelPlace Place), Task<ImageSource?>> placed = [];

    /// <summary>Makes the pictures of a page; nothing is read before the first one is asked for.</summary>
    /// <param name="files">The page's picture files (<see cref="WhatsNewPage.Pictures"/>).</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <param name="closed">
    /// Cancelled when the window closes. The window's own, not the page's: a page that was given up before has pictures on their way too.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="files"/> is <see langword="null"/>.</exception>
    public ScenePictures(IReadOnlyDictionary<string, WhatsNewPicture> files, double pixelScale, CancellationToken closed)
    {
        ArgumentNullException.ThrowIfNull(files);
        this.files = files;
        this.closed = closed;
        PixelScale = pixelScale;
    }

    /// <summary>Whether the window has closed: from then on no element is touched any more, not even with a picture that is ready.</summary>
    public bool IsClosed => closed.IsCancellationRequested;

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

    /// <summary>The screen's pixels a picture falls on that lies on a surface among others (<see cref="WhatsNewPicture.PlaceOn"/>).</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="x">Its left edge on the surface.</param>
    /// <param name="y">Its upper edge.</param>
    /// <param name="scale">The size the surface is drawn at, a multiple of its own.</param>
    /// <returns>
    /// The place to ask <see cref="GetAsync(string, PixelPlace)"/> with; <see langword="null"/> where the picture is drawn as its file has it
    /// (<see cref="GetAsync(string, double)"/>), and for one whose file is missing.
    /// </returns>
    public PixelPlace? PlaceOn(string name, double x, double y, double scale) =>
        files.TryGetValue(name, out var file) ? file.PlaceOn(x, y, scale, PixelScale) : null;

    /// <summary>Moves a place to the nearest whole pixel of the screen: a picture between two pixels is drawn blurred.</summary>
    /// <param name="place">The place in DIPs.</param>
    /// <returns>The nearest place on a pixel's edge.</returns>
    public double Snap(double place) => Math.Round(place * PixelScale) / PixelScale;

    /// <summary>A picture for the size it is drawn at.</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="scale">Its size as drawn, a multiple of <see cref="SizeOf"/>.</param>
    /// <returns>
    /// The picture, once it is there; <see langword="null"/> when its file is missing or damaged, or when the window has closed. Never faults.
    /// </returns>
    public Task<ImageSource?> GetAsync(string name, double scale)
    {
        if (!files.TryGetValue(name, out var file))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var (width, height) = file.DecodeSize(scale, PixelScale);
        if (!decoded.TryGetValue((name, width, height), out var made))
        {
            decoded[(name, width, height)] = made = DecodeAsync(file, width, height);
        }

        return made;
    }

    /// <summary>A picture for the pixels it falls on, on a surface among others.</summary>
    /// <param name="name">The picture's name.</param>
    /// <param name="place">The pixels (<see cref="PlaceOn"/>).</param>
    /// <returns>
    /// The picture, once it is there; <see langword="null"/> when its file is missing or damaged, or when the window has closed. Never faults.
    /// </returns>
    public Task<ImageSource?> GetAsync(string name, PixelPlace place)
    {
        if (!files.TryGetValue(name, out var file))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        if (!placed.TryGetValue((name, place), out var made))
        {
            placed[(name, place)] = made = MakeAsync(file, place);
        }

        return made;
    }

    /// <summary>
    /// Forgets what is decoded, before the pictures are asked for in another size (the window was resized): those that show stay
    /// until their successors are there, the rest is given back.
    /// </summary>
    public void Forget()
    {
        decoded.Clear();
        placed.Clear();
    }

    /// <summary>Reads and decodes a picture, with what the reader's language changes in it.</summary>
    /// <param name="file">Its files.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <param name="height">How many pixels high.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged) or the window has closed.</returns>
    private async Task<ImageSource?> DecodeAsync(WhatsNewPicture file, int width, int height)
    {
        if (file.Over is { } over)
        {
            try
            {
                return await ShownAsync(() => InTurnAsync(
                    file.File, over, (below, above) => ImageCodec.LayOverAsync(below, above!, width, height, closed))).ConfigureAwait(true);
            }
            catch (Exception) when (IsClosed)
            {
                return null;
            }
            catch (Exception ex)
            {
                // The English picture then: its words are better than an empty place.
                AppLog.Warn($"What's new: {Path.GetFileName(over)} could not be laid over the English picture, which shows alone ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        return await DecodeWholeAsync(file, width, height).ConfigureAwait(true);
    }

    /// <summary>Reads a picture and makes it for the pixels it falls on, with what the reader's language changes in it.</summary>
    /// <param name="file">Its files.</param>
    /// <param name="place">The pixels.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged) or the window has closed.</returns>
    private async Task<ImageSource?> MakeAsync(WhatsNewPicture file, PixelPlace place)
    {
        try
        {
            return await ShownAsync(() => InTurnAsync(file.File, file.Over, Make)).ConfigureAwait(true);
        }
        catch (Exception) when (IsClosed)
        {
            return null;
        }
        catch (Exception ex) when (file.Over is not null)
        {
            // The English picture then: its words are better than an empty place.
            AppLog.Warn($"What's new: {Path.GetFileName(file.Over)} could not be laid over the English picture, which shows alone ({ex.GetType().Name}: {ex.Message}).");
        }
        catch (Exception ex)
        {
            LogMissing(file, ex);
            return null;
        }

        try
        {
            return await ShownAsync(() => InTurnAsync(file.File, null, Make)).ConfigureAwait(true);
        }
        catch (Exception) when (IsClosed)
        {
            return null;
        }
        catch (Exception ex)
        {
            LogMissing(file, ex);
            return null;
        }

        Task<SoftwareBitmap> Make(byte[] below, byte[]? above) => ImageCodec.SampleAsync(below, above, place, closed);
    }

    /// <summary>Has pixels made on the thread pool and gives them to an element's source.</summary>
    /// <param name="make">Makes them. Runs on the thread pool from beginning to end: the UI thread is busy making the page then, and every
    /// step that passed through it made the window wait.</param>
    /// <returns>The source, ready to be drawn.</returns>
    /// <exception cref="OperationCanceledException">The window has closed meanwhile.</exception>
    /// <exception cref="Exception">Whatever <paramref name="make"/> throws.</exception>
    private async Task<ImageSource> ShownAsync(Func<Task<SoftwareBitmap>> make)
    {
        // Never disposed: WinUI keeps the bitmap and draws from it again when the picture comes back into the window, which every scene of a
        // story does once a round, or when the graphics device was lost. With a disposed one the app ended (0xC000027B) in the first
        // story's second round. The bitmap goes with the source that holds it.
        var bitmap = await Task.Run(make, closed).ConfigureAwait(true);

        // Not one more step with WinUI after the window's end.
        closed.ThrowIfCancellationRequested();
        var source = new SoftwareBitmapSource();
        await source.SetBitmapAsync(bitmap);
        return source;
    }

    /// <summary>Reads a picture's files and has it made, in its turn (<see cref="Together"/>).</summary>
    /// <param name="english">The picture's file.</param>
    /// <param name="over">The file with the language's changes; <see langword="null"/> for none.</param>
    /// <param name="make">Makes the picture from the two files' bytes.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="OperationCanceledException">The window has closed meanwhile.</exception>
    /// <exception cref="Exception">A file cannot be read or is damaged, or the two do not belong together.</exception>
    private async Task<SoftwareBitmap> InTurnAsync(string english, string? over, Func<byte[], byte[]?, Task<SoftwareBitmap>> make)
    {
        await Together.WaitAsync(closed).ConfigureAwait(false);
        try
        {
            byte[] below = await File.ReadAllBytesAsync(english, closed).ConfigureAwait(false);
            byte[]? above = over is null ? null : await File.ReadAllBytesAsync(over, closed).ConfigureAwait(false);
            return await make(below, above).ConfigureAwait(false);
        }
        finally
        {
            Together.Release();
        }
    }

    /// <summary>
    /// Says in the log which picture is missing: one less in a window that only shows news. Its place stays empty, everything else goes on.
    /// </summary>
    /// <param name="file">The picture. Its name is the program's own, no user's.</param>
    /// <param name="ex">Why it cannot be shown.</param>
    private static void LogMissing(WhatsNewPicture file, Exception ex) =>
        AppLog.Warn($"What's new: the picture {Path.GetFileName(file.File)} could not be shown ({ex.GetType().Name}: {ex.Message}).");

    /// <summary>Reads and decodes a picture that is one file.</summary>
    /// <param name="file">Its file.</param>
    /// <param name="width">How many pixels wide.</param>
    /// <param name="height">How many pixels high.</param>
    /// <returns>The picture, or <see langword="null"/> when that failed (logged) or the window has closed.</returns>
    private async Task<ImageSource?> DecodeWholeAsync(WhatsNewPicture file, int width, int height)
    {
        try
        {
            byte[] bytes = await Task.Run(() => File.ReadAllBytes(file.File), closed).ConfigureAwait(true);
            closed.ThrowIfCancellationRequested();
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
        catch (Exception) when (IsClosed)
        {
            return null;
        }
        catch (Exception ex)
        {
            LogMissing(file, ex);
            return null;
        }
    }
}
