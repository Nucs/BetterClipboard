using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// Makes a picture smaller for the very pixels of the screen it falls on (<see cref="PixelPlace"/>). Windows' decoder can only shrink a
/// picture as a whole, from its corner on; a patch in the middle of a surface begins anywhere.
/// </summary>
/// <remarks>
/// It weighs the pixels as Windows' decoder does for the window's other pictures (WIC's linear and Fant modes), so that two beside each
/// other look alike: from half the size on, a pixel is mixed from the four around the spot it falls on; below that from all it covers, or
/// thin lines would come and go.
/// </remarks>
public static class PictureSampler
{
    /// <summary>The bytes of a pixel: blue, green, red and opacity.</summary>
    private const int PixelBytes = 4;

    /// <summary>
    /// Makes a picture for the pixels it falls on. At its edges, where a pixel reaches out of the picture, it is filled with what the
    /// picture has there.
    /// </summary>
    /// <param name="source">
    /// The picture's pixels: rows of BGRA, a byte each, from the upper one down. With its colors already multiplied by the opacity, if parts
    /// of it are transparent: else the color of what cannot be seen would show around what can.
    /// </param>
    /// <param name="sourceStride">How many bytes lie between the beginnings of two of its rows.</param>
    /// <param name="sourceWidth">Its width in pixels.</param>
    /// <param name="sourceHeight">Its height in pixels.</param>
    /// <param name="target">Where the result goes, in the same form.</param>
    /// <param name="targetStride">How many bytes lie between the beginnings of two of the result's rows.</param>
    /// <param name="place">The pixels it falls on; the result is <see cref="PixelPlace.Width"/> by <see cref="PixelPlace.Height"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive, or a stride is shorter than its row.</exception>
    /// <exception cref="ArgumentException"><paramref name="source"/> or <paramref name="target"/> is too short for its rows.</exception>
    public static void Sample(
        ReadOnlySpan<byte> source, int sourceStride, int sourceWidth, int sourceHeight, Span<byte> target, int targetStride, PixelPlace place)
    {
        CheckRows(source.Length, sourceStride, sourceWidth, sourceHeight, nameof(source));
        CheckRows(target.Length, targetStride, place.Width, place.Height, nameof(target));
        var columns = new Shares(place.FromX, place.StepX, place.Width, sourceWidth);
        var rows = new Shares(place.FromY, place.StepY, place.Height, sourceHeight);

        // One row of the file, already as wide as the result, and the row of the result that is being added up from such rows.
        var across = new Vector4[place.Width];
        var sum = new Vector4[place.Width];
        int have = -1;
        for (int y = 0; y < place.Height; y++)
        {
            Array.Clear(sum);
            var shares = rows.Of(y);
            for (int i = 0; i < shares.Length; i++)
            {
                if (shares[i] == 0)
                {
                    continue;
                }

                // The last row that went into one row of the result is often the first of the next: it is made once.
                int row = rows.First(y) + i;
                if (row != have)
                {
                    Shrink(source.Slice(row * sourceStride, sourceWidth * PixelBytes), columns, across);
                    have = row;
                }

                for (int x = 0; x < sum.Length; x++)
                {
                    sum[x] += across[x] * shares[i];
                }
            }

            Write(sum, target.Slice(y * targetStride, place.Width * PixelBytes));
        }
    }

