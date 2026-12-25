using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BetterClipboard.Core.Reports;

/// <summary>
/// What a report is about (CLAUDE.md §2.86): the two failures the Microsoft Store counts and the crash watcher sees
/// (CLAUDE.md §2.85). The Worker that receives reports takes exactly these two words, so a new member needs the Worker first.
/// </summary>
public enum ErrorReportKind
{
    /// <summary>BetterClipboard ended because of an error: a .NET exception nobody caught, or a native fault (an exit code).</summary>
    Crash,

    /// <summary>BetterClipboard stopped responding for a minute, and the crash watcher ended it and started it again.</summary>
    Freeze,
}

/// <summary>
/// How a report left the PC, as the Worker records it (its <c>consent</c> field): told apart so the counts can say how many
/// reports people looked at before sending.
/// </summary>
public enum ErrorReportSending
{
    /// <summary>Sent by itself, because the user chose "Automatically".</summary>
    Automatic,

    /// <summary>Sent because the user pressed "Send" after reading it.</summary>
    Manual,
}

/// <summary>
/// The facts of the copy that failed, which travel with every report (CLAUDE.md §2.86): its version, the Microsoft Store's
/// package version, how it was installed, and Windows' version and architecture. Taken when the report is written, by the
/// copy that failed, so a report sent later by another version (after an update) or another edition (which shares the data
/// folder, CLAUDE.md §2.47) still names the copy it is about.
/// </summary>
/// <param name="Version">The app's version, as its informational version says without the commit (<c>0.2.16</c>, <c>0.2.16-dev.3</c>).</param>
/// <param name="PackageVersion">The Microsoft Store package's four-part version (<c>1.2.16.0</c>); <see langword="null"/> for every other edition.</param>
/// <param name="Edition">How the copy was installed: one of <see cref="Editions"/>.</param>
/// <param name="Os">Windows' version with its update revision (<c>10.0.26200.7462</c>).</param>
/// <param name="Arch">The process's architecture: <c>x64</c>, <c>arm64</c> or <c>x86</c>.</param>
public sealed record ErrorReportStamp(string Version, string? PackageVersion, string Edition, string Os, string Arch)
{
    /// <summary>The Microsoft Store edition.</summary>
    public const string Store = "store";

    /// <summary>A copy <c>install.ps1</c> installed (for one user or for every user).</summary>
    public const string Installer = "installer";

    /// <summary>A copy extracted from the release zip by hand.</summary>
    public const string Portable = "portable";

    /// <summary>A copy the Chocolatey package installed.</summary>
    public const string Chocolatey = "chocolatey";

    /// <summary>A development build (a version whose pre-release part starts with <c>dev</c>), however it was installed.</summary>
    public const string Dev = "dev";

    /// <summary>Every edition the Worker accepts; a report naming another is refused there, so the app never writes one.</summary>
    public static IReadOnlyList<string> Editions { get; } = [Store, Installer, Portable, Chocolatey, Dev];

    /// <summary>Whether <paramref name="edition"/> is one of <see cref="Editions"/> (exactly, lowercase).</summary>
    /// <param name="edition">The word.</param>
    /// <returns><see langword="true"/> for a known edition.</returns>
    public static bool IsEdition(string? edition) => edition is not null && Editions.Contains(edition, StringComparer.Ordinal);
}

/// <summary>
/// One failure of BetterClipboard, as it is kept on disk until the user decides and as it is sent to the developer's Worker
/// (<c>https://reports.nucs.dev</c>, CLAUDE.md §2.86): what failed, when, in which copy, and the error itself.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a report never holds:</b> clipboard content, the history, settings, file lists, the user's name or the PC's name.
/// The error's own message is kept whole (the owner's choice, "Full message"), so a message that names a file or a folder
/// carries that name: the window that asks shows every report exactly as it would be sent (<see cref="ToBody"/>) before
/// the first one leaves, and the README's <em>Privacy</em> section says so.
/// </para>
/// <para>
/// <b>Bounds:</b> the message is cut at <see cref="MaxMessage"/> characters and the stack at <see cref="MaxStack"/>, the
/// Worker's own limits, so what the user is shown is what the Worker keeps. The Worker refuses a body over 64 KB; a report
/// within these bounds stays well under it.
/// </para>
/// <para>
/// <b>The user's own words</b> (<see cref="Note"/>): what they typed into the window's "What were you doing?" box travels
/// as the body's top-level <c>note</c>, cut at <see cref="MaxNote"/>. It is the one part of a report the user writes, so it
/// is exactly as private as they make it: the window says it goes with the report, and shows it in the body before it does.
/// </para>
/// </remarks>
/// <param name="Kind">Crash or freeze.</param>
/// <param name="Occurred">When it happened (UTC).</param>
/// <param name="Stamp">The copy that failed.</param>
/// <param name="ErrorType">
/// The error's type: a .NET exception's full name, a native fault's status name (<c>STATUS_ACCESS_VIOLATION</c>), or empty
/// for a freeze. Only letters, digits and <c>_ . ` + &lt; &gt; [ ] ,</c> and spaces (<see cref="ErrorReportBuilder.TypeNameOf"/>):
/// the Worker refuses anything else.
/// </param>
/// <param name="Message">The error's message; empty when it has none.</param>
/// <param name="Stack">The stack trace, one <c>   at Namespace.Type.Method(Args)</c> per line; empty when none could be read.</param>
public sealed record ErrorReport(ErrorReportKind Kind, DateTimeOffset Occurred, ErrorReportStamp Stamp, string ErrorType, string Message, string Stack)
{
    /// <summary>The <c>app</c> every report names (the Worker takes reports of this app only).</summary>
    public const string AppName = "BetterClipboard";

