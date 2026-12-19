using System.Text;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Editing;

/// <summary>
/// The rules of the panel's editor (Edit, F2; CLAUDE.md §2.71): which cards can be edited, which edits must be saved as a
/// new card, how an edited text keeps the original's line breaks, and how a file list is read back from its lines. Pure,
/// so the rules are unit-tested; the store and the history service apply them (<see cref="Services.ClipHistoryService.SaveEditAsync"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>What can be edited</b> (the owner's choice, 2026-11-27: "Text, links, paths, colors", "Formatted text", "File lists";
/// not images): plain text and everything classified from it — links, colors, text that is nothing but paths — and the
/// shell and prompt tabs' commands and prompts; formatted text (a Word or web copy) through its plain text, so the saved
/// version keeps no formatting; and file lists, one path per line. A formatted copy without plain text (HTML or RTF only,
/// <see cref="ContentClassifier.RichOnlyPreview"/>) has no text to edit.
/// </para>
/// <para>
/// <b>In place or a new card</b> (the owner: "Any edits to something from another source should create a copy", then "In
/// place + Save as copy"): a card the clipboard alone gave — a live copy, or Windows' own clipboard history — may change in
/// place, keeping its place, pin and groups. A card another app keeps and may change or re-read is saved as a new card
/// instead, so that app's own later changes keep landing on the original (<see cref="MustSaveAsCopy"/>). Save as copy is
/// always available besides.
/// </para>
/// </remarks>
public static class ClipEdits
{
    /// <summary>
    /// The longest text the editor takes, in characters. Longer texts are read in the viewer only: the editor holds the
    /// whole text in one box (RichEdit underneath), which takes about 2.5 µs per character on the UI thread on a test
    /// desktop without a GPU (CLAUDE.md §2.50) — a megabyte loads in about two and a half seconds there.
    /// </summary>
    public const int MaxChars = 1_000_000;

