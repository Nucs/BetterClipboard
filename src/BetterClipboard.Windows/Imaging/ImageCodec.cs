using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Interop;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace BetterClipboard.Windows.Imaging;

/// <summary>
/// Image decoding/encoding on top of WinRT <c>Windows.Graphics.Imaging</c> (WIC under the hood): BMP, PNG,
/// JPEG, GIF, TIFF, HEIF (with the extension) etc.
/// </summary>
/// <remarks>
/// The WinRT imaging classes are agile, so these methods may run on any thread (the history worker uses
/// the thread pool). All decoding is done in memory; nothing is written to disk.
/// </remarks>
public static class ImageCodec
{
    /// <summary>
    /// Largest image (in pixels) whose full-resolution pixels are hashed for deduplication. Above it
    /// (e.g. 8K+ renders: 130+ MB of BGRA) the byte-based hash is kept to bound memory and CPU.
    /// </summary>
    public const long MaxPixelsForPixelHash = 40_000_000;

    /// <summary>
    /// Decodes an encoded image and produces its dimensions, a pixel-based dedupe hash and a PNG thumbnail
    /// that fits inside <paramref name="maxThumbnailWidth"/> × <paramref name="maxThumbnailHeight"/> (never upscaled).
    /// </summary>
    /// <param name="encoded">A complete image file (PNG, BMP, …).</param>
    /// <param name="maxThumbnailWidth">Thumbnail bounding width in pixels.</param>
    /// <param name="maxThumbnailHeight">Thumbnail bounding height in pixels.</param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>The analysis.</returns>
    /// <exception cref="Exception">WIC rejects the data (COMException with WINCODEC_ERR_* HRESULTs).</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<ImageAnalysis> AnalyzeAsync(byte[] encoded, uint maxThumbnailWidth, uint maxThumbnailHeight, CancellationToken cancellationToken)
    {
        using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        uint width = decoder.PixelWidth;
        uint height = decoder.PixelHeight;

        string? pixelHash = null;
        if ((long)width * height <= MaxPixelsForPixelHash)
        {
            // Straight alpha + sRGB so the same picture hashes identically whatever container it came in.
            var full = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
                .AsTask(cancellationToken).ConfigureAwait(false);
            pixelHash = ContentHasher.ForImagePixels((int)width, (int)height, full.DetachPixelData());
        }

        double scale = Math.Min(1.0, Math.Min((double)maxThumbnailWidth / width, (double)maxThumbnailHeight / height));
        uint thumbWidth = Math.Max(1, (uint)Math.Round(width * scale));
        uint thumbHeight = Math.Max(1, (uint)Math.Round(height * scale));

        var transform = new BitmapTransform
        {
            ScaledWidth = thumbWidth,
            ScaledHeight = thumbHeight,
            // Fant = high-quality downscaling (area averaging); the default nearest-neighbor would alias text in screenshots.
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken).ConfigureAwait(false);

        var png = await EncodePngAsync(pixels.DetachPixelData(), thumbWidth, thumbHeight, BitmapAlphaMode.Premultiplied, cancellationToken).ConfigureAwait(false);
        return new ImageAnalysis((int)width, (int)height, png, pixelHash);
    }

    /// <summary>
    /// Computes the content hash a picture file's entry would have: the pixel hash <see cref="AnalyzeAsync"/> gives (straight
    /// alpha, sRGB), or — for a picture too large to hash by pixels — the hash of the file's bytes, which is what a PNG file
    /// stored byte for byte hashes to. Nothing else is decoded (no thumbnail).
    /// </summary>
    /// <remarks>
    /// For the one-time search for the files of screenshots stored before BetterClipboard kept files: a candidate file is the
    /// entry's file exactly when this equals the entry's content hash. A picture over <see cref="MaxPixelsForPixelHash"/>
    /// that was not a PNG cannot be matched this way (its stored PNG is a re-encode), which only costs that file's path.
    /// </remarks>
    /// <param name="encoded">A complete image file.</param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>64-character lowercase hex SHA-256.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="encoded"/> is <see langword="null"/>.</exception>
    /// <exception cref="Exception">WIC rejects the data (COMException with WINCODEC_ERR_* HRESULTs).</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<string> ContentHashAsync(byte[] encoded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        uint width = decoder.PixelWidth;
        uint height = decoder.PixelHeight;
        if ((long)width * height > MaxPixelsForPixelHash)
        {
            return ContentHasher.ForImage(encoded);
        }