    /// <summary>The longest message kept, in characters (the Worker's limit).</summary>
    public const int MaxMessage = 2000;

    /// <summary>The longest stack kept, in characters (the Worker's limit).</summary>
    public const int MaxStack = 16000;

    /// <summary>
    /// The longest note kept, in characters: the Worker's limit, and the window's box's (<c>MaxLength</c>), so a note is never
    /// cut after the user saw it whole.
    /// </summary>
    public const int MaxNote = 2000;

    /// <summary>
    /// What the user wrote about the failure in the window's "What were you doing?" box (CLAUDE.md §2.86); empty for none.
    /// Sent as the body's top-level <c>note</c> (<see cref="ToBody"/>) and kept in the report's file once the user approved
    /// it (<see cref="ErrorReportFolder.Approve"/>), so a report whose sending failed goes later with the words it was sent
    /// with.
    /// </summary>
    /// <remarks>
    /// Kept as given; the text that goes is <see cref="NoteAsSent"/> of it (line breaks as <c>\n</c>, no blanks around it,
    /// at most <see cref="MaxNote"/> characters), which is also what <see cref="TryParse"/> reads back. A note that is blank
    /// once trimmed sends no <c>note</c> at all.
    /// </remarks>
    public string Note { get; init; } = string.Empty;

    /// <summary>
    /// A note as it is sent and kept: WinUI's text box ends its lines with a lone <c>\r</c>, which the body would show as
    /// <c>\r</c> escapes, so every line break becomes <c>\n</c>; the blanks around it (the Enter after the last line) go; and
    /// it is cut at <see cref="MaxNote"/>, never inside a surrogate pair.
    /// </summary>
    /// <param name="note">The note as typed; <see langword="null"/> for none.</param>
    /// <returns>
    /// The note to send; empty when there is none to send. Idempotent (blanks a cut leaves at the end go too), so a note
    /// read back from a file (<see cref="TryParse"/>) is the very text that was sent or shown.
    /// </returns>
    public static string NoteAsSent(string? note) =>
        string.IsNullOrWhiteSpace(note) ? string.Empty : Cut(note.ReplaceLineEndings("\n").Trim(), MaxNote).TrimEnd();

    /// <summary>The words of <see cref="ErrorReportKind"/> as the Worker reads them.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><c>crash</c> or <c>freeze</c>.</returns>
    public static string KindName(ErrorReportKind kind) => kind == ErrorReportKind.Freeze ? "freeze" : "crash";

    /// <summary>
    /// The request body sent to the Worker, as UTF-8 JSON, indented: exactly the text the window shows the user before a
    /// report is sent (<see cref="ToBodyText"/> is the same bytes as a string).
    /// </summary>
    /// <param name="install">
    /// The copy's random id (<see cref="ErrorReportChoice.IsInstallId"/>), which lets the developer count PCs rather than
    /// reports; <see langword="null"/> or empty sends none.
    /// </param>
    /// <param name="sending">Whether the user sent it or it went by itself.</param>
    /// <returns>The body.</returns>
    public byte[] ToBody(string? install, ErrorReportSending sending) => Encoding.UTF8.GetBytes(ToBodyText(install, sending));

    /// <summary>The request body as text (see <see cref="ToBody"/>): what the window shows under its buttons.</summary>
    /// <param name="install">The copy's random id; <see langword="null"/> or empty sends none.</param>
    /// <param name="sending">Whether the user sent it or it went by itself.</param>
    /// <returns>The JSON text, two-space indented, with <c>\n</c> line ends.</returns>
    public string ToBodyText(string? install, ErrorReportSending sending) =>
        Write(includeConsent: true, install, sending);

    /// <summary>
    /// The text of the file that keeps the report until the user decides (<see cref="ErrorReportFolder"/>): the body without
    /// the two fields that are only known when it is sent (<c>install</c> and <c>consent</c>).
    /// </summary>
    /// <returns>The JSON text.</returns>
    public string ToFileText() => Write(includeConsent: false, install: null, ErrorReportSending.Manual);

