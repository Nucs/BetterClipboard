namespace BetterClipboard.Core.Content;

/// <summary>
/// What the pastes of several cards hold for a terminal (CLAUDE.md §2.94), which takes nothing but text: a run of pictures and files is
/// their paths beside one another, as Windows Terminal writes files that are dropped on it, a run of texts is the texts. One after the
/// other they make one line.
/// </summary>
/// <remarks>
/// <para>
/// In a terminal a line break is an Enter: a shell runs what stands before it, and Windows Terminal asks before it pastes one. So no
/// path brings one along, unlike in "paste as text", where every path has a line of its own. Those inside the user's own texts stay,
/// and two texts side by side have one between them, as in every other paste.
/// </para>
/// <para>
/// <b>A paste of paths holds nothing but paths:</b> the space between a text and a path is the text's. Claude Code shows the pictures of
/// such a paste as attached pictures. With a text or only a line break among them it takes all of it for text (2.1.358, tried on
/// 2026-12-26).
/// </para>
/// <para>
/// The quotes are double ones: cmd, PowerShell and bash all read one word between them, and an AI agent takes them off. What they do not
/// keep from a shell is the name of a variable inside a path: %name% for cmd, $name for PowerShell and bash.
/// </para>
/// </remarks>
internal static class CommandLineText
{
    /// <summary>The text of every paste, to be pasted in this order.</summary>
    /// <param name="runs">
    /// The cards of every paste, read as files and texts, each with something left: files and texts take turns, for neighbors of one
    /// class share a paste.
    /// </param>
    /// <returns>One text for each run, none of them empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="runs"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string> Of(IReadOnlyList<IReadOnlyList<CardContent>> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return [.. runs.Select((run, index) => IsOfFiles(run) ? Paths(run) : Texts(run, afterPaths: index > 0, beforePaths: index < runs.Count - 1))];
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

    /// <summary>Whether a run is one of files and pictures.</summary>
    /// <param name="run">The run.</param>
    /// <returns><see langword="false"/> for one of texts.</returns>
    private static bool IsOfFiles(IReadOnlyList<CardContent> run) => run[0].Files.Count > 0;

    /// <summary>
    /// The paths of a run on one line. Two cards of it that are one file (a picture's card and a card of its file) make one path, as in
    /// a list of files; with a text between them they are in two runs, and each has its place.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <returns>The paths, without white space at either end.</returns>
    private static string Paths(IReadOnlyList<CardContent> run) => string.Join(' ', new CardContents(run).Files.Select(Quoted));

    /// <summary>
    /// The texts of a run as in every other paste, with the space that keeps them apart from the paths before and behind them: none where
    /// they begin or end with white space already, a line break included.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="afterPaths">Whether paths come before it.</param>
    /// <param name="beforePaths">Whether paths come behind it.</param>
    /// <returns>The text.</returns>
    private static string Texts(IReadOnlyList<CardContent> run, bool afterPaths, bool beforePaths)
    {
        string text = PastePlan.JoinLines(run.Select(card => card.Text!));
        string before = afterPaths && !char.IsWhiteSpace(text[0]) ? " " : string.Empty;
        string behind = beforePaths && !char.IsWhiteSpace(text[^1]) ? " " : string.Empty;
        return before + text + behind;
    }
}
