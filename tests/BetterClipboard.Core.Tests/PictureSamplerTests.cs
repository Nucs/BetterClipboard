using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The pictures of a recording as they are made for the screen's pixels (CLAUDE.md §2.96). What counts is that a patch gives, wherever it
/// lies and however large the whole is drawn, the very pixels its ground would have there: then it is as sharp as the ground, and no line
/// that goes on from one into the other has a step.
/// </summary>
public class PictureSamplerTests
{
    /// <summary>How many of the files' pixels one of a scene's takes: the photos are taken at 200 %.</summary>
    private const int Fine = 2;

    /// <summary>
    /// The sizes the window draws a surface in, in the screen's pixels: a small tile's (0.614, 0.8), the large one's (0.687), a story's (1)
    /// and those on a screen at 125 % and 150 %; the last ones only just smaller than the file.
    /// </summary>
    public static TheoryData<double, double, double> Places { get; } = new()
    {
        { 0.6140, 30, 14 },
        { 0.6872, 71, 44 },
        { 0.8, 81, 26 },
        { 1, 89, 63 },
        { 1.25, 89, 66 },
        { 1.3528, 81, 77 },
        { 1.5, 81, 77 },
        { 1.5, 12.5, 33.5 },
        { 1.98, 5, 91 },
        { 0.2613, 63, 7 },
    };

    /// <summary>
    /// A patch cut out of a picture and laid on it again is not seen: every pixel of it is the ground's. Scaled by itself, as until
    /// 2026-12-30, it was drawn between two of the screen's pixels at most sizes, and blurred.
    /// </summary>
    /// <param name="pixels">How many of the screen's pixels one of the surface's takes.</param>
    /// <param name="x">The patch's left edge on the surface.</param>
    /// <param name="y">Its upper edge.</param>
    [Theory]
    [MemberData(nameof(Places))]
    public void Sample_MakesAPatchAsItsGroundIsThere(double pixels, double x, double y)
    {
        var ground = Noise(200 * Fine, 160 * Fine);
        var patch = Cut(ground, 200 * Fine, (int)(x * Fine), (int)(y * Fine), 100 * Fine, 60 * Fine);
        var under = Made(ground, 200, 160, 0, 0, pixels, out var all);
        var over = Made(patch, 100, 60, x, y, pixels, out var place);

        // Its outermost pixels are not compared: they reach out of the patch, and it knows only its own part of them.
        for (int row = 1; row < place.Height - 1; row++)
        {
            for (int column = 1; column < place.Width - 1; column++)
            {
                for (int part = 0; part < 4; part++)
                {
                    int here = over[(((row * place.Width) + column) * 4) + part];
                    int there = under[((((row + place.Top - all.Top) * all.Width) + column + place.Left - all.Left) * 4) + part];
                    Assert.True(
                        Math.Abs(here - there) <= 1,
                        $"At {pixels}, pixel {column}, {row} of the patch at {x}, {y} is {here} and its ground {there}.");
                }
            }
        }
    }

    /// <summary>
    /// One color stays that color, opacity included, at every size and wherever the picture begins: the shares of a pixel are together 1
    /// also where it reaches out of the picture.
    /// </summary>
    /// <param name="step">How many of the file's pixels one of the screen's takes.</param>
    [Theory]
    [InlineData(1.01)]
    [InlineData(1.3333)]
    [InlineData(2)]
    [InlineData(2.0001)]
    [InlineData(3.257)]
    [InlineData(7.9)]
    public void Sample_KeepsOneColorAsItIs(double step)
    {
        byte[] color = [200, 117, 3, 231];
        byte[] source = [.. Enumerable.Repeat(color, 40 * 30).SelectMany(part => part)];
        for (double from = -step + 0.02; from <= 0; from += step / 7)
        {
            var place = new PixelPlace(5, 6, (int)Math.Ceiling((40 - from) / step), (int)Math.Ceiling((30 - from) / step), from, from, step, step);
            byte[] target = new byte[place.Width * place.Height * 4];
            PictureSampler.Sample(source, 160, 40, 30, target, place.Width * 4, place);
            for (int i = 0; i < target.Length; i++)
            {
                Assert.True(target[i] == color[i % 4], $"Byte {i} at a step of {step} from {from:0.00} on is {target[i]}, not {color[i % 4]}.");
            }
        }
    }