    /// <summary>
    /// Whether a stored card can be edited: text, links, colors and path texts; formatted text that carries its plain text;
    /// file lists. Not pictures, and not a formatted copy without plain text.
    /// </summary>
    /// <param name="entry">The card's entry (a prompt or command card's synthetic entry is text, and editable).</param>
    /// <returns><see langword="true"/> when Edit applies.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public static bool CanEdit(ClipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Kind switch
        {
            ClipKind.Text or ClipKind.Link or ClipKind.Color or ClipKind.Files => true,

            // The plain text is what the editor shows and saves; an HTML- or RTF-only copy has none to edit.
            ClipKind.RichText => entry.FormatNames.Contains(ClipFormatNames.UnicodeText),
            _ => false,
        };
    }

    /// <summary>
    /// Whether saving an edit of this card must add a new card rather than change it in place: the card belongs to another
    /// app that may change or read it again.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>A Notepad++ tab's text (or any card a tracked document maps to, <paramref name="tracked"/>): Notepad++ keeps
    /// updating a card the tab holds alone in place, and would overwrite the edit at its next backup; a card it shares is the
    /// tab's last recorded version, which its next change is measured against.</item>
    /// <item>A card with a Win+R run time: it is in the Run tab and runnable, and an edited command was never run.</item>
    /// <item>Every integration's origin (ShareX, Win+R, Everything, the shells, the prompt agents, the Screenshots folder,
    /// Notepad++): its own record of the item stays as that app had it.</item>
    /// </list>
    /// A live copy, Windows' history (unpinned or pinned) and an earlier edit may change in place: the replaced text is
    /// tombstoned, so Windows' history import, which offers the same old item at every start, does not bring it back.
    /// </remarks>
    /// <param name="entry">The stored card.</param>
    /// <param name="tracked">Whether a tracked document (a Notepad++ tab) maps to the card.</param>
    /// <returns><see langword="true"/> when only a new card may be saved.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public static bool MustSaveAsCopy(ClipEntry entry, bool tracked)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return tracked || entry.HasRunHistory
            || entry.Origin is not (ClipOrigin.Captured or ClipOrigin.WindowsHistory or ClipOrigin.WindowsPinned or ClipOrigin.Edited);
    }

    /// <summary>
    /// The line break a text uses most (<c>"\r\n"</c>, <c>"\n"</c> or <c>"\r"</c>), so an edit can be saved with the
    /// original's own: a text box gives its lines back with <c>"\r"</c>, and saving that would change every line of a
    /// text copied with <c>"\n"</c> although the user changed one word.
    /// </summary>
    /// <param name="text">The original text.</param>
    /// <returns>The most frequent line break; Windows' <c>"\r\n"</c> for a text without one, or on a tie with it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static string LineEndingOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int crlf = 0, lf = 0, cr = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                {
                    cr++;
                }
            }
            else if (text[i] == '\n')
            {
                lf++;
            }
        }

        // Ties go to CRLF, the clipboard's convention on Windows; then LF over a lone CR (classic Mac text is rare).
        return lf > crlf && lf >= cr ? "\n"
            : cr > crlf && cr > lf ? "\r"
            : "\r\n";
    }

    /// <summary>Gives every line break of a text (CRLF, a lone CR, a lone LF) the one given.</summary>
    /// <param name="text">The text.</param>
    /// <param name="lineEnding"><c>"\r\n"</c>, <c>"\n"</c> or <c>"\r"</c>.</param>
    /// <returns>The text with only that line break.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="lineEnding"/> is not one of the three line breaks.</exception>
    public static string WithLineEnding(string text, string lineEnding)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(lineEnding);
        if (lineEnding is not ("\r\n" or "\n" or "\r"))
        {
            throw new ArgumentException("A line break is \\r\\n, \\n or \\r.", nameof(lineEnding));
        }

        // Fast path: nothing to change (the common case for a one-line text).
        if (text.AsSpan().IndexOfAny('\r', '\n') < 0)
        {
            return text;
        }

        var result = new StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                result.Append(lineEnding);
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (c == '\n')
            {
                result.Append(lineEnding);
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Whether two texts are the same apart from their line breaks: what "the editor has unsaved changes" asks, since the
    /// text box reports every line break as <c>"\r"</c>.
    /// </summary>
    /// <param name="first">One text.</param>
    /// <param name="second">The other.</param>
    /// <returns><see langword="true"/> when they differ in line breaks at most.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static bool SameText(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return string.Equals(WithLineEnding(first, "\n"), WithLineEnding(second, "\n"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads a file list back from the editor's lines: one path per line, blank lines skipped, surrounding white space and
    /// one pair of double quotes taken off (Explorer's "Copy as path" quotes), forward slashes turned into backslashes,
    /// repeats (in any letter case) kept once. Every path must be a full path: a drive (<c>C:\…</c>) or a share
    /// (<c>\\server\share\…</c>).
    /// </summary>
    /// <remarks>
    /// Whether the files exist is not asked: a list may name a file on a share that is not reachable now, and Explorer
    /// reports a missing file itself when it is pasted, as for any older file list.
    /// </remarks>
    /// <param name="text">The editor's text.</param>
    /// <returns>The paths, or the first line that is not a full path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static PathListResult ParsePaths(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = WithLineEnding(text, "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var path = lines[i].Trim();
            if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
            {
                path = path[1..^1].Trim();
            }

            if (path.Length == 0)
            {
                continue;
            }

            path = path.Replace('/', '\\');
            if (!IsFullPath(path))
            {
                return new PathListResult([], i + 1);
            }

            if (seen.Add(path))
            {
                paths.Add(path);
            }
        }

        return new PathListResult(paths, null);
    }

    /// <summary>The clipboard formats an edited text is stored with: its text, as <c>CF_UNICODETEXT</c>.</summary>
    /// <param name="text">The text, with the line breaks it is to keep.</param>
    /// <returns>One format.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<ClipFormatData> TextFormats(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(text))];
    }

    /// <summary>
    /// The clipboard formats an edited file list is stored with: the files (<c>CF_HDROP</c>) and the drop effect "copy", as
    /// Explorer's own Copy writes them (<see cref="ReplayFormats.ForFiles"/>).
    /// </summary>
    /// <param name="paths">Full paths, at least one.</param>
    /// <returns>The formats.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="paths"/> is empty or holds a blank path.</exception>
    public static IReadOnlyList<ClipFormatData> FileFormats(IReadOnlyList<string> paths) => ReplayFormats.ForFiles(paths, plainTextOnly: false);

    /// <summary>Whether a path is a full path: a drive letter, a colon and a backslash; or a share (<c>\\server\share</c>, <c>\\?\…</c>).</summary>
    /// <param name="path">The path, slashes already turned into backslashes.</param>
    /// <returns><see langword="true"/> for a full path.</returns>
    private static bool IsFullPath(string path)
    {
        // Our own test rather than Path.IsPathFullyQualified: Core is not Windows-only, and on another system that call
        // takes "C:\x" for a relative path.
        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\')
        {
            return true;
        }

        if (!path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        // A device path (\\?\C:\…, \\.\…) is whole; a share needs a server and a share name (\\server\share).
        if (path.Length > 3 && path[2] is '?' or '.' && path[3] == '\\')
        {
            return path.Length > 4;
        }

        int serverEnd = path.IndexOf('\\', 2);
        return serverEnd > 2 && serverEnd + 1 < path.Length && path[serverEnd + 1] != '\\';
    }
}

/// <summary>A file list read back from the editor (<see cref="ClipEdits.ParsePaths"/>).</summary>
/// <param name="Paths">The full paths, in order, each once; empty when a line was not a path or none was given.</param>
/// <param name="BadLine">The first line (1-based) that is not a full path, or <see langword="null"/> when every line was one.</param>
public sealed record PathListResult(IReadOnlyList<string> Paths, int? BadLine);
