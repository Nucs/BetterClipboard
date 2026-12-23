using System.Buffers.Binary;

namespace BetterClipboard.Core.Integrations;

/// <summary>
/// Finds out whether a picture's end is among the bytes of a file, by going through the format's own parts one after the
/// other: exact wherever the file stops, and whatever lies behind the picture.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not just look at the last bytes.</b> A file that is still being written can stop at bytes that look like an end: a
/// GIF's is a single byte, which one in 256 cuts hits, and a JPEG's is there after the small preview many have at their
/// beginning. And a picture can have something behind its end: a program saved a smaller picture over a larger one without
/// cutting off the rest (Snipping Tool itself did, for a while), or added notes of its own.
/// </para>
/// <para>
/// Only the parts' sizes are read, never the picture, so this costs next to nothing.
/// </para>
/// </remarks>
internal static class PictureEnd
{
    /// <summary>Whether a PNG has its last chunk.</summary>
    /// <param name="bytes">The file, from its signature on.</param>
    /// <returns>
    /// Whether it is all there: <see langword="false"/> when the bytes run out before; <see langword="null"/> when it is not
    /// built as the format says.
    /// </returns>
    public static bool? IsInPng(ReadOnlySpan<byte> bytes)
    {
        // Signature, then chunks: four bytes size, four letters, the data, four bytes checksum.
        const int around = 12;
        for (long at = 8; at + around <= bytes.Length;)
        {
            var chunk = bytes[(int)at..];
            var name = chunk.Slice(4, 4);
            if (name.SequenceEqual("IEND"u8))
            {
                return true;
            }

            foreach (byte letter in name)
            {
                if (!char.IsAsciiLetter((char)letter))
                {
                    return null;
                }
            }

            at += around + (long)BinaryPrimitives.ReadUInt32BigEndian(chunk);
        }

        return false;
    }

    /// <summary>Whether a JPEG has its end-of-image marker, after all of its scans.</summary>
    /// <param name="bytes">The file, from its first marker on.</param>
    /// <returns>As for <see cref="IsInPng"/>.</returns>
    public static bool? IsInJpeg(ReadOnlySpan<byte> bytes)
    {
        const byte mark = 0xFF, start = 0xD8, end = 0xD9, scan = 0xDA;
        int at = 0;
        while (at < bytes.Length)
        {
            if (bytes[at] != mark)
            {
                return null; // some programs leave a few bytes between two parts, which decoders skip
            }

            // Any number of FF may stand before a marker.
            while (at < bytes.Length && bytes[at] == mark)
            {
                at++;
            }

            if (at == bytes.Length)
            {
                return false;
            }

            byte marker = bytes[at++];
            if (marker == end)
            {
                return true;
            }

            if (marker is start or 0x01 || IsRestart(marker))
            {
                continue; // these stand alone
            }

            // A part with its size, which counts the two bytes it is written in.
            if (at + 2 > bytes.Length)
            {
                return false;
            }

            int size = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
            if (size < 2)
            {
                return null;
            }

            at += size;
            if (marker != scan)
            {
                continue;
            }

            // The picture itself has no size: it goes on until a marker that is neither a restart nor an FF of its own data,
            // which is followed by a zero.
            while (true)
            {
                int next = at < bytes.Length ? bytes[at..].IndexOf(mark) : -1;
                if (next < 0 || at + next + 1 >= bytes.Length)
                {
                    return false;
                }

                at += next;
                if (bytes[at + 1] is not 0 and var after && !IsRestart(after))
                {
                    break;
                }

                at += 2;
            }
        }

        return false;

        static bool IsRestart(byte marker) => marker is >= 0xD0 and <= 0xD7;
    }

    /// <summary>Whether a GIF has its trailer, after all of its pictures.</summary>
    /// <param name="bytes">The file, from its signature on.</param>
    /// <returns>As for <see cref="IsInPng"/>.</returns>
    public static bool? IsInGif(ReadOnlySpan<byte> bytes)
    {
        const byte picture = 0x2C, extension = 0x21, trailer = 0x3B;
        if (bytes.Length < 13)
        {
            return false;
        }

        int at = 13 + ColorsOf(bytes[10]);
        while (at < bytes.Length)
        {
            switch (bytes[at++])
            {
                case trailer:
                    return true;

                case picture:
                    if (at + 9 > bytes.Length)
                    {
                        return false;
                    }

                    at += 10 + ColorsOf(bytes[at + 8]); // place, size and flags, its own colors, the code size
                    break;

                case extension:
                    at++; // its kind
                    break;

                default:
                    return null;
            }

            // Blocks of up to 255 bytes, each after its size, until an empty one.
            while (at < bytes.Length && bytes[at] != 0)
            {
                at += 1 + bytes[at];
            }

            at++;
        }

        return false;

        // The size of a table of colors, by the flags that say whether there is one.
        static int ColorsOf(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);
    }
}