        // The same decode as AnalyzeAsync's pixel hash, or the two would never agree.
        var full = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken).ConfigureAwait(false);
        return ContentHasher.ForImagePixels((int)width, (int)height, full.DetachPixelData());
    }

    /// <summary>
    /// Converts any encoded image (e.g. the bitmap stream of a Windows history item) into the clipboard
    /// formats BetterClipboard stores for images: <c>PNG</c> (lossless, alpha) followed by <c>CF_DIBV5</c>
    /// (what classic Win32 apps paste).
    /// </summary>
    /// <param name="encoded">A complete image file.</param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>The two formats in placement order.</returns>
    /// <exception cref="Exception">WIC rejects the data.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<IReadOnlyList<ClipFormatData>> ToClipboardFormatsAsync(byte[] encoded, CancellationToken cancellationToken)
    {
        using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        uint width = decoder.PixelWidth;
        uint height = decoder.PixelHeight;
        var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken).ConfigureAwait(false);
        var bgra = pixels.DetachPixelData();

        // Keep an existing PNG byte-for-byte (no re-encode, no quality change); otherwise encode one.
        bool isPng = encoded.Length > 8 && encoded[0] == 0x89 && encoded[1] == (byte)'P' && encoded[2] == (byte)'N' && encoded[3] == (byte)'G';
        var png = isPng ? encoded : await EncodePngAsync(bgra, width, height, BitmapAlphaMode.Straight, cancellationToken).ConfigureAwait(false);
        var dib = DibImage.CreateDibV5(bgra, (int)width, (int)height);
        return [new ClipFormatData(ClipFormatNames.Png, png), new ClipFormatData(ClipFormatNames.DibV5, dib)];
    }

    /// <summary>
    /// The largest bitmap <see cref="WithBitmapAsync"/> makes, in bytes: 64 million pixels, more than seven 4K screens. Past
    /// it the paste would wait for the better part of a second, for a bitmap hardly any program takes.
    /// </summary>
    internal const long MaxBitmapMade = 256L * 1024 * 1024;

    /// <summary>
    /// Completes a picture that is only a PNG with its uncompressed bitmap (<c>CF_DIBV5</c>), on its way to the clipboard:
    /// Windows makes none of a PNG, so a program that knows no PNG (many classic ones) would have nothing to paste. Such
    /// pictures are kept without their bitmap when that is too large (<see cref="ClipCapture.WithoutBitmapTwin"/>).
    /// </summary>
    /// <remarks>
    /// Takes as long as decoding the picture (some 150 ms for two 4K screens), about what reading its bitmap from the
    /// history would. Never throws for a picture it cannot decode: the PNG goes alone then.
    /// </remarks>
    /// <param name="formats">The formats to place.</param>
    /// <returns>
    /// The same list when there is nothing to add: a bitmap is there, there is no PNG, or the copy is more than a picture (a
    /// text with one; adding a format could change what a program picks). Otherwise the list with the bitmap after the PNG.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="formats"/> is <see langword="null"/>.</exception>
    public static async Task<IReadOnlyList<ClipFormatData>> WithBitmapAsync(IReadOnlyList<ClipFormatData> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        var png = formats.FirstOrDefault(f => f.Name is ClipFormatNames.Png or ClipFormatNames.PngMime);
        if (png is null || formats.Any(f => f.Name is ClipFormatNames.Dib or ClipFormatNames.DibV5 or ClipFormatNames.UnicodeText or ClipFormatNames.Html or ClipFormatNames.Rtf or ClipFormatNames.HDrop))
        {
            return formats;
        }

        try
        {
            using var input = await ToStreamAsync(png.Data).ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask().ConfigureAwait(false);
            if ((long)decoder.PixelWidth * decoder.PixelHeight * 4 > MaxBitmapMade)
            {
                return formats;
            }

            var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
                .AsTask().ConfigureAwait(false);
            var bitmap = new ClipFormatData(ClipFormatNames.DibV5, DibImage.CreateDibV5(pixels.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight));
            return [.. formats.TakeWhile(f => f != png), png, bitmap, .. formats.SkipWhile(f => f != png).Skip(1)];
        }
        catch (Exception ex)
        {
            AppLog.Warn($"A picture goes onto the clipboard as a PNG alone: its bitmap could not be made ({ex.GetType().Name}).");
            return formats;
        }
    }

    /// <summary>
    /// Converts any encoded image to a full-resolution PNG; an input that already is a PNG is returned
    /// byte-for-byte (no re-encode, no quality or metadata change).
    /// </summary>
    /// <param name="encoded">A complete image file (PNG, BMP, …).</param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>PNG bytes.</returns>
    /// <exception cref="Exception">WIC rejects the data.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<byte[]> ToPngAsync(byte[] encoded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (encoded.Length > 8 && encoded[0] == 0x89 && encoded[1] == (byte)'P' && encoded[2] == (byte)'N' && encoded[3] == (byte)'G')
        {
            return encoded;
        }

        using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken).ConfigureAwait(false);
        return await EncodePngAsync(pixels.DetachPixelData(), decoder.PixelWidth, decoder.PixelHeight, BitmapAlphaMode.Straight, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Lays one picture over another of the same size and gives the result in the size it is drawn at: where the upper one is not
    /// transparent its pixel counts, everywhere else the lower one's. For pictures stored as what differs from another one (the What's
    /// new window's in other languages).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing is blended, and the scaling comes last: it scales the very picture the two were made from, and there is no seam where one
    /// ends and the other begins.
    /// </para>
    /// <para>
    /// The result is for <c>SoftwareBitmapSource</c>, not a file for <c>BitmapImage</c>: that one keeps the file it was given for as long as
    /// it lives, and an unpacked file of every picture was 90 MB in an open What's new window. The pixels at full size, some 15 MB
    /// for 838 by 1544, are in the decoder's memory and given back before this returns; as arrays, two dozen pictures asked for at
    /// once kept 300 MB until the garbage collector came by. Still, a caller with many pictures lets only a few in at a time.
    /// </para>
    /// </remarks>
    /// <param name="below">The lower picture, a complete image file without transparent parts.</param>
    /// <param name="above">The upper one, of the same size.</param>
    /// <param name="width">How many pixels wide the result is to be: the pictures' own width, or less.</param>
    /// <param name="height">
    /// How many high. Not taken from the width here: whoever draws it on whole pixels knows both, and the rounded width's height can be a
    /// row off.
    /// </param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>
    /// The picture, in the form a <c>SoftwareBitmapSource</c> takes (BGRA8, premultiplied, though it is opaque). Whoever gives it to one
    /// must not dispose it: WinUI draws from it again whenever it has lost its own copy.
    /// </returns>
    /// <exception cref="ArgumentNullException">A picture is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive.</exception>
    /// <exception cref="ArgumentException">The pictures have different sizes, so they do not belong together.</exception>
    /// <exception cref="Exception">WIC rejects one of them (COMException with WINCODEC_ERR_* HRESULTs).</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<SoftwareBitmap> LayOverAsync(byte[] below, byte[] above, int width, int height, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(above);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var whole = await DecodeWholeAsync(below, above, cancellationToken).ConfigureAwait(false);
        bool given = false;
        try
        {
            if (width >= whole.PixelWidth && height >= whole.PixelHeight)
            {
                given = true;
                return whole;
            }

            // WinRT scales only while it decodes, so the picture goes through a file in memory: BMP, since packing it would only take time.
            using var file = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.BmpEncoderId, file).AsTask(cancellationToken).ConfigureAwait(false);
            encoder.SetSoftwareBitmap(whole);
            await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
            file.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(file).AsTask(cancellationToken).ConfigureAwait(false);

            // The filter BitmapImage takes for a picture that comes in one file (WinUI's ImagingUtility): beside such a one a softer or sharper
            // picture would stand out.
            bool halfOrMore = width >= whole.PixelWidth / 2 && height >= whole.PixelHeight / 2;
            var smaller = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Min(width, whole.PixelWidth),
                ScaledHeight = (uint)Math.Min(height, whole.PixelHeight),
                InterpolationMode = halfOrMore ? BitmapInterpolationMode.Linear : BitmapInterpolationMode.Fant,
            };
            return await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, smaller,
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)
                .AsTask(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!given)
            {
                whole.Dispose();
            }
        }
    }

    /// <summary>
    /// Gives a picture as it looks on the very pixels of the screen it falls on (<see cref="PictureSampler"/>), with what a language changes
    /// in it laid over it first (<see cref="LayOverAsync"/>). For the pictures of a recording, which lie on each other at any place:
    /// Windows' own decoder can only shrink a picture from its corner on.
    /// </summary>
    /// <param name="below">The picture, a complete image file.</param>
    /// <param name="above">What to lay over it, an image file of the same size; <see langword="null"/> for nothing.</param>
    /// <param name="place">The pixels it falls on.</param>
    /// <param name="cancellationToken">
    /// Cancels between WinRT steps; making the picture smaller is some milliseconds of work of our own and is not interrupted.
    /// </param>
    /// <returns>
    /// The picture, <see cref="PixelPlace.Width"/> by <see cref="PixelPlace.Height"/> pixels, in the form a <c>SoftwareBitmapSource</c> takes.
    /// Whoever gives it to one must not dispose it (<see cref="LayOverAsync"/>).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="below"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The place has no size.</exception>
    /// <exception cref="ArgumentException">The two files have different sizes, so they do not belong together.</exception>
    /// <exception cref="Exception">WIC rejects one of them (COMException with WINCODEC_ERR_* HRESULTs).</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<SoftwareBitmap> SampleAsync(byte[] below, byte[]? above, PixelPlace place, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(place.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(place.Height);
        using var whole = await DecodeWholeAsync(below, above, cancellationToken).ConfigureAwait(false);
        var made = new SoftwareBitmap(BitmapPixelFormat.Bgra8, place.Width, place.Height, BitmapAlphaMode.Premultiplied);
        try
        {
            Sample(whole, made, place);
            return made;
        }
        catch
        {
            made.Dispose();
            throw;
        }
    }

    /// <summary>Decodes a picture in its own size, with another one laid over it if there is one.</summary>
    /// <param name="below">The picture, a complete image file.</param>
    /// <param name="above">What to lay over it, of the same size; <see langword="null"/> for nothing.</param>
    /// <param name="cancellationToken">Cancels between WinRT steps.</param>
    /// <returns>The pixels: BGRA8, premultiplied. The caller disposes them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="below"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The two have different sizes.</exception>
    /// <exception cref="Exception">WIC rejects one of them.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    private static async Task<SoftwareBitmap> DecodeWholeAsync(byte[] below, byte[]? above, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(below);
        var whole = await DecodeAsync(below, BitmapAlphaMode.Premultiplied, cancellationToken).ConfigureAwait(false);
        if (above is null)
        {
            return whole;
        }

        try
        {
            using var upper = await DecodeAsync(above, BitmapAlphaMode.Straight, cancellationToken).ConfigureAwait(false);
            if (whole.PixelWidth != upper.PixelWidth || whole.PixelHeight != upper.PixelHeight)
            {
                throw new ArgumentException($"A picture of {upper.PixelWidth} by {upper.PixelHeight} pixels cannot lie over one of {whole.PixelWidth} by {whole.PixelHeight}.", nameof(above));
            }

            LayOver(whole, upper);
            return whole;
        }
        catch
        {
            whole.Dispose();
            throw;
        }

        // As they are stored, without color management: what is laid together must have the colors the two files were made with.
        static async Task<SoftwareBitmap> DecodeAsync(byte[] encoded, BitmapAlphaMode alpha, CancellationToken cancellationToken)
        {
            using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
            return await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, alpha, new BitmapTransform(),
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)
                .AsTask(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes a bitmap's pixels into another one, all but the transparent ones.</summary>
    /// <param name="lower">The bitmap to write into, BGRA8.</param>
    /// <param name="upper">The bitmap to take from, BGRA8, of the same size. Its pixels are transparent or opaque, nothing between.</param>
    /// <exception cref="COMException">Windows does not give the memory out.</exception>
    private static unsafe void LayOver(SoftwareBitmap lower, SoftwareBitmap upper)
    {
        using var into = lower.LockBuffer(BitmapBufferAccessMode.ReadWrite);
        using var from = upper.LockBuffer(BitmapBufferAccessMode.Read);

        // The pointers are good as long as these two are not disposed.
        using var intoMemory = into.CreateReference();
        using var fromMemory = from.CreateReference();
        byte* to = Memory(intoMemory, out _);
        byte* source = Memory(fromMemory, out _);

        // The two may leave different gaps at the ends of their rows.
        var toRows = into.GetPlaneDescription(0);
        var sourceRows = from.GetPlaneDescription(0);
        for (int y = 0; y < toRows.Height; y++)
        {
            var row = new Span<uint>(to + toRows.StartIndex + ((long)y * toRows.Stride), toRows.Width);
            var words = new ReadOnlySpan<uint>(source + sourceRows.StartIndex + ((long)y * sourceRows.Stride), toRows.Width);
            for (int x = 0; x < row.Length; x++)
            {
                // The highest byte of a BGRA pixel is its opacity.
                if (words[x] >> 24 != 0)
                {
                    row[x] = words[x];
                }
            }
        }
    }

    /// <summary>Makes a bitmap from another one for the pixels it falls on, without a copy of either.</summary>
    /// <param name="whole">The bitmap to take from, BGRA8, premultiplied.</param>
    /// <param name="made">The bitmap to write into, of the place's size and the same form.</param>
    /// <param name="place">The pixels it falls on.</param>
    /// <exception cref="COMException">Windows does not give the memory out.</exception>
    private static unsafe void Sample(SoftwareBitmap whole, SoftwareBitmap made, PixelPlace place)
    {
        using var from = whole.LockBuffer(BitmapBufferAccessMode.Read);
        using var into = made.LockBuffer(BitmapBufferAccessMode.Write);

        // The pointers are good as long as these two are not disposed.
        using var fromMemory = from.CreateReference();
        using var intoMemory = into.CreateReference();
        byte* source = Memory(fromMemory, out uint sourceLength);
        byte* to = Memory(intoMemory, out uint toLength);
        var sourceRows = from.GetPlaneDescription(0);
        var toRows = into.GetPlaneDescription(0);
        PictureSampler.Sample(
            new ReadOnlySpan<byte>(source, checked((int)sourceLength))[sourceRows.StartIndex..],
            sourceRows.Stride,
            sourceRows.Width,
            sourceRows.Height,
            new Span<byte>(to, checked((int)toLength))[toRows.StartIndex..],
            toRows.Stride,
            place);
    }

    /// <summary>Where a locked bitmap's pixels lie in memory.</summary>
    /// <param name="locked">The lock's reference; the pointer is good until it is disposed.</param>
    /// <param name="length">How many bytes there are.</param>
    /// <returns>The first byte.</returns>
    /// <exception cref="COMException">Windows does not give the memory out.</exception>
    private static unsafe byte* Memory(global::Windows.Foundation.IMemoryBufferReference locked, out uint length)
    {
        byte* first;
        uint count;
        Marshal.ThrowExceptionForHR(((NativeMethods.IMemoryBufferByteAccess)(object)locked).GetBuffer(&first, &count));
        length = count;
        return first;
    }

    /// <summary>
    /// Counts the frames of an encoded image. More than one means an animation — for ShareX a GIF screen
    /// recording, which must not be imported as a still screenshot of its first frame.
    /// </summary>
    /// <param name="encoded">A complete image file.</param>
    /// <param name="cancellationToken">Cancels decoder creation.</param>
    /// <returns>The frame count (1 for still images).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="encoded"/> is <see langword="null"/>.</exception>
    /// <exception cref="Exception">WIC rejects the data (truncated or not an image).</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task<uint> GetFrameCountAsync(byte[] encoded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        using var input = await ToStreamAsync(encoded).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken).ConfigureAwait(false);
        return decoder.FrameCount;
    }

    /// <summary>Encodes BGRA8 pixels as PNG.</summary>
    /// <param name="bgra">Top-down BGRA8 pixels.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="alphaMode">How <paramref name="bgra"/>'s alpha is encoded.</param>
    /// <param name="cancellationToken">Cancels the flush.</param>
    /// <returns>PNG bytes.</returns>
    private static async Task<byte[]> EncodePngAsync(byte[] bgra, uint width, uint height, BitmapAlphaMode alphaMode, CancellationToken cancellationToken)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask(cancellationToken).ConfigureAwait(false);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, alphaMode, width, height, 96, 96, bgra);
        await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
        output.Seek(0);
        // Use the buffer ReadAsync returns: WinRT may hand back a different IBuffer than the one passed in.
        var buffer = await output.ReadAsync(new global::Windows.Storage.Streams.Buffer((uint)output.Size), (uint)output.Size, InputStreamOptions.None)
            .AsTask(cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>Wraps bytes in a seekable WinRT stream positioned at 0.</summary>
    /// <param name="bytes">Data.</param>
    /// <returns>The stream (caller disposes).</returns>
    private static async Task<InMemoryRandomAccessStream> ToStreamAsync(byte[] bytes)
    {
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer()).AsTask().ConfigureAwait(false);
        stream.Seek(0);
        return stream;
    }
}
