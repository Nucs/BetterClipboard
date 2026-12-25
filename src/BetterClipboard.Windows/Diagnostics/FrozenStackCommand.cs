using System.Globalization;
using System.Text;

namespace BetterClipboard.Windows.Diagnostics;

/// <summary>
/// <c>BetterClipboard.exe --read-frozen-stack pid:startTicks OUTPUT</c>: a short-lived process of this program that reads a
/// frozen BetterClipboard's UI thread stack (<see cref="FrozenStackReader"/>) for its freeze report and writes it to a file
/// (CLAUDE.md §2.86). The crash watcher starts it right before it ends the frozen app, and waits for it at most
/// <see cref="CrashWatchSystem.FrozenStackTimeout"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>A process of its own</b> because the runtime's debugging library is native code loaded into whoever reads: a fault in it
/// ends this helper, never the watcher, which then ends the frozen app and starts it again as before, with a report that says
/// where the UI thread stood could not be read.
/// </para>
/// <para>
/// A mode of the app's own program, run by <c>Program.Main</c> before anything else, like the crash watcher: no lock, no XAML,
/// no settings. The output file holds the stack (exit code <see cref="Done"/>) or the English reason there is none (exit code
/// <see cref="NoStack"/>), as UTF-8 without a byte order mark.
/// </para>
/// </remarks>
public static class FrozenStackCommand
{
    /// <summary>The switch that selects this mode; it must be the first argument.</summary>
    public const string Switch = "--read-frozen-stack";

    /// <summary>Exit code: the stack is in the output file.</summary>
    public const int Done = 0;

    /// <summary>Exit code: the command line is not a complete one (nothing was written).</summary>
    public const int BadArguments = 2;

    /// <summary>Exit code: no stack could be read; the output file says why.</summary>
    public const int NoStack = 3;

    /// <summary>Whether a command line is this mode's (<see cref="Switch"/> first).</summary>
    /// <param name="args">The process's arguments.</param>
    /// <returns>Whether it is.</returns>
    public static bool Matches(IReadOnlyList<string> args) =>
        args is { Count: > 0 } && string.Equals(args[0], Switch, StringComparison.Ordinal);

    /// <summary>The arguments the watcher passes (see the class summary).</summary>
    /// <param name="processId">The frozen app's process id.</param>
    /// <param name="startTicks">Its start time (UTC ticks).</param>
    /// <param name="outputPath">The file the stack goes to (a full path).</param>
    /// <returns>The arguments, one per item, <see cref="Switch"/> first.</returns>
    public static IReadOnlyList<string> Arguments(int processId, long startTicks, string outputPath) =>
        [Switch, string.Create(CultureInfo.InvariantCulture, $"{processId}:{startTicks}"), outputPath];

    /// <summary>Reads the stack and writes the output file (see the class remarks).</summary>
    /// <param name="args">The process's arguments: <see cref="Switch"/>, <c>pid:startTicks</c>, the output file's full path.</param>
    /// <returns><see cref="Done"/>, <see cref="NoStack"/> or <see cref="BadArguments"/>.</returns>
    public static int Run(IReadOnlyList<string> args)
    {
        if (args is not { Count: 3 } || !Matches(args) || !TryParseProcess(args[1], out int processId, out long startTicks)
            || !Path.IsPathFullyQualified(args[2]))
        {
            return BadArguments;
        }

        var result = FrozenStackReader.Read(processId, startTicks);
        try
        {
            File.WriteAllText(args[2], result.Stack ?? result.Problem ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nowhere to say it: the watcher reads a missing file as "no stack".
            return NoStack;
        }

        return result.Stack is not null ? Done : NoStack;
    }

    /// <summary>Reads <c>pid:startTicks</c>.</summary>
    /// <param name="text">The value.</param>
    /// <param name="processId">The id.</param>
    /// <param name="startTicks">The start time's ticks.</param>
    /// <returns>Whether the text was one (both numbers positive).</returns>
    private static bool TryParseProcess(string text, out int processId, out long startTicks)
    {
        processId = 0;
        startTicks = 0;
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon > 0
            && int.TryParse(text.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out processId) && processId > 0
            && long.TryParse(text.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out startTicks) && startTicks > 0;
    }
}
