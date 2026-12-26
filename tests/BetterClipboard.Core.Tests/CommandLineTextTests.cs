using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What the pastes of several cards hold for a terminal (<see cref="CommandLineText"/>): where a space stands and in which paste, where a
/// line break, and that every path is one word in quotes.
/// </summary>
public sealed class CommandLineTextTests
{
    /// <summary>Begins a card of files in the rows below; its paths follow, with a "|" between two of them.</summary>
    private const string Files = "files:";

    /// <summary>
    /// The line the terminal shows in the end, with ' for the quotes round a path (<see cref="WithQuotes"/>), and the cards it is made of in
    /// their order: files (<see cref="Files"/>) or a text.
    /// </summary>
    public static TheoryData<string, string[]> Lines => new()
    {
        // Pictures and files: one line, whatever the cards.
        { @"'C:\1.png' 'C:\2.png' 'C:\3.png'", [@"files:C:\1.png", @"files:C:\2.png", @"files:C:\3.png"] },
        { @"'C:\my shots\1.png' 'C:\a.txt' 'C:\b & c.txt' 'C:\2.png'", [@"files:C:\my shots\1.png", @"files:C:\a.txt|C:\b & c.txt", @"files:C:\2.png"] },

        // A text keeps its place, a space away from the paths.
        { @"a 'C:\1.png' 'C:\2.png' b", ["a", @"files:C:\1.png", @"files:C:\2.png", "b"] },
        { @"a 'C:\1.png' b", ["a", @"files:C:\1.png", "b"] },
        { @"'C:\1.png' b 'C:\2.png'", [@"files:C:\1.png", "b", @"files:C:\2.png"] },

        // Two texts side by side have a line each, as in every paste; the paths behind them go on in the last one's.
        { "a\r\nb 'C:\\1.png' 'C:\\2.png'", ["a", "b", @"files:C:\1.png", @"files:C:\2.png"] },
        { "a 'C:\\1.png' b\r\nc", ["a", @"files:C:\1.png", "b", "c"] },
        { "a\r\nb 'C:\\1.png'", ["a\r\n", "b", @"files:C:\1.png"] },

        // White space at the end of a text may be gone when the terminal has pasted it, so a path has its space there all the same. At the
        // beginning of a text it stays, and needs none on top.
        { "a\r\n 'C:\\1.png'", ["a\r\n", @"files:C:\1.png"] },
        { "a\n 'C:\\1.png'", ["a\n", @"files:C:\1.png"] },
        { "a  'C:\\1.png'", ["a ", @"files:C:\1.png"] },
        { "a\t 'C:\\1.png'", ["a\t", @"files:C:\1.png"] },
        { "'C:\\1.png'\r\nb", [@"files:C:\1.png", "\r\nb"] },
        { "'C:\\1.png'  b", [@"files:C:\1.png", "  b"] },
        { "'C:\\1.png'  'C:\\2.png'", [@"files:C:\1.png", " ", @"files:C:\2.png"] },

        // A text stays as it is, whatever it has inside and at its end.
        { "a \"b\"\nc 'C:\\1.png' d\r\n", ["a \"b\"\nc", @"files:C:\1.png", "d\r\n"] },

        // Neighbors that are one file, a picture's card and a card of its file, are there once, as in a list of files.
        { @"'C:\1.png' 'C:\2.png'", [@"files:C:\1.png", @"files:c:\1.PNG|C:\2.png"] },

        // With a text between them each has its place.
        { @"'C:\1.png' a 'C:\1.png' b", [@"files:C:\1.png", "a", @"files:C:\1.png", "b"] },
    };

    /// <summary>
    /// Pasted one after the other, the paths stand beside one another and the texts between them, and no line break comes in that is not
    /// the user's own: in a terminal it would be an Enter. A paste of paths holds nothing else but the space before them. And every paste
    /// begins apart from the one before it: Windows Terminal cuts white space off the end of what it pastes, and a word and the path
    /// behind it stood there as one (found in the live round of 2026-12-26).
    /// </summary>
    /// <param name="expected">The line in the end, with ' for the quotes round a path.</param>
    /// <param name="cards">The cards.</param>
    [Theory]
    [MemberData(nameof(Lines))]
    public void Of_MakesOneLine(string expected, string[] cards)
    {
        var runs = Runs(cards);
        var pastes = CommandLineText.Of(runs);

        Assert.Equal(WithQuotes(expected), string.Concat(pastes));
        Assert.All(pastes.Skip(1), paste => Assert.True(char.IsWhiteSpace(paste[0]), paste));
        Assert.All(runs.Zip(pastes).Where(run => run.First[0].Files.Count > 0), run => Assert.Equal(
            string.Join(' ', run.First.SelectMany(card => card.Files).Distinct(StringComparer.OrdinalIgnoreCase).Select(CommandLineText.Quoted)), run.Second.TrimStart(' ')));
    }

