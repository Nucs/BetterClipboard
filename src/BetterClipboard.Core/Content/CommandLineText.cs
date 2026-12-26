using System.Text;

namespace BetterClipboard.Core.Content;

/// <summary>
/// Several cards as one text for a terminal (CLAUDE.md §2.94): the paths of pictures and files beside one another, as Windows Terminal
/// writes files that are dropped on it, and the texts in their places between them.
/// </summary>
/// <remarks>
/// <para>
/// In a terminal a line break is an Enter: a shell runs what stands before it, and Windows Terminal asks before it pastes one. So no
/// path brings one along, unlike in "paste as text", where every path has a line of its own. Those inside the user's own texts stay,
/// and two texts side by side have one between them, as in every other paste.
/// </para>
/// <para>
/// The quotes are double ones: cmd, PowerShell and bash all read one word between them, and an AI agent takes them off. Claude Code
/// shows such paths of pictures as attached pictures, but only while no text stands beside them, and none of them when each has a line
/// of its own (2.1.358, tried on 2026-12-26). What quotes do not keep from a shell is the name of a variable inside a path: %name% for
/// cmd, $name for PowerShell and bash.
/// </para>
/// </remarks>
internal static class CommandLineText
{
    /// <summary>Joins cards in the order they were chosen.</summary>
    /// <param name="cards">The cards, read as files and texts; one that has neither leaves no trace.</param>
    /// <returns>The text; empty when no card has anything.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> is <see langword="null"/>.</exception>
    public static string Of(IEnumerable<CardContent> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var line = new StringBuilder();
        bool afterText = false;

        // Neighbors that are one file (a picture's card and a card of its file) are there once, as in a list of files. Not across a
        // text: without the second path, the texts on either side of it would come together, and with them a line break.
        var neighbors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            if (card.Text is { Length: > 0 } text)
            {
                if (!afterText)
                {
                    AddApart(text);
                }
                else
                {
                    // The rule of PastePlan.JoinLines.
                    line.Append(PastePlan.EndsLine(line[^1]) ? string.Empty : "\r\n").Append(text);
                }

                afterText = true;
                neighbors.Clear();
                continue;
            }

            foreach (string path in card.Files.Where(neighbors.Add))
            {
                AddApart(Quoted(path));
                afterText = false;
            }
        }

        return line.ToString();

        // A space keeps a path and its neighbor apart, unless white space does already: a text may end in a line break, or begin with one.
        void AddApart(string piece)
        {
            if (line.Length > 0 && !char.IsWhiteSpace(line[^1]) && !char.IsWhiteSpace(piece[0]))
            {
                line.Append(' ');
            }

            line.Append(piece);
        }
    }

    /// <summary>
    /// A path as one word of a command line: in quotes unless it has nothing but letters, digits and the signs that paths are made of.
    /// Quotes too many do no harm; a sign without them that means something to some shell would.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>
    /// The path, or the path in quotes, there without a backslash at its end: right before the closing quote it would make that quote a
    /// part of the path, and the next path with it. A folder is found without one.
    /// </returns>
    internal static string Quoted(string path) =>
        path.All(sign => char.IsLetterOrDigit(sign) || sign is '\\' or '/' or ':' or '.' or '_' or '-') ? path : $"\"{path.TrimEnd('\\')}\"";
}