    /// <summary>
    /// Below half the size a pixel is the mean of all it covers. Taken from the spot's neighbors alone, a line of one pixel would be there
    /// or not as the place has it, and the letters of a small tile would lose strokes.
    /// </summary>
    [Fact]
    public void Sample_LosesNoLineBelowHalfTheSize()
    {
        // One white column in 40, on black: whichever it is, together the row keeps its light.
        for (int line = 4; line < 36; line++)
        {
            byte[] source = new byte[40 * 4];
            source.AsSpan(line * 4, 4).Fill(255);
            byte[] target = new byte[8 * 4];
            PictureSampler.Sample(source, 160, 40, 1, target, 32, new PixelPlace(0, 0, 8, 1, 0, 0, 5, 1.5));
            int light = Enumerable.Range(0, 8).Sum(column => target[column * 4]);
            Assert.InRange(light, 50, 52);
        }
    }

    /// <summary>At half the size four pixels become one, their mean: what a screen at 100 % shows of the photos in a story.</summary>
    [Fact]
    public void Sample_TakesFourPixelsForOneAtHalfTheSize()
    {
        byte[] source = new byte[4 * 2 * 4];
        byte[] gray = [10, 30, 100, 200, 20, 40, 120, 220];
        for (int i = 0; i < gray.Length; i++)
        {
            source.AsSpan(i * 4, 4).Fill(gray[i]);
        }

        byte[] target = new byte[2 * 4];
        PictureSampler.Sample(source, 16, 4, 2, target, 8, new PixelPlace(0, 0, 2, 1, 0, 0, 2, 2));
        Assert.Equal([25, 25, 25, 25, 160, 160, 160, 160], target);
    }

    /// <summary>
    /// Rows may have gaps between them, on both sides, as Windows' bitmaps do: the gaps are neither read into the picture nor written to.
    /// </summary>
    [Fact]
    public void Sample_LeavesTheGapsBetweenRowsAlone()
    {
        byte[] source = [.. Enumerable.Range(0, 6).SelectMany(_ => Enumerable.Repeat((byte)80, 6 * 4).Concat(Enumerable.Repeat((byte)255, 9)))];
        byte[] target = [.. Enumerable.Repeat((byte)7, (4 * 4 + 5) * 4)];
        PictureSampler.Sample(source, 33, 6, 6, target, 21, new PixelPlace(0, 0, 4, 4, 0, 0, 1.5, 1.5));
        for (int row = 0; row < 4; row++)
        {
            Assert.All(target[(row * 21)..((row * 21) + 16)], part => Assert.Equal(80, part));
            Assert.All(target[((row * 21) + 16)..((row + 1) * 21)], part => Assert.Equal(7, part));
        }
    }

    /// <summary>A buffer its rows do not fit into is refused before anything is written: the app gives it Windows' own memory.</summary>
    [Fact]
    public void Sample_RefusesABufferThatIsTooShort()
    {
        var place = new PixelPlace(0, 0, 2, 2, 0, 0, 2, 2);
        Assert.Throws<ArgumentException>(() => PictureSampler.Sample(new byte[63], 16, 4, 4, new byte[16], 8, place));
        Assert.Throws<ArgumentException>(() => PictureSampler.Sample(new byte[64], 16, 4, 4, new byte[15], 8, place));
        Assert.Throws<ArgumentOutOfRangeException>(() => PictureSampler.Sample(new byte[64], 15, 4, 4, new byte[16], 8, place));
        Assert.Throws<ArgumentOutOfRangeException>(() => PictureSampler.Sample(new byte[64], 16, 4, 4, new byte[16], 8, place with { Width = 0 }));
    }

    /// <summary>
    /// A picture's place holds every one of the screen's pixels it touches and no other, and its first pixel begins where the picture does,
    /// or less than one before it.
    /// </summary>
    /// <param name="pixels">How many of the screen's pixels one of the surface's takes.</param>
    /// <param name="x">The picture's left edge on the surface.</param>
    /// <param name="y">Its upper edge.</param>
    [Theory]
    [MemberData(nameof(Places))]
    public void PlaceOn_HoldsEveryPixelThePictureTouches(double pixels, double x, double y)
    {
        // The same on every screen: what counts is how many of its pixels one of the surface's takes.
        foreach (double screen in (double[])[1, 1.25, 1.5])
        {
            var place = Picture(100, 60).PlaceOn(x, y, pixels / screen, screen);
            Assert.NotNull(place);
            Side(place.Value.Left, place.Value.Width, place.Value.FromX, place.Value.StepX, x, 100);
            Side(place.Value.Top, place.Value.Height, place.Value.FromY, place.Value.StepY, y, 60);
        }

        void Side(int first, int count, double from, double step, double begin, double length)
        {
            Assert.InRange(first, (begin * pixels) - 1, (begin * pixels) + 0.01);
            Assert.InRange(first + count, ((begin + length) * pixels) - 0.01, ((begin + length) * pixels) + 1);
            Assert.Equal(Fine / pixels, step, 1e-9);
            Assert.InRange(from, -step, 0.01 * step);

            // The file's pixel at the picture's own edge lies there on the screen too.
            Assert.Equal(begin * pixels, first - (from / step), 1e-6);
        }
    }