    /// <summary>Refuses a buffer its rows do not fit into, before anything is read or written.</summary>
    /// <param name="length">The buffer's length in bytes.</param>
    /// <param name="stride">The bytes between the beginnings of two rows.</param>
    /// <param name="width">The rows' width in pixels.</param>
    /// <param name="height">How many rows there are.</param>
    /// <param name="name">The buffer's name.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not positive, or the stride is shorter than a row.</exception>
    /// <exception cref="ArgumentException">The buffer is too short.</exception>
    private static void CheckRows(int length, int stride, int width, int height, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * PixelBytes);
        if (length < ((long)stride * (height - 1)) + (width * PixelBytes))
        {
            throw new ArgumentException($"{length} bytes do not hold {height} rows of {width} pixels.", name);
        }
    }

    /// <summary>Makes a row of the file as wide as the result.</summary>
    /// <param name="row">The row's pixels.</param>
    /// <param name="columns">What each column of the result takes from them.</param>
    /// <param name="across">Where the result goes.</param>
    private static void Shrink(ReadOnlySpan<byte> row, Shares columns, Vector4[] across)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(row);
        for (int x = 0; x < across.Length; x++)
        {
            var sum = Vector4.Zero;
            var shares = columns.Of(x);
            int first = columns.First(x);
            for (int i = 0; i < shares.Length; i++)
            {
                // Four bytes become four numbers at once: a page of pictures has some fifty million of these to do.
                var bytes = Vector128.CreateScalarUnsafe(pixels[first + i]).AsByte();
                sum += Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(bytes)).AsInt32()).AsVector4() * shares[i];
            }

            across[x] = sum;
        }
    }

    /// <summary>Writes a row of the result, each number as the nearest byte.</summary>
    /// <param name="sum">The row.</param>
    /// <param name="row">Where its pixels go.</param>
    private static void Write(Vector4[] sum, Span<byte> row)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(row);
        for (int x = 0; x < pixels.Length; x++)
        {
            // Shares are added up in single precision: a full white can come out a hair above 255.
            var nearest = Vector4.Clamp(sum[x] + new Vector4(0.5f), Vector4.Zero, new Vector4(255));
            var numbers = Vector128.ConvertToInt32(nearest.AsVector128());
            var halves = Vector128.Narrow(numbers, numbers);
            pixels[x] = Vector128.Narrow(halves, halves).AsUInt32().ToScalar();
        }
    }

    /// <summary>What each pixel of the result takes from the file along one side: from which pixel on, and how much of each.</summary>
    private sealed class Shares
    {
        private readonly int available;
        private readonly int count;
        private readonly int[] first;
        private readonly float[] shares;

        /// <summary>Works out the shares of a side.</summary>
        /// <param name="from">Where the result begins, in the file's pixels.</param>
        /// <param name="step">How many of the file's pixels one of the result takes.</param>
        /// <param name="length">How many pixels the result has along this side.</param>
        /// <param name="available">How many the file has.</param>
        public Shares(double from, double step, int length, int available)
        {
            // Below half the size the spot's neighbors alone would leave out whole pixels between them: a line there would be lost.
            bool all = step > 2;
            this.available = available;
            count = Math.Min(available, all ? (int)Math.Ceiling(step) + 1 : 2);
            first = new int[length];
            shares = new float[length * count];
            for (int i = 0; i < length; i++)
            {
                double begin = from + (i * step);
                if (!all)
                {
                    // The middle of the pixel lies between the middles of two of the file's, which are half a pixel in from their edges.
                    double middle = begin + (step / 2) - 0.5;
                    int before = (int)Math.Floor(middle);
                    first[i] = Math.Clamp(before, 0, available - count);
                    Take(i, before, before + 1 - middle);
                    Take(i, before + 1, middle - before);
                    continue;
                }

                // Fant's algorithm, as Windows has it: of a pixel that is split between two of the result, the later one takes the square
                // of its part, and from the pixel after it what is missing. Letters come out crisper than with the plain mean.
                int pixel = (int)Math.Floor(begin);
                double part = pixel + 1 - begin;
                first[i] = Math.Clamp(pixel, 0, available - count);
                Take(i, pixel, part * part / step);
                Take(i, pixel + 1, part * (1 - part) / step);
                for (double rest = step - part; rest > 0; rest--)
                {
                    Take(i, ++pixel, Math.Min(rest, 1) / step);
                }
            }
        }

        /// <summary>The first of the file's pixels a pixel of the result takes from.</summary>
        /// <param name="index">The result's pixel.</param>
        /// <returns>Its place in the file.</returns>
        public int First(int index) => first[index];

        /// <summary>How much a pixel of the result takes of that one and of those after it; together 1.</summary>
        /// <param name="index">The result's pixel.</param>
        /// <returns>The shares, some of them 0.</returns>
        public ReadOnlySpan<float> Of(int index) => shares.AsSpan(index * count, count);

        /// <summary>Gives a pixel of the result a share of one of the file's.</summary>
        /// <param name="index">The result's pixel.</param>
        /// <param name="pixel">The file's; one outside the picture counts as the nearest in it, since the result's outermost reach out of it.</param>
        /// <param name="share">How much of it.</param>
        private void Take(int index, int pixel, double share) =>
            shares[(index * count) + Math.Clamp(pixel, 0, available - 1) - first[index]] += (float)share;
    }
}
