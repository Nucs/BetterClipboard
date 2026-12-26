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
/// <b>No text in a paste of paths:</b> Claude Code shows the pictures of such a paste as attached pictures. With a text or only a line
/// break among them it takes all of it for text; the space before them does no harm (2.1.358, tried on 2026-12-26).
/// </para>
/// <para>
/// <b>The space between a text and a path begins the paste that comes second,</b> never ends the first: Windows Terminal cuts white space
/// off the end of what it pastes (its setting <c>trimPaste</c>, on by default; 1.25 for a shell, 1.18 for every program), and
/// "compare " and the path behind it stood there as one word. A line break at the end of a text goes the same way. So paths behind a text
/// have a space in front whatever the text ends with; where nothing is cut off, there are two, which no shell minds.
/// </para>
/// <para>
/// <b>Every path stands in quotes,</b> also one that has nothing but letters: bash takes every backslash out of a path without them, and
/// Git Bash and WSL run in Windows Terminal like every other shell. They are double ones: cmd, PowerShell and bash all read one word
/// between them, and an AI agent takes them off. What they do not keep from a shell is the name of a variable inside a path, %name% for
/// cmd and $name for PowerShell and bash, nor from bash an exclamation mark and one of the two backslashes that a network path begins with.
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
        return [.. runs.Select((run, index) => IsOfFiles(run) ? Paths(run, afterText: index > 0) : Texts(run, afterPaths: index > 0))];
    }

    /// <summary>A path as one word of a command line, whatever it is made of.</summary>
    /// <param name="path">The path.</param>
    /// <returns>
    /// The path in quotes. A backslash at its end, which a drive has, is there twice: a single one right before the closing quote would make
    /// that quote a part of the path, and the next path with it. Programs, cmd, PowerShell and bash all read the two as one.
    /// </returns>
    internal static string Quoted(string path) => $"\"{path}{path[path.TrimEnd('\\').Length..]}\"";

    /// <summary>Whether a run is one of files and pictures.</summary>
    /// <param name="run">The run.</param>
    /// <returns><see langword="false"/> for one of texts.</returns>
    private static bool IsOfFiles(IReadOnlyList<CardContent> run) => run[0].Files.Count > 0;

    /// <summary>
    /// The paths of a run on one line. Two cards of it that are one file (a picture's card and a card of its file) make one path, as in
    /// a list of files; with a text between them they are in two runs, and each has its place.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="afterText">Whether a text comes before it.</param>
    /// <returns>The paths, behind a space when a text comes before them.</returns>
    private static string Paths(IReadOnlyList<CardContent> run, bool afterText) =>
        (afterText ? " " : string.Empty) + string.Join(' ', new CardContents(run).Files.Select(Quoted));

    /// <summary>
    /// The texts of a run as in every other paste, behind the space that keeps them apart from paths before them. A text that begins with
    /// white space, a line break included, needs none: no terminal cuts anything off there.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="afterPaths">Whether paths come before it.</param>
    /// <returns>The text.</returns>
    private static string Texts(IReadOnlyList<CardContent> run, bool afterPaths)
    {
        string text = PastePlan.JoinLines(run.Select(card => card.Text!));
        return afterPaths && !char.IsWhiteSpace(text[0]) ? " " + text : text;
    }
}
