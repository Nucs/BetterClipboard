using System.Buffers.Binary;
using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.WhatsNew;
using BetterClipboard.Windows.Imaging;
using Windows.Graphics.Imaging;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for DIB byte math and WinRT (WIC) imaging, including the "same pixels = same clip" guarantee.
/// </summary>
public sealed class ImagingTests
{
    /// <summary>
    /// A picture laid over another one counts where it is not transparent and leaves the rest alone, to the pixel: the What's new
    /// window shows a language's words this way, and a color that is a little off would show as a box around each of them.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task LayOver_TakesTheUpperPictureWhereItIsNotTransparent()
    {
        // The lower picture is gray, the upper one red in its second and white in its third pixel; the first one's color must not count.
        byte[] gray = [43, 43, 43, 255, 43, 43, 43, 255, 43, 43, 43, 255, 44, 45, 46, 255];
        byte[] words = [1, 2, 3, 0, 0, 0, 200, 255, 255, 255, 255, 255, 0, 0, 0, 0];
        using var laid = await ImageCodec.LayOverAsync(await Png(gray, 2, 2), await Png(words, 2, 2), 2, 2, TestContext.Current.CancellationToken);
        Assert.Equal([43, 43, 43, 255, 0, 0, 200, 255, 255, 255, 255, 255, 44, 45, 46, 255], Pixels(laid));
        Assert.Equal((BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied), (laid.BitmapPixelFormat, laid.BitmapAlphaMode));

        // A picture of another size belongs to another picture.
        await Assert.ThrowsAsync<ArgumentException>(async () => await ImageCodec.LayOverAsync(await Png(gray, 2, 2), await Png(words, 4, 1), 2, 2, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ImageCodec.LayOverAsync(null!, [], 2, 2, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodec.LayOverAsync([], [], 0, 2, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodec.LayOverAsync([], [], 2, 0, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The upper picture may have a table of its colors with an opacity for each: the form the languages' pictures come in, a third of the
    /// weight. Read without the opacities, the table's first color would paint the English picture over from edge to edge.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task LayOver_ReadsAPictureWithATableOfColors()
    {
        // Two by two, as Pillow writes it: transparent, red, white, transparent.
        byte[] words = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAMAAABFaP0WAAAAM1BMVEUAAADIAAD///8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAh57gt"
            + "AAAAEXRSTlMA//8AAAAAAAAAAAAAAAAAANI/HbMAAAAOSURBVHjaY2BgZGBiAAAADgAE2+AyjgAAAABJRU5ErkJggg==");
        byte[] gray = [43, 43, 43, 255, 43, 43, 43, 255, 43, 43, 43, 255, 44, 45, 46, 255];
        using var laid = await ImageCodec.LayOverAsync(await Png(gray, 2, 2), words, 2, 2, TestContext.Current.CancellationToken);
        Assert.Equal([43, 43, 43, 255, 0, 0, 200, 255, 255, 255, 255, 255, 44, 45, 46, 255], Pixels(laid));
    }

    /// <summary>
    /// Asked for smaller, the two are laid together first and scaled then: a picture made of both looks exactly like the whole one scaled
    /// to that size. Scaled first, the words' edges would mix with what lies under them, the English words.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task LayOver_ScalesThePictureTheTwoMake()
    {
        // Stripes one and three pixels wide: every pixel of the smaller picture has both under it.
        const int Width = 24, Height = 16;
        byte[] english = new byte[Width * Height * 4], words = new byte[Width * Height * 4], whole = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            byte ground = (byte)(i % Width * 10), letter = (byte)(255 - (i / Width * 12));
            bool differs = i % Width % 4 == 1;
            english.AsSpan(i * 4, 4).Fill(ground);
            words.AsSpan(i * 4, 4).Fill(differs ? letter : (byte)0);
            whole.AsSpan(i * 4, 4).Fill(differs ? letter : ground);
            english[(i * 4) + 3] = whole[(i * 4) + 3] = 255;
            words[(i * 4) + 3] = differs ? (byte)255 : (byte)0;
        }

        // Nothing is laid over the whole picture: it is only scaled.
        byte[] nothing = await Png(new byte[Width * Height * 4], Width, Height);
        using var laid = await ImageCodec.LayOverAsync(await Png(english, Width, Height), await Png(words, Width, Height), 9, 6, TestContext.Current.CancellationToken);
        using var expected = await ImageCodec.LayOverAsync(await Png(whole, Width, Height), nothing, 9, 6, TestContext.Current.CancellationToken);
        Assert.Equal((9, 6), (laid.PixelWidth, laid.PixelHeight));
        Assert.Equal(Pixels(expected), Pixels(laid));
        Assert.Distinct(Pixels(laid).Chunk(4).Take(9).Select(pixel => pixel[0]));
        Assert.All(Pixels(laid).Chunk(4), pixel => Assert.Equal(255, pixel[3]));

        // As high as it was asked for, also where another height would follow from the width: the screen's rows are what counts. Never
        // higher than it is.
        using var higher = await ImageCodec.LayOverAsync(await Png(english, Width, Height), await Png(words, Width, Height), 9, 7, TestContext.Current.CancellationToken);
        Assert.Equal((9, 7), (higher.PixelWidth, higher.PixelHeight));
        using var highest = await ImageCodec.LayOverAsync(await Png(english, Width, Height), await Png(words, Width, Height), 9, 99, TestContext.Current.CancellationToken);
        Assert.Equal((9, Height), (highest.PixelWidth, highest.PixelHeight));

        // WinUI's SoftwareBitmapSource refuses every other form, and the window would show the English pictures.
        Assert.Equal((BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied), (laid.BitmapPixelFormat, laid.BitmapAlphaMode));
    }

    /// <summary>
    /// A picture made for the pixels it falls on looks like one Windows' decoder has shrunk: below half the size it is the same to the last
    /// level, above it but for a few levels, since Windows counts in coarser numbers there. The two stand beside each other in the window,
    /// and one with softer letters would stand out.
    /// </summary>
    /// <param name="width">How many pixels wide the picture is made.</param>
    /// <param name="height">How many high.</param>
    /// <param name="most">How many levels of 255 the two may differ by.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(118, 79, 8)]
    [InlineData(94, 63, 8)]
    [InlineData(66, 44, 8)]
    [InlineData(64, 42, 1)]
    [InlineData(59, 38, 1)]
    [InlineData(40, 27, 1)]
    [InlineData(26, 17, 1)]
    public async Task Sample_LooksLikeWindowsOwnScaling(int width, int height, int most)
    {
        // Strokes of letters: light on dark, one to three pixels wide, and the ground between them.
        const int Width = 131, Height = 87;
        byte[] letters = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            int x = i % Width, y = i / Width;
            bool stroke = (x * x / 7 % 9 < 2 && y % 11 > 2) || (y * y / 5 % 13 == 0 && x % 17 > 4);
            letters.AsSpan(i * 4, 3).Fill(stroke ? (byte)(255 - (y % 40)) : (byte)(43 + (x % 5)));
            letters[(i * 4) + 3] = 255;
        }

        byte[] file = await Png(letters, Width, Height);
        byte[] nothing = await Png(new byte[Width * Height * 4], Width, Height);
        using var theirs = await ImageCodec.LayOverAsync(file, nothing, width, height, TestContext.Current.CancellationToken);
        var place = new PixelPlace(0, 0, width, height, 0, 0, (double)Width / width, (double)Height / height);
        using var ours = await ImageCodec.SampleAsync(file, null, place, TestContext.Current.CancellationToken);
        Assert.Equal((width, height), (ours.PixelWidth, ours.PixelHeight));
        Assert.Equal((theirs.BitmapPixelFormat, theirs.BitmapAlphaMode), (ours.BitmapPixelFormat, ours.BitmapAlphaMode));
        Assert.InRange(Pixels(theirs).Zip(Pixels(ours), (their, our) => Math.Abs(their - our)).Max(), 0, most);
    }

    /// <summary>
    /// What a language changes in a picture is laid over it before the picture is made for its pixels, wherever they begin: the same as
    /// from a photo that has the language's words in it. A picture of another size is refused, and the window shows the English one.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Sample_LaysTheLanguageOverThePictureFirst()
    {
        const int Width = 24, Height = 16;
        byte[] english = new byte[Width * Height * 4], words = new byte[Width * Height * 4], whole = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            byte ground = (byte)(i % Width * 10), letter = (byte)(255 - (i / Width * 12));
            bool differs = i % Width % 4 == 1;
            english.AsSpan(i * 4, 4).Fill(ground);
            words.AsSpan(i * 4, 4).Fill(differs ? letter : (byte)0);
            whole.AsSpan(i * 4, 4).Fill(differs ? letter : ground);
            english[(i * 4) + 3] = whole[(i * 4) + 3] = 255;
            words[(i * 4) + 3] = differs ? (byte)255 : (byte)0;
        }

        var place = new PixelPlace(50, 60, 17, 7, -0.9, -1.3, 1.51, 2.6);
        using var laid = await ImageCodec.SampleAsync(await Png(english, Width, Height), await Png(words, Width, Height), place, TestContext.Current.CancellationToken);
        using var expected = await ImageCodec.SampleAsync(await Png(whole, Width, Height), null, place, TestContext.Current.CancellationToken);
        Assert.Equal((17, 7), (laid.PixelWidth, laid.PixelHeight));
        Assert.Equal(Pixels(expected), Pixels(laid));

        await Assert.ThrowsAsync<ArgumentException>(async () => await ImageCodec.SampleAsync(await Png(english, Width, Height), await Png(words, Height, Width), place, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ImageCodec.SampleAsync(null!, null, place, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ImageCodec.SampleAsync([], null, place with { Height = 0 }, TestContext.Current.CancellationToken));
    }

    /// <summary>A PNG of some pixels.</summary>
    /// <param name="bgra">The pixels, top-down BGRA8 with straight alpha.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <returns>The file.</returns>
    private static Task<byte[]> Png(byte[] bgra, int width, int height) => ImageCodec.ToPngAsync(DibImage.ToBmpFile(DibImage.CreateDibV5(bgra, width, height)), TestContext.Current.CancellationToken);

    /// <summary>A bitmap's pixels.</summary>
    /// <param name="bitmap">The bitmap, BGRA8.</param>
    /// <returns>Blue, green, red and opacity of each pixel, row by row.</returns>
    private static byte[] Pixels(SoftwareBitmap bitmap)
    {
        byte[] bgra = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyToBuffer(bgra.AsBuffer());
        return bgra;
    }

    /// <summary>A 40-byte header 24-bpp DIB has pixels right after the header.</summary>
    [Fact]
    public void PixelOffset_InfoHeader24bpp()
    {
        Assert.Equal(40, DibImage.GetPixelDataOffset(InfoHeader(bitCount: 24, compression: 0)));
    }

    /// <summary>BI_BITFIELDS with a 40-byte header carries three DWORD masks after it.</summary>
    [Fact]
    public void PixelOffset_BitfieldsMasks()
    {
        Assert.Equal(52, DibImage.GetPixelDataOffset(InfoHeader(bitCount: 32, compression: 3)));
    }

    /// <summary>8-bpp DIBs have a 256-entry palette unless biClrUsed says otherwise.</summary>
    [Fact]
    public void PixelOffset_Palette()
    {
        Assert.Equal(40 + (256 * 4), DibImage.GetPixelDataOffset(InfoHeader(bitCount: 8, compression: 0)));
        Assert.Equal(40 + (16 * 4), DibImage.GetPixelDataOffset(InfoHeader(bitCount: 8, compression: 0, colorsUsed: 16)));
    }

    /// <summary>Malformed/truncated producer data raises FormatException (callers skip the thumbnail).</summary>
    [Fact]
    public void PixelOffset_RejectsGarbage()
    {
        Assert.Throws<FormatException>(() => DibImage.GetPixelDataOffset(new byte[8]));
        var unknown = new byte[64];
        BinaryPrimitives.WriteInt32LittleEndian(unknown, 77);
        Assert.Throws<FormatException>(() => DibImage.GetPixelDataOffset(unknown));
        var truncatedPalette = InfoHeader(bitCount: 8, compression: 0).AsSpan(0, 40).ToArray();
        Assert.Throws<FormatException>(() => DibImage.GetPixelDataOffset(truncatedPalette));
    }

    /// <summary>The BMP wrapper points bfOffBits at the pixel data and records the file size.</summary>
    [Fact]
    public void ToBmpFile_WritesFileHeader()
    {
        var dib = DibImage.CreateDibV5(new byte[2 * 2 * 4], 2, 2);
        var bmp = DibImage.ToBmpFile(dib);
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal((byte)'M', bmp[1]);
        Assert.Equal((uint)bmp.Length, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(2)));
        Assert.Equal(14u + 124u, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10)));
    }

    /// <summary>DIBV5 rows are stored bottom-up: the first stored row is the image's last row.</summary>
    [Fact]
    public void CreateDibV5_IsBottomUp()
    {
        byte[] topDown = [1, 1, 1, 255, 2, 2, 2, 255]; // 1×2: top pixel = 1, bottom pixel = 2
        var dib = DibImage.CreateDibV5(topDown, 1, 2);
        Assert.Equal(124, BinaryPrimitives.ReadInt32LittleEndian(dib));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)));
        Assert.Equal(2, dib[124]);
        Assert.Equal(1, dib[128]);
        Assert.Throws<ArgumentException>(() => DibImage.CreateDibV5(new byte[3], 1, 1));
    }

    /// <summary>WIC decodes our DIBV5 (via the BMP wrapper): dimensions, thumbnail and pixel hash are produced.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Analyze_DecodesDib()
    {
        var pixels = Gradient(64, 32);
        var bmp = DibImage.ToBmpFile(DibImage.CreateDibV5(pixels, 64, 32));
        var analysis = await ImageCodec.AnalyzeAsync(bmp, 16, 16, TestContext.Current.CancellationToken);
        Assert.Equal(64, analysis.Width);
        Assert.Equal(32, analysis.Height);
        Assert.NotNull(analysis.ThumbnailPng);
        Assert.Equal(0x89, analysis.ThumbnailPng![0]); // PNG signature
        Assert.Equal(ContentHasher.ForImagePixels(64, 32, pixels), analysis.PixelHash);
    }

    /// <summary>
    /// The dedupe guarantee: the same pixels as a DIB and as a PNG (what Windows-history import yields)
    /// produce the same pixel hash, so they merge into one history entry.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task PixelHash_IsEncodingIndependent()
    {
        var pixels = Gradient(40, 30);
        var bmp = DibImage.ToBmpFile(DibImage.CreateDibV5(pixels, 40, 30));
        var formats = await ImageCodec.ToClipboardFormatsAsync(bmp, TestContext.Current.CancellationToken);
        Assert.Equal([ClipFormatNames.Png, ClipFormatNames.DibV5], formats.Select(f => f.Name));

        var fromDib = await ImageCodec.AnalyzeAsync(bmp, 16, 16, TestContext.Current.CancellationToken);
        var fromPng = await ImageCodec.AnalyzeAsync(formats[0].Data, 16, 16, TestContext.Current.CancellationToken);
        Assert.Equal(fromDib.PixelHash, fromPng.PixelHash);
    }

    /// <summary>
    /// A picture kept as its PNG alone gets the very bitmap back that a file of it would have been stored with, right after
    /// the PNG. Everything else goes as it is: a picture that has its bitmap, a copy with a text, one without a picture, a
    /// PNG nobody can read, and one whose bitmap would be enormous.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task WithBitmap_CompletesAPngAlone_AndNothingElse()
    {
        var stored = await ImageCodec.ToClipboardFormatsAsync(DibImage.ToBmpFile(DibImage.CreateDibV5(Gradient(40, 30), 40, 30)), TestContext.Current.CancellationToken);
        var (png, dib) = (stored[0], stored[1]);
        var link = new ClipFormatData("BC-TEST private", [1, 2, 3]);
        var made = await ImageCodec.WithBitmapAsync([png, link]);
        Assert.Equal([ClipFormatNames.Png, ClipFormatNames.DibV5, "BC-TEST private"], made.Select(f => f.Name));
        Assert.Equal(dib.Data, made[1].Data);
        var mime = await ImageCodec.WithBitmapAsync([new ClipFormatData(ClipFormatNames.PngMime, png.Data)]);
        Assert.Equal([ClipFormatNames.PngMime, ClipFormatNames.DibV5], mime.Select(f => f.Name));

        // An image header of 40,000 × 40,000 pixels: 6 GB uncompressed.
        byte[] huge = [.. png.Data];
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(16), 40_000);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(20), 40_000);
        var text = new ClipFormatData(ClipFormatNames.UnicodeText, [66, 0, 0, 0]);
        foreach (ClipFormatData[] formats in (ClipFormatData[][])
        [
            [png, dib],
            [new ClipFormatData(ClipFormatNames.Dib, dib.Data), png],
            [text, png],
            [new ClipFormatData(ClipFormatNames.Html, [60]), png],
            [text],
            [],
            [new ClipFormatData(ClipFormatNames.Png, [1, 2, 3])],
            [new ClipFormatData(ClipFormatNames.Png, png.Data[..60])],
            [new ClipFormatData(ClipFormatNames.Png, huge)],
        ])
        {
            Assert.Same(formats, await ImageCodec.WithBitmapAsync(formats));
        }
    }

    /// <summary>The analyzer picks PNG over DIB and never throws on garbage (returns null instead).</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Analyzer_IsRobust()
    {
        var analyzer = new WinRtImageAnalyzer();
        var garbage = new ClipCapture { Formats = [new ClipFormatData(ClipFormatNames.Dib, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12])] };
        Assert.Null(await analyzer.AnalyzeAsync(garbage, TestContext.Current.CancellationToken));

        var dib = DibImage.CreateDibV5(Gradient(8, 8), 8, 8);
        var valid = new ClipCapture { Formats = [new ClipFormatData(ClipFormatNames.DibV5, dib)] };
        var analysis = await analyzer.AnalyzeAsync(valid, TestContext.Current.CancellationToken);
        Assert.Equal(8, analysis!.Width);
    }

    /// <summary>Builds a minimal BITMAPINFOHEADER-based DIB (header + palette/masks, 4 bytes of pixels).</summary>
    /// <param name="bitCount">Bits per pixel.</param>
    /// <param name="compression">BI_* compression.</param>
    /// <param name="colorsUsed">biClrUsed.</param>
    /// <returns>The DIB bytes.</returns>
    private static byte[] InfoHeader(int bitCount, uint compression, uint colorsUsed = 0)
    {
        int extra = compression == 3 ? 12 : bitCount <= 8 ? (int)((colorsUsed == 0 ? 1u << bitCount : colorsUsed) * 4) : 0;
        var dib = new byte[40 + extra + 4];
        BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), (ushort)bitCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), colorsUsed);
        return dib;
    }

    /// <summary>Opaque BGRA gradient (opaque so premultiplication cannot change values).</summary>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <returns>Top-down BGRA8 pixels.</returns>
    private static byte[] Gradient(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = ((y * width) + x) * 4;
                pixels[i] = (byte)(x * 4);
                pixels[i + 1] = (byte)(y * 8);
                pixels[i + 2] = (byte)((x + y) * 2);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }
}
