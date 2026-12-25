using System.Globalization;
using System.Text;

namespace BetterClipboard.Core.Content;

/// <summary>
/// Reads Windows' <c>HTML Format</c> (CF_HTML) payload: a UTF-8 document preceded by an ASCII header
/// (<c>Version:</c>, <c>StartHTML:</c>, <c>EndHTML:</c>, <c>StartFragment:</c>, <c>EndFragment:</c>) whose
/// offsets are <b>byte</b> positions into the whole payload.
/// </summary>
/// <remarks>
/// Producers are sloppy — offsets of <c>-1</c>, missing keys, offsets past the end, a trailing NUL — so every
/// step degrades gracefully: fragment → whole HTML → everything after the header, never an exception.
/// </remarks>
public static class HtmlClipboardFormat
{
    /// <summary>
    /// Extracts what the user actually copied (the fragment), falling back to the full HTML.
    /// </summary>
    /// <param name="data">The raw CF_HTML bytes.</param>
    /// <returns>The HTML text (possibly empty).</returns>
    public static string ExtractFragment(ReadOnlySpan<byte> data)
    {
        // Some producers include the terminating NUL in the payload.
        int length = data.IndexOf((byte)0);
        if (length >= 0)
        {
            data = data[..length];
        }

        var header = ReadHeader(data, out int headerEnd);
        if (TrySlice(data, header, "StartFragment", "EndFragment", out var fragment) ||
            TrySlice(data, header, "StartHTML", "EndHTML", out fragment))
        {
            return Encoding.UTF8.GetString(fragment);
        }

        return Encoding.UTF8.GetString(data[headerEnd..]);
    }

    /// <summary>
    /// Puts HTML in front of the fragment, so that a target pastes it together with what was copied, and writes the header's
    /// offsets anew: they count bytes, and a target cuts wherever they point.
    /// </summary>
    /// <remarks>
    /// Everything else stays byte for byte, the other header lines (<c>SourceURL</c>, on which Office and browsers rely for
    /// relative links) among it. A payload whose header does not tell where its fragment is comes back unchanged: a line break
    /// less is better than HTML cut in the wrong place.
    /// </remarks>
    /// <param name="data">The raw CF_HTML bytes; not changed.</param>
    /// <param name="html">What to put in front.</param>
    /// <returns>The new payload, or <paramref name="data"/> itself.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static byte[] InsertBeforeFragment(byte[] data, string html)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(html);
        var header = ReadHeader(data, out int headerEnd);
        if (!header.TryGetValue("StartFragment", out long start) || !header.TryGetValue("EndFragment", out long end) ||
            start < headerEnd || end < start || end > data.Length)
        {
            return data;
        }

        // Latin-1 maps every byte to one character and back: the lines that stay keep their bytes whatever encoding they are in.
        byte[] inserted = Encoding.UTF8.GetBytes(html);
        string[] lines = Encoding.Latin1.GetString(data, 0, headerEnd).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        int newHeaderEnd = Header(static (_, _) => 0).Length;
        string newHeader = Header((offset, isEnd) => offset + newHeaderEnd - headerEnd + (offset > start || (isEnd && offset == start) ? inserted.Length : 0));
        return
        [
            .. Encoding.Latin1.GetBytes(newHeader),
            .. data.AsSpan(headerEnd, (int)start - headerEnd),
            .. inserted,
            .. data.AsSpan((int)start),
        ];

        // The header with every offset replaced. Always ten digits (what Windows' own sample writes), so its length is known
        // before the offsets are. -1 stands for "not there" and stays. Where nothing was copied the fragment ends where it
        // starts: its end moves all the same, or the inserted part would lie outside.
        string Header(Func<long, bool, long> newOffset) => string.Concat(lines.Select(line =>
        {
            int colon = line.IndexOf(':');
            string key = colon < 0 ? line : line[..colon].Trim();
            return OffsetKeys.Contains(key) && header.TryGetValue(key, out long offset) && offset >= 0
                ? $"{key}:{newOffset(offset, key.StartsWith("End", StringComparison.OrdinalIgnoreCase)).ToString("D10", CultureInfo.InvariantCulture)}\r\n"
                : line + "\r\n";
        }));
    }

    /// <summary>The header lines that hold a byte position and move with the document.</summary>
    private static readonly HashSet<string> OffsetKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartHTML", "EndHTML", "StartFragment", "EndFragment", "StartSelection", "EndSelection",
    };

    /// <summary>Parses the leading <c>Key:Value</c> lines.</summary>
    /// <param name="data">Payload.</param>
    /// <param name="headerEnd">Byte offset just past the header lines.</param>
    /// <returns>Numeric header values by key (case-insensitive).</returns>
    private static Dictionary<string, long> ReadHeader(ReadOnlySpan<byte> data, out int headerEnd)
    {
        var values = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        int position = 0;
        while (position < data.Length && data[position] != (byte)'<')
        {
            int lineEnd = data[position..].IndexOfAny((byte)'\r', (byte)'\n');
            var line = lineEnd < 0 ? data[position..] : data.Slice(position, lineEnd);
            int colon = line.IndexOf((byte)':');
            if (colon <= 0)
            {
                break; // not a header line: the document starts here
            }

            var key = Encoding.ASCII.GetString(line[..colon]).Trim();
            if (long.TryParse(Encoding.ASCII.GetString(line[(colon + 1)..]).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            {
                values[key] = value;
            }

            position += lineEnd < 0 ? line.Length : lineEnd;
            while (position < data.Length && data[position] is (byte)'\r' or (byte)'\n')
            {
                position++;
            }
        }

        headerEnd = position;
        return values;
    }

    /// <summary>Slices <c>[start, end)</c> when both header offsets are present and sane.</summary>
    /// <param name="data">Payload.</param>
    /// <param name="header">Parsed header.</param>
    /// <param name="startKey">Start offset key.</param>
    /// <param name="endKey">End offset key.</param>
    /// <param name="slice">The slice when valid.</param>
    /// <returns>Whether a non-empty, in-bounds slice was found.</returns>
    private static bool TrySlice(ReadOnlySpan<byte> data, Dictionary<string, long> header, string startKey, string endKey, out ReadOnlySpan<byte> slice)
    {
        slice = default;
        if (!header.TryGetValue(startKey, out long start) || !header.TryGetValue(endKey, out long end) ||
            start < 0 || end <= start || start >= data.Length)
        {
            return false;
        }

        slice = data[(int)start..(int)Math.Min(end, data.Length)];
        return true;
    }
}