    /// <summary>
    /// The space between a text and a path begins the paste that comes second, whichever of the two it is. The first paste begins as it
    /// is, and none is given a space at its end, where it would be lost.
    /// </summary>
    [Fact]
    public void Of_BeginsTheNextPasteWithTheSpace()
    {
        Assert.Equal(["a", WithQuotes(@" 'C:\1.png' 'C:\2.png'"), " b"], CommandLineText.Of(Runs("a", @"files:C:\1.png", @"files:C:\2.png", "b")));
        Assert.Equal([WithQuotes(@"'C:\1.png'"), " a\r\nb", WithQuotes(@" 'C:\2.png'")], CommandLineText.Of(Runs(@"files:C:\1.png", "a", "b", @"files:C:\2.png")));
        Assert.Equal(["a\r\n", WithQuotes(@" 'C:\1.png'"), "\tb"], CommandLineText.Of(Runs("a\r\n", @"files:C:\1.png", "\tb")));
        Assert.Equal([WithQuotes(@"'C:\1.png'"), " ", WithQuotes(@" 'C:\2.png'")], CommandLineText.Of(Runs(@"files:C:\1.png", " ", @"files:C:\2.png")));
        Assert.Equal(["a\r\nb"], CommandLineText.Of(Runs("a", "b")));
    }

    /// <summary>
    /// A path is one word to a shell, in quotes even where it has nothing but letters: a shell of Linux' kind, Git Bash or WSL's, takes the
    /// backslashes out of a path that has none.
    /// </summary>
    /// <param name="path">The path.</param>
    [Theory]
    [InlineData(@"C:\BC-TEST\shot_1.v2.png")]
    [InlineData(@"C:/BC-TEST/a.png")]
    [InlineData(@"C:\BC-TEST\folder")]
    [InlineData(@"\\bc-test\share\a.png")]
    [InlineData("C:\\BC-TEST\\\u05E6\u05D9\u05DC\u05D5\u05DD.png")]
    [InlineData(@"C:\BC TEST\a&b (1).png")]
    public void Quoted_MakesAPathOneWord(string path) => Assert.Equal($"\"{path}\"", CommandLineText.Quoted(path));

    /// <summary>
    /// A backslash right in front of the closing quote takes its meaning away, and the next path would belong to this one. Twice it is
    /// one backslash again, which a drive needs: <c>D:</c> alone is the folder one was in there last.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="quoted">The word it becomes, with ' for the quotes.</param>
    [Theory]
    [InlineData(@"D:\", @"'D:\\'")]
    [InlineData(@"\\bc-test\my share\", @"'\\bc-test\my share\\'")]
    [InlineData(@"C:\BC-TEST\\", @"'C:\BC-TEST\\\\'")]
    public void Quoted_KeepsItsClosingQuote(string path, string quoted) => Assert.Equal(WithQuotes(quoted), CommandLineText.Quoted(path));

    /// <summary>Puts real quotes in place of the ' of a row, which can be read without a backslash before each of them.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The text as the terminal gets it.</returns>
    private static string WithQuotes(string row) => row.Replace('\'', '"');

    /// <summary>The cards of the rows above, neighbors of one class together, as the plan cuts them.</summary>
    /// <param name="cards">The cards.</param>
    /// <returns>The runs.</returns>
    private static List<List<CardContent>> Runs(params string[] cards)
    {
        var runs = new List<List<CardContent>>();
        foreach (var card in cards.Select(Card))
        {
            if (runs.Count == 0 || runs[^1][0].Files.Count > 0 != card.Files.Count > 0)
            {
                runs.Add([]);
            }

            runs[^1].Add(card);
        }

        return runs;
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
