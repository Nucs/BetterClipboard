using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What several cards are as one text for a terminal (<see cref="CommandLineText"/>): where a space stands, where a line break, and
/// which paths need quotes.
/// </summary>
public sealed class CommandLineTextTests
{
    /// <summary>Begins a card of files in the rows below; its paths follow, with a "|" between two of them.</summary>
    private const string Files = "files:";

    /// <summary>
    /// What the terminal gets, and the cards it is made of in their order: files (<see cref="Files"/>) or a text.
    /// </summary>
    public static TheoryData<string, string[]> Lines => new()
    {
        // Pictures and files: one line, whatever the cards.
        { @"C:\1.png C:\2.png C:\3.png", [@"files:C:\1.png", @"files:C:\2.png", @"files:C:\3.png"] },
        { "\"C:\\my shots\\1.png\" C:\\a.txt \"C:\\b & c.txt\" C:\\2.png", [@"files:C:\my shots\1.png", @"files:C:\a.txt|C:\b & c.txt", @"files:C:\2.png"] },

        // A text keeps its place, a space away from the paths.
        { @"a C:\1.png C:\2.png b", ["a", @"files:C:\1.png", @"files:C:\2.png", "b"] },
        { @"a C:\1.png b", ["a", @"files:C:\1.png", "b"] },
        { @"C:\1.png b C:\2.png", [@"files:C:\1.png", "b", @"files:C:\2.png"] },

        // Two texts side by side have a line each, as in every paste; the paths behind them go on in the last one's.
        { "a\r\nb C:\\1.png C:\\2.png", ["a", "b", @"files:C:\1.png", @"files:C:\2.png"] },
        { "a C:\\1.png b\r\nc", ["a", @"files:C:\1.png", "b", "c"] },
        { "a\r\nb C:\\1.png", ["a\r\n", "b", @"files:C:\1.png"] },

        // What parts the two already needs no space on top, on either side of the seam.
        { "a\r\nC:\\1.png", ["a\r\n", @"files:C:\1.png"] },
        { "a\nC:\\1.png", ["a\n", @"files:C:\1.png"] },
        { "a C:\\1.png", ["a ", @"files:C:\1.png"] },
        { "a\tC:\\1.png", ["a\t", @"files:C:\1.png"] },
        { "C:\\1.png\r\nb", [@"files:C:\1.png", "\r\nb"] },
        { "C:\\1.png  b", [@"files:C:\1.png", "  b"] },
        { "C:\\1.png C:\\2.png", [@"files:C:\1.png", " ", @"files:C:\2.png"] },

        // A text stays as it is, whatever it has inside and at its end.
        { "a \"b\"\nc C:\\1.png d\r\n", ["a \"b\"\nc", @"files:C:\1.png", "d\r\n"] },

        // Neighbors that are one file, a picture's card and a card of its file, are there once, as in a list of files.
        { @"C:\1.png C:\2.png", [@"files:C:\1.png", @"files:c:\1.PNG|C:\2.png"] },

        // With a text between them each has its place: left out, two texts would come together, and with them a line break.
        { @"C:\1.png a C:\1.png b", [@"files:C:\1.png", "a", @"files:C:\1.png", "b"] },

        // A card with nothing left has no place at all.
        { @"a C:\1.png", ["a", Files, @"files:C:\1.png"] },
    };

    /// <summary>
    /// The paths stand beside one another and the texts between them, and no line break comes in that is not the user's own: in a
    /// terminal it would be an Enter.
    /// </summary>
    /// <param name="expected">What the terminal gets.</param>
    /// <param name="cards">The cards.</param>
    [Theory]
    [MemberData(nameof(Lines))]
    public void Of_StandsOnOneLine(string expected, string[] cards) => Assert.Equal(expected, CommandLineText.Of(cards.Select(Card)));

    /// <summary>
    /// A path is one word to a shell: with a space or a sign that means something to one it stands in quotes, and without any it goes
    /// as it is, letters of every alphabet included.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="needsQuotes">Whether it needs them.</param>
    [Theory]
    [InlineData(@"C:\BC-TEST\shot_1.v2.png", false)]
    [InlineData(@"C:/BC-TEST/a.png", false)]
    [InlineData(@"C:\BC-TEST\folder", false)]
    [InlineData(@"D:\", false)]
    [InlineData(@"\\bc-test\share\a.png", false)]
    [InlineData("C:\\BC-TEST\\\u05E6\u05D9\u05DC\u05D5\u05DD.png", false)]
    [InlineData("C:\\BC-TEST\\\u622A\u56FE2.png", false)]
    [InlineData(@"C:\BC TEST\a.png", true)]
    [InlineData(@"\\bc-test\my share\a.png", true)]
    [InlineData(@"C:\BC-TEST\a&b.png", true)]
    [InlineData(@"C:\BC-TEST\it's.png", true)]
    [InlineData(@"C:\BC-TEST\100%.png", true)]
    [InlineData(@"C:\BC-TEST\a,b.png", true)]
    [InlineData(@"C:\BC-TEST\a(1).png", true)]
    [InlineData(@"C:\BC-TEST\a;b.png", true)]
    [InlineData(@"C:\BC-TEST\$a.png", true)]
    [InlineData(@"C:\BC-TEST\a^b.png", true)]
    [InlineData(@"C:\BC-TEST\a=b.png", true)]
    [InlineData(@"C:\BC-TEST\[a].png", true)]
    [InlineData(@"C:\BC-TEST\#a!.png", true)]
    [InlineData("C:\\BC-TEST\\a`b.png", true)]
    [InlineData("C:\\BC-TEST\\\U0001F600.png", true)]
    public void Quoted_MakesAPathOneWord(string path, bool needsQuotes) => Assert.Equal(needsQuotes ? $"\"{path}\"" : path, CommandLineText.Quoted(path));

    /// <summary>
    /// A backslash right in front of the closing quote takes its meaning away, and the next path would belong to this one: a folder
    /// whose path ends in one goes without it. Outside quotes it does no harm, and a drive needs it.
    /// </summary>
    [Fact]
    public void Quoted_NeverEndsInABackslash()
    {
        Assert.Equal("\"\\\\bc-test\\my share\"", CommandLineText.Quoted(@"\\bc-test\my share\"));
        Assert.Equal(@"D:\", CommandLineText.Quoted(@"D:\"));
    }

    /// <summary>A card of the rows above.</summary>
    /// <param name="row">Its files or its text.</param>
    /// <returns>The card's content.</returns>
    private static CardContent Card(string row)
    {
        var card = new ChosenCard(new ClipEntry { Id = 1 });
        return row.StartsWith(Files, StringComparison.Ordinal)
            ? new CardContent(card, row[Files.Length..].Split('|', StringSplitOptions.RemoveEmptyEntries), null)
            : new CardContent(card, [], row);
    }
}