    /// <summary>
    /// The numbers' own rounding makes no pixel more: a picture that ends at a whole one ends there, at whatever scale that comes out.
    /// </summary>
    [Fact]
    public void PlaceOn_TakesNoPixelForAHair()
    {
        for (int screen = 1; screen < 20; screen++)
        {
            // Together one of the screen's pixels for one of the surface's, but for the last digit.
            double pixelScale = 1 + (screen * 0.05);
            var place = Picture(418, 847).PlaceOn(81, 7, 1 / pixelScale, pixelScale);
            Assert.Equal((81, 7, 418, 847), (place!.Value.Left, place.Value.Top, place.Value.Width, place.Value.Height));
        }
    }

    /// <summary>
    /// Where the file has no more pixels than the screen takes there is nothing to make smaller: on a screen at 200 %, and for a surface
    /// that is enlarged. Such a picture is drawn from its file; made larger here, one of 600 by 760 would take 75 MB on a 4K screen.
    /// </summary>
    [Fact]
    public void PlaceOn_IsNothingWhereTheFileHasNoMorePixels()
    {
        var picture = Picture(600, 760);
        Assert.Null(picture.PlaceOn(30, 14, 1, 2));
        Assert.Null(picture.PlaceOn(30, 14, 1.6, 1.25));
        Assert.Null(picture.PlaceOn(30, 14, 3.2, 2));
        Assert.NotNull(picture.PlaceOn(30, 14, 0.99, 2));

        // A box before its first layout has no size, and so its surface no scale.
        Assert.Null(picture.PlaceOn(30, 14, 0, 1));
    }

    /// <summary>A picture taken at 200 %, as all of them are.</summary>
    /// <param name="width">Its width as the scenes count it.</param>
    /// <param name="height">Its height, counted the same way.</param>
    /// <returns>The picture; there is no such file.</returns>
    private static WhatsNewPicture Picture(double width, double height) => new("nothing.png", width, height, (int)(width * Fine));

    /// <summary>Makes a picture for the pixels it falls on.</summary>
    /// <param name="source">Its pixels in the file.</param>
    /// <param name="width">Its width as the scenes count it.</param>
    /// <param name="height">Its height, counted the same way.</param>
    /// <param name="x">Its left edge on the surface.</param>
    /// <param name="y">Its upper edge.</param>
    /// <param name="pixels">How many of the screen's pixels one of the surface's takes.</param>
    /// <param name="place">Where it falls.</param>
    /// <returns>The pixels, rows without gaps.</returns>
    private static byte[] Made(byte[] source, int width, int height, double x, double y, double pixels, out PixelPlace place)
    {
        place = Picture(width, height).PlaceOn(x, y, pixels, 1)!.Value;
        byte[] target = new byte[place.Width * place.Height * 4];
        PictureSampler.Sample(source, width * Fine * 4, width * Fine, height * Fine, target, place.Width * 4, place);
        return target;
    }

    /// <summary>A picture without two alike pixels beside each other: whatever is a hair out of place shows.</summary>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="height">Its height in pixels.</param>
    /// <returns>Its pixels, the same at every call.</returns>
    private static byte[] Noise(int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        new Random(296).NextBytes(pixels);
        return pixels;
    }

    /// <summary>Cuts a part out of a picture.</summary>
    /// <param name="from">The picture's pixels.</param>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="left">The part's first column.</param>
    /// <param name="top">Its first row.</param>
    /// <param name="partWidth">Its width in pixels.</param>
    /// <param name="partHeight">Its height in pixels.</param>
    /// <returns>The part's pixels.</returns>
    private static byte[] Cut(byte[] from, int width, int left, int top, int partWidth, int partHeight)
    {
        byte[] part = new byte[partWidth * partHeight * 4];
        for (int row = 0; row < partHeight; row++)
        {
            from.AsSpan((((top + row) * width) + left) * 4, partWidth * 4).CopyTo(part.AsSpan(row * partWidth * 4));
        }

        return part;
    }
}
