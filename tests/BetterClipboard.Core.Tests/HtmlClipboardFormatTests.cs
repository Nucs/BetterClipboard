using System.Globalization;
using System.Text;
using BetterClipboard.Core.Content;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Putting something in front of what was copied as HTML (<see cref="HtmlClipboardFormat.InsertBeforeFragment"/>): the
/// header counts bytes, so a wrong offset makes a target cut the text in the middle.
/// </summary>
public sealed class HtmlClipboardFormatTests
{
    /// <summary>
    /// The fragment comes back with the insertion in front, whatever its letters, and the rest of the document and of the
    /// header is the same as before.
    /// </summary>
    /// <param name="fragment">What was copied.</param>
    [Theory]
    [InlineData("<b>BC-TEST</b>")]
    [InlineData("שלום 你好 é")]
    [InlineData("BC-TEST")]
    public void Insert_MovesTheOffsets(string fragment)
    {
        byte[] before = Build(fragment);
        byte[] after = HtmlClipboardFormat.InsertBeforeFragment(before, "<br>é");

        Assert.Equal("<br>é" + fragment, HtmlClipboardFormat.ExtractFragment(after));
        var (header, html) = Split(after);
        Assert.Equal("<html><body>\r\n<!--StartFragment--><br>é" + fragment + "<!--EndFragment-->\r\n</body></html>", html);
        Assert.Contains("SourceURL:https://example.com/a:b?c=1\r\n", header, StringComparison.Ordinal);
        Assert.StartsWith("Version:0.9\r\n", header, StringComparison.Ordinal);
    }

    /// <summary>
    /// The numbers of a header may have any width: other programs than Windows' sample write them without zeros in front.
    /// </summary>
    [Fact]
    public void Insert_IntoAHeaderWithShortNumbers()
    {
        byte[] before = Build("BC-TEST", digits: 1);
        byte[] after = HtmlClipboardFormat.InsertBeforeFragment(before, "<br>");

        Assert.Equal("<br>BC-TEST", HtmlClipboardFormat.ExtractFragment(after));
        Assert.Equal("<html><body>\r\n<!--StartFragment--><br>BC-TEST<!--EndFragment-->\r\n</body></html>", Split(after).Html);
    }

    /// <summary>A selection's offsets move too, a NUL at the end stays, and "-1" still means "not there".</summary>
    [Fact]
    public void Insert_KeepsWhatElseIsThere()
    {
        const string Html = "<p>BC-TEST</p>";
        const string Header = "Version:1.0\nStartHTML:-1\nEndHTML:-1\nStartFragment:{0:D4}\nEndFragment:{1:D4}\nStartSelection:{2:D4}\nEndSelection:{1:D4}\n";
        int length = string.Format(CultureInfo.InvariantCulture, Header, 0, 0, 0).Length;
        byte[] before = Encoding.UTF8.GetBytes(string.Format(CultureInfo.InvariantCulture, Header, length, length + Html.Length, length + 3) + Html + "\0");
        string after = Encoding.UTF8.GetString(HtmlClipboardFormat.InsertBeforeFragment(before, "<br>"));

        int newLength = after.IndexOf('<', StringComparison.Ordinal);
        Assert.Equal("<br>" + Html + "\0", after[newLength..]);
        Assert.Contains("StartHTML:-1\r\nEndHTML:-1\r\n", after, StringComparison.Ordinal);
        Assert.Contains($"StartFragment:{newLength:D10}\r\nEndFragment:{newLength + 4 + Html.Length:D10}\r\n", after, StringComparison.Ordinal);
        Assert.Contains($"StartSelection:{newLength + 4 + 3:D10}\r\nEndSelection:{newLength + 4 + Html.Length:D10}\r\n", after, StringComparison.Ordinal);
    }

    /// <summary>An empty fragment holds the insertion alone afterwards: its end moves although it is where its start is.</summary>
    [Fact]
    public void Insert_IntoAnEmptyFragment() =>
        Assert.Equal("<br>", HtmlClipboardFormat.ExtractFragment(HtmlClipboardFormat.InsertBeforeFragment(Build(string.Empty), "<br>")));

    /// <summary>A header that does not say where the fragment is, or says something impossible, leaves the payload alone.</summary>
    /// <param name="payload">The payload.</param>
    [Theory]
    [InlineData("<b>BC-TEST</b>")]
    [InlineData("")]
    [InlineData("Version:0.9\r\nStartHTML:0\r\nEndHTML:9\r\n<b>BC-TEST</b>")]
    [InlineData("Version:0.9\r\nStartFragment:-1\r\nEndFragment:-1\r\n<b>BC-TEST</b>")]
    [InlineData("Version:0.9\r\nStartFragment:3\r\nEndFragment:50\r\n<b>BC-TEST</b>")]
    [InlineData("Version:0.9\r\nStartFragment:50\r\nEndFragment:49\r\n<b>BC-TEST</b>")]
    [InlineData("Version:0.9\r\nStartFragment:50\r\nEndFragment:9999\r\n<b>BC-TEST</b>")]
    public void Insert_LeavesABrokenPayloadAlone(string payload)
    {
        byte[] data = Encoding.UTF8.GetBytes(payload);
        Assert.Same(data, HtmlClipboardFormat.InsertBeforeFragment(data, "<br>"));
    }

    /// <summary>Builds what a browser puts on the clipboard for a selection.</summary>
    /// <param name="fragment">The selection's HTML.</param>
    /// <param name="digits">The width of the header's numbers.</param>
    /// <returns>The payload.</returns>
    internal static byte[] Build(string fragment, int digits = 10)
    {
        const string Before = "<html><body>\r\n<!--StartFragment-->";
        const string After = "<!--EndFragment-->\r\n</body></html>";
        int length = 0;
        string header = string.Empty;

        // With short numbers the header's length depends on the numbers, and they on its length: a few rounds settle it.
        for (int round = 0; round < 4; round++)
        {
            int start = length + Before.Length;
            int end = start + Encoding.UTF8.GetByteCount(fragment);
            header = $"Version:0.9\r\nStartHTML:{Number(length)}\r\nEndHTML:{Number(end + After.Length)}\r\n" +
                $"StartFragment:{Number(start)}\r\nEndFragment:{Number(end)}\r\nSourceURL:https://example.com/a:b?c=1\r\n";
            length = header.Length;
        }

        return Encoding.UTF8.GetBytes(header + Before + fragment + After);

        string Number(int value) => value.ToString("D" + digits, CultureInfo.InvariantCulture);
    }

    /// <summary>Cuts a payload where its header says that the HTML begins and ends, as a target does.</summary>
    /// <param name="data">The payload.</param>
    /// <returns>The header's text and the HTML.</returns>
    private static (string Header, string Html) Split(byte[] data)
    {
        string header = Encoding.UTF8.GetString(data);
        return (header[..Offset("StartHTML")], Encoding.UTF8.GetString(data, Offset("StartHTML"), Offset("EndHTML") - Offset("StartHTML")));

        int Offset(string key)
        {
            int at = header.IndexOf(key + ":", StringComparison.Ordinal) + key.Length + 1;
            return int.Parse(header.AsSpan(at, header.IndexOf('\r', at) - at), NumberStyles.None, CultureInfo.InvariantCulture);
        }
    }
}