    /// <summary>
    /// Reads a report back from its file (<see cref="ToFileText"/>), or from a body. Strict about what makes a report (the app,
    /// a kind, a time, a version, an edition) and lenient about the rest, so a file a later version wrote is still read.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <returns>The report, or <see langword="null"/> for text that is not one (a torn or foreign file).</returns>
    public static ErrorReport? TryParse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "app") != AppName)
            {
                return null;
            }

            ErrorReportKind? kind = Text(root, "kind") switch
            {
                "crash" => ErrorReportKind.Crash,
                "freeze" => ErrorReportKind.Freeze,
                _ => null,
            };
            string version = Text(root, "version");
            string edition = Text(root, "edition");
            if (kind is not { } known || version.Length == 0 || !ErrorReportStamp.IsEdition(edition)
                || !DateTimeOffset.TryParse(Text(root, "occurred"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var occurred))
            {
                return null;
            }

            string package = Text(root, "package_version");
            var stamp = new ErrorReportStamp(version, package.Length == 0 ? null : package, edition, Text(root, "os"), Text(root, "arch"));
            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e : default;
            return new ErrorReport(
                known,
                occurred.ToUniversalTime(),
                stamp,
                error.ValueKind == JsonValueKind.Object ? Text(error, "type") : string.Empty,
                Cut(error.ValueKind == JsonValueKind.Object ? Text(error, "message") : string.Empty, MaxMessage),
                Cut(error.ValueKind == JsonValueKind.Object ? Text(error, "stack") : string.Empty, MaxStack))
            {
                // Present only in the file of a report the user approved with a note (ErrorReportFolder.Approve).
                Note = NoteAsSent(Text(root, "note")),
            };
        }
        catch (JsonException)
        {
            // A torn write or a file that is not ours: the folder deletes it.
            return null;
        }
    }

    /// <summary>Cuts a text to a number of characters, never inside a surrogate pair.</summary>
    /// <param name="text">The text.</param>
    /// <param name="max">The most characters kept.</param>
    /// <returns>The text, or its first <paramref name="max"/> characters (one fewer when that would split a pair).</returns>
    internal static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        // A high surrogate at the cut would leave half a character, which JSON writers replace and the Worker would keep.
        int end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..end];
    }

    /// <summary>A string property, or empty when it is missing or not a string.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>Its text.</returns>
    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>
    /// Writes the report as JSON, in the Worker's field order (the order the user reads it in): the copy's facts, then the
    /// user's note when there is one, then the error, so a note shows near the top of what the window displays.
    /// </summary>
    /// <param name="includeConsent">Whether to write <c>install</c> and <c>consent</c> (the body) or not (the file).</param>
    /// <param name="install">The copy's id; <see langword="null"/> or empty writes none.</param>
    /// <param name="sending">The consent word.</param>
    /// <returns>The JSON text.</returns>
    private string Write(bool includeConsent, string? install, ErrorReportSending sending)
    {
        var buffer = new MemoryStream();

        // Relaxed escaping: the window shows this text to people, and an apostrophe or a "<" should read as itself, not as
        // a \u escape. Only what JSON itself needs is escaped; the Worker parses either form the same way.
        var options = new JsonWriterOptions
        {
            Indented = true,
            IndentSize = 2,
            NewLine = "\n",
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        using (var writer = new Utf8JsonWriter(buffer, options))
        {
            writer.WriteStartObject();
            writer.WriteString("app", AppName);
            writer.WriteString("version", Stamp.Version);
            if (!string.IsNullOrEmpty(Stamp.PackageVersion))
            {
                writer.WriteString("package_version", Stamp.PackageVersion);
            }

            writer.WriteString("edition", Stamp.Edition);
            writer.WriteString("kind", KindName(Kind));
            writer.WriteString("occurred", Occurred.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            writer.WriteString("os", Stamp.Os);
            writer.WriteString("arch", Stamp.Arch);
            if (includeConsent)
            {
                if (!string.IsNullOrEmpty(install))
                {
                    writer.WriteString("install", install);
                }

                writer.WriteString("consent", sending == ErrorReportSending.Automatic ? "automatic" : "manual");
            }

            // No field at all for no note: a report nobody wrote about reads exactly as before notes existed, and a Worker
            // that predates them never sees one.
            string note = NoteAsSent(Note);
            if (note.Length > 0)
            {
                writer.WriteString("note", note);
            }

            writer.WriteStartObject("error");
            writer.WriteString("type", ErrorType);
            writer.WriteString("message", Cut(Message, MaxMessage));
            writer.WriteString("stack", Cut(Stack, MaxStack));
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
