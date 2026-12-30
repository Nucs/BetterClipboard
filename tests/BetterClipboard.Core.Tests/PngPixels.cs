using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The pixels of a PNG file, for tests that must look at a picture the program ships (is there a button where the drawn pointer
/// clicks?). Reads only what this repository's own tools write: eight bits per channel, RGB with or without transparency, or a table
/// of colors with one byte per pixel, not interlaced. The Core tests have no imaging library, and one of its own for this would have
/// to be kept up to date.
/// </summary>
internal sealed class PngPixels
{
    /// <summary>The unfiltered rows, one behind the other; made by the first question for a pixel, since many ask only for a text.</summary>
    private readonly Lazy<byte[]> pixels;

    /// <summary>Bytes per pixel: 3 without transparency, 4 with it, 1 for a place in <see cref="table"/>.</summary>
    private readonly int channels;

    /// <summary>The colors the pixels are places in, three bytes each; <see langword="null"/> when the pixels are colors themselves.</summary>
    private readonly byte[]? table;

    /// <summary>The opacity of the table's colors, from the first one on; those beyond its end are opaque.</summary>
    private readonly byte[] opacities = [];

    /// <summary>The texts its writer put into the file, by their names.</summary>
    private readonly Dictionary<string, string> texts = new(StringComparer.Ordinal);

    /// <summary>Reads a file.</summary>
    /// <param name="path">The PNG file.</param>
    /// <exception cref="NotSupportedException">It is no PNG, or of a kind this reader does not know.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public PngPixels(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!file.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            throw new NotSupportedException($"{Path.GetFileName(path)} is no PNG.");
        }

        var packed = new MemoryStream();
        for (int at = 8; at + 12 <= file.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var kind = file.AsSpan(at + 4, 4);
            var data = file.AsSpan(at + 8, length);
            if (kind.SequenceEqual("IHDR"u8))
            {
                Width = BinaryPrimitives.ReadInt32BigEndian(data);
                Height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                channels = (data[8], data[9], data[12]) switch
                {
                    (8, 3, 0) => 1,
                    (8, 2, 0) => 3,
                    (8, 6, 0) => 4,
                    _ => throw new NotSupportedException($"{Path.GetFileName(path)}: {data[8]} bits, color type {data[9]}, interlacing {data[12]}."),
                };
            }
            else if (kind.SequenceEqual("PLTE"u8) && channels == 1)
            {
                table = data.ToArray();
            }
            else if (kind.SequenceEqual("tRNS"u8) && channels == 1)
            {
                opacities = data.ToArray();
            }
            else if (kind.SequenceEqual("IDAT"u8))
            {
                // One stream, cut into as many chunks as its writer liked.
                packed.Write(data);
            }
            else if (kind.SequenceEqual("tEXt"u8))
            {
                int end = data.IndexOf((byte)0);
                texts[Encoding.Latin1.GetString(data[..end])] = Encoding.Latin1.GetString(data[(end + 1)..]);
            }

            at += 12 + length;
        }

        pixels = new Lazy<byte[]>(() => Unpack(packed));
    }

    /// <summary>The picture's width in its own pixels.</summary>
    public int Width { get; }

    /// <summary>The picture's height in its own pixels.</summary>
    public int Height { get; }

    /// <summary>A text its writer put into the file.</summary>
    /// <param name="name">The text's name.</param>
    /// <returns>The text; <see langword="null"/> when there is none of that name.</returns>
    public string? Text(string name) => texts.GetValueOrDefault(name);

    /// <summary>A pixel's color.</summary>
    /// <param name="x">Its distance from the left edge.</param>
    /// <param name="y">Its distance from the top edge.</param>
    /// <returns>Red, green and blue, and its opacity: 255 everywhere in a picture without transparency.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The place lies outside the picture.</exception>
    /// <exception cref="InvalidDataException">The picture's compressed data is damaged.</exception>
    /// <exception cref="EndOfStreamException">It ends too early.</exception>
    public (byte Red, byte Green, byte Blue, byte Opacity) this[int x, int y]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(x);
            ArgumentOutOfRangeException.ThrowIfNegative(y);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, Width);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
            byte[] all = pixels.Value;
            int at = ((y * Width) + x) * channels;
            if (table is not null)
            {
                int color = all[at];
                return (table[color * 3], table[(color * 3) + 1], table[(color * 3) + 2], color < opacities.Length ? opacities[color] : byte.MaxValue);
            }

            return (all[at], all[at + 1], all[at + 2], channels == 4 ? all[at + 3] : byte.MaxValue);
        }
    }

    /// <summary>Unpacks the picture's rows.</summary>
    /// <param name="packed">Its compressed data, all chunks in a row.</param>
    /// <returns>The pixels.</returns>
    /// <exception cref="InvalidDataException">The data is damaged.</exception>
    /// <exception cref="EndOfStreamException">It ends too early.</exception>
    /// <exception cref="NotSupportedException">A row has a filter PNG does not know.</exception>
    private byte[] Unpack(MemoryStream packed)
    {
        packed.Position = 0;
        using var rows = new ZLibStream(packed, CompressionMode.Decompress);
        int stride = Width * channels;
        byte[] all = new byte[stride * Height];
        ReadOnlySpan<byte> above = new byte[stride];
        for (int y = 0; y < Height; y++)
        {
            int filter = rows.ReadByte();
            var row = all.AsSpan(y * stride, stride);
            rows.ReadExactly(row);
            Unfilter(filter, row, above, channels);
            above = row;
        }

        return all;
    }

    /// <summary>Turns a filtered row into its pixels: PNG stores each byte as its difference from a neighbor, so that it packs better.</summary>
    /// <param name="filter">Which neighbor, one of PNG's five filters.</param>
    /// <param name="row">The row, changed in place.</param>
    /// <param name="above">The finished row above it; all zeros for the first row.</param>
    /// <param name="step">Bytes per pixel: how far the neighbor on the left is. The first pixel's counts as 0.</param>
    /// <exception cref="NotSupportedException">There is no such filter.</exception>
    private static void Unfilter(int filter, Span<byte> row, ReadOnlySpan<byte> above, int step)
    {
        // A loop per filter instead of a question per byte: a picture has millions of them.
        switch (filter)
        {
            case 0:
                break;
            case 1:
                for (int i = step; i < row.Length; i++)
                {
                    row[i] += row[i - step];
                }

                break;
            case 2:
                for (int i = 0; i < row.Length; i++)
                {
                    row[i] += above[i];
                }

                break;
            case 3:
                for (int i = 0; i < row.Length; i++)
                {
                    row[i] += (byte)(((i >= step ? row[i - step] : 0) + above[i]) / 2);
                }

                break;
            case 4:
                for (int i = 0; i < row.Length; i++)
                {
                    row[i] += (byte)(i >= step ? Nearest(row[i - step], above[i], above[i - step]) : above[i]);
                }

                break;
            default:
                throw new NotSupportedException($"PNG has no filter {filter}.");
        }
    }

    /// <summary>PNG's Paeth filter: of three neighbors the one closest to what a smooth color would be here.</summary>
    /// <param name="left">The byte on the left.</param>
    /// <param name="up">The byte above.</param>
    /// <param name="corner">The byte above on the left.</param>
    /// <returns>One of the three; the earlier one wins a tie, as the format demands.</returns>
    private static int Nearest(int left, int up, int corner)
    {
        int smooth = left + up - corner;
        int fromLeft = Math.Abs(smooth - left), fromUp = Math.Abs(smooth - up), fromCorner = Math.Abs(smooth - corner);
        return fromLeft <= fromUp && fromLeft <= fromCorner ? left : fromUp <= fromCorner ? up : corner;
    }
}
