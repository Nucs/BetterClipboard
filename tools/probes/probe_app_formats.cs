#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:property TargetFramework=net10.0-windows
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

// ─────────────────────────────────────────────────────────────────────────────────────────────────────
// Probe: what does Settings › Capture › "Preserve app-specific formats" keep, what does it cost the app that copied, and
// which of the kept formats does a paste from history actually need? (CLAUDE.md §2.80, docs/app-formats.md)
//
// Modes:
//   --describe [--save DIR]
//       The clipboard as it is now: every format in the producer's order with its id, its storage (HGLOBAL memory, a GDI or
//       metafile handle, the private range), its size, and how long Windows took to hand it over — a long wait means the
//       producer rendered it on request (delayed rendering), on its own UI thread, while the clipboard stayed open. Then
//       how BetterClipboard treats each one: kept always (the portable set), kept only with "Preserve app-specific
//       formats", or never (handle formats, synthesized duplicates, privacy markers), and the class this probe puts it in
//       (OLE bookkeeping, OLE object, shell, browser metadata, web custom data, editor semantics, …). Totals: the bytes and
//       the render time each of BetterClipboard's two modes asks of the producer. Content-free: names, ids, sizes, times.
//       Run it with BetterClipboard closed when the render times matter: the first reader pays for a delayed render, and
//       Windows keeps the rendered data for every reader after it.
//       --save DIR also writes every memory format and the enhanced metafile (GetEnhMetaFileBits) to DIR: manifest.json
//       plus one .bin per format, in the producer's order. Only when the copy's text or HTML holds the marker BC-TEST, or
//       it is a file list whose every path holds it (a copy of test files in File Explorer), or, for a copy with neither
//       (shapes from a drawing), one of its formats holds it as plain bytes (the drawing's SVG): a real copy is never
//       written to disk. For test documents on a disposable desktop.
//       A format that is listed but hands over no data (GetClipboardData answers 0) is a "marker": its presence is the
//       message. Scintilla (Notepad++) puts MSDEVColumnSelect, MSDEVLineSelect and Visual Studio's line tag on the
//       clipboard that way (SetClipboardData with a NULL handle, never rendered), and pastes check them with
//       IsClipboardFormatAvailable only. BetterClipboard's reader drops them (no data to keep); --save records them
//       with storage "marker" and no file.
//   --replay DIR [--skip NAME,NAME,…] [--only NAME,NAME,…] [--emf] [--markers] [--hold SECONDS]
//       Places a saved copy back on the clipboard the way BetterClipboard's paste does: one EmptyClipboard, then every
//       format in the saved order, all rendered at once (no delayed rendering), owned by a hidden window of this probe.
//       --skip leaves formats out and --only keeps just the named ones (exact names, comma-separated); either may also
//       name a class: @ole-bookkeeping, @shell-bookkeeping, @ole-object, … (the classes --describe prints), @app (every
//       format BetterClipboard keeps only with Preserve), @bc-portable (what it keeps with the setting off) and
//       @bc-preserve (what it keeps with the setting on: --only @bc-preserve writes exactly what its paste writes today).
//       The enhanced metafile is placed only with --emf (BetterClipboard never stores handle formats today), and the
//       markers only with --markers (as the producer placed them: a NULL handle, which makes this probe's window their
//       delayed renderer, so they live only as long as the window: pass --hold SECONDS to keep it, and paste meanwhile;
//       start the probe with the desktop's launch tool, not a call that waits for it). Then a paste into the app under
//       test shows what a paste from history with exactly those formats does.
//       In PowerShell, quote the classes ('@bc-preserve'): a bare @name is splatting, and the probe gets nothing.
//   --list DIR
//       A saved copy's formats and sizes.
//
// Run:   dotnet run tools/probes/probe_app_formats.cs -- --describe
// Guest: dotnet publish tools/probes/probe_app_formats.cs -r win-x64 --self-contained -p:PublishSingleFile=true -o OUT
//        (a claude-desktops Windows desktop has no .NET; copy OUT\probe_app_formats.exe in).
// It writes to the clipboard only in --replay. Results (Windows 11 26200, 2026-12-05): CLAUDE.md §2.80.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0)
{
    Console.WriteLine(Probe.Usage);
    return 2;
}

try
{
    return args[0] switch
    {
        "--describe" => Probe.Describe(Probe.ValueOf(args, "--save")),
        "--replay" when args.Length >= 2 => Probe.Replay(args[1], Probe.ListOf(args, "--skip"), Probe.ListOf(args, "--only"), args.Contains("--emf"),
            args.Contains("--markers"), Probe.SecondsOf(args, "--hold")),
        "--list" when args.Length >= 2 => Probe.List(args[1]),
        _ => Probe.Fail(Probe.Usage),
    };
}
catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or UnauthorizedAccessException)
{
    return Probe.Fail(ex.Message);
}

/// <summary>The probe's modes and the classification they print.</summary>
static class Probe
{
    /// <summary>Printed for a command line that does not parse.</summary>
    public const string Usage =
        "usage: probe_app_formats -- --describe [--save DIR]\n"
        + "       probe_app_formats -- --replay DIR [--skip NAME,…] [--only NAME,…] [--emf] [--markers] [--hold SECONDS]\n"
        + "       probe_app_formats -- --list DIR\n"
        + "  NAME may be a class: @ole-bookkeeping, @shell-bookkeeping, @ole-object, …, @app, @bc-portable, @bc-preserve";

    /// <summary>The marker a copy's text or HTML must hold before <c>--save</c> writes it to disk.</summary>
    private const string TestMarker = "BC-TEST";

    /// <summary>Clipboard format ids this probe handles specially.</summary>
    private const uint CF_TEXT = 1, CF_BITMAP = 2, CF_METAFILEPICT = 3, CF_OEMTEXT = 7, CF_DIB = 8, CF_PALETTE = 9,
        CF_UNICODETEXT = 13, CF_ENHMETAFILE = 14, CF_HDROP = 15, CF_LOCALE = 16, CF_DIBV5 = 17;

    /// <summary>
    /// The standard formats' names, exactly as BetterClipboard persists them (<c>ClipboardFormatRegistry.StandardNames</c>):
    /// a saved copy names its formats the way the history does.
    /// </summary>
    private static readonly Dictionary<uint, string> StandardNames = new()
    {
        [1] = "CF_TEXT", [2] = "CF_BITMAP", [3] = "CF_METAFILEPICT", [4] = "CF_SYLK", [5] = "CF_DIF", [6] = "CF_TIFF",
        [7] = "CF_OEMTEXT", [8] = "CF_DIB", [9] = "CF_PALETTE", [10] = "CF_PENDATA", [11] = "CF_RIFF", [12] = "CF_WAVE",
        [13] = "CF_UNICODETEXT", [14] = "CF_ENHMETAFILE", [15] = "CF_HDROP", [16] = "CF_LOCALE", [17] = "CF_DIBV5",
    };

    /// <summary>The formats BetterClipboard's first pass keeps in every mode (<c>ClipboardReader.IsPortable</c>, plus the DIB flavors).</summary>
    private static readonly HashSet<string> PortableNames = new(StringComparer.Ordinal)
    {
        "CF_UNICODETEXT", "CF_HDROP", "Preferred DropEffect", "HTML Format", "Rich Text Format", "UniformResourceLocatorW",
        "PNG", "image/png",
    };

    /// <summary>The privacy markers BetterClipboard never reads past (<c>ClipFormatNames.IsPrivacyMarker</c>).</summary>
    private static readonly HashSet<string> PrivacyMarkers = new(StringComparer.Ordinal)
    {
        "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard",
        "Clipboard Viewer Ignore",
    };

    /// <summary>OLE's own bookkeeping on the clipboard: the clipboard window's handle and the original FORMATETC list.</summary>
    private static readonly HashSet<string> OleBookkeeping = new(StringComparer.Ordinal)
    {
        "DataObject", "Ole Private Data", "OleClipboardPersistOnFlush",
    };

    /// <summary>
    /// The shell's drag-and-drop and paste bookkeeping: formats a drop target writes back (<c>IDataObject::SetData</c>) or a
    /// drag image helper adds. They describe one drag or one paste, not the content.
    /// </summary>
    private static readonly HashSet<string> ShellBookkeeping = new(StringComparer.Ordinal)
    {
        "Performed DropEffect", "Logical Performed DropEffect", "Paste Succeeded", "TargetCLSID", "DragContext",
        "DragImageBits", "DragSourceHelperFlags", "DropDescription", "DisableDragText", "IsShowingLayered", "IsShowingText",
        "IsComputingImage", "ComputedDragImage", "UsingDefaultDragImage", "InShellDragLoop", "AsyncFlag",
        "Shell Object Offsets", "UntrustedDragDrop",
    };

    /// <summary>Format-name patterns of the classes this probe prints, first match wins.</summary>
    private static readonly (string Class, Regex Pattern)[] Classes =
    [
        ("ole-object", new Regex(@"^(Star )?(Embed Source|Embedded Object|Link Source|Link Source Descriptor|Object Descriptor|ObjectLink|OwnerLink|Native)( \(XML\))?$|^Star Object Descriptor", RegexOptions.CultureInvariant)),
        ("shell", new Regex(@"^(Shell IDList Array|FileName|FileNameW|FileGroupDescriptor|FileGroupDescriptorW|FileContents|Shell Clip Data|UniformResourceLocator)$", RegexOptions.CultureInvariant)),
        ("browser-metadata", new Regex(@"^(Chromium internal source |text/x-moz-url-priv|text/_moz_html|application/x-moz-nativeimage)", RegexOptions.CultureInvariant)),
        ("web-custom", new Regex(@"^(Chromium Web Custom MIME Data Format|Web Custom Format|application/x-moz-custom-clipdata)", RegexOptions.CultureInvariant)),
        ("editor-semantics", new Regex(@"^(MSDEVColumnSelect|MSDEVLineSelect|Borland IDE Block Type|VisualStudioEditorOperationsLineCutCopyClipboardTag|vscode-editor-data)$", RegexOptions.CultureInvariant)),
        ("spreadsheet", new Regex(@"^(Biff\d*|XML Spreadsheet|Csv|CF_SYLK|CF_DIF|Link|Hyperlink|Wk1|SYLK|DIF)$", RegexOptions.CultureInvariant)),
        ("picture", new Regex(@"^(GIF|JFIF|JPEG|PNG\+Office Art|GIF\+Office Art|JFIF\+Office Art|image/.+|Windows Bitmap|GDIMetaFile|CF_TIFF|Art::GVML ClipFormat|Office Drawing Shape Format)$", RegexOptions.CultureInvariant)),
        ("text-alternative", new Regex(@"^(Richtext Format|HTML \(HyperText Markup Language\)|Markdown|text/.+|UniformResourceLocatorW|Rich Text Format Without Objects|RTF As Text)$", RegexOptions.CultureInvariant)),
    ];

    /// <summary>One format as described: what Windows reported, what it cost, what BetterClipboard does with it.</summary>
    /// <param name="Order">Position in the producer's enumeration (0 = most descriptive).</param>
    /// <param name="Id">Format id (registered ids differ per session).</param>
    /// <param name="Name">Canonical name, as BetterClipboard persists it; <c>#0xNNNN</c> for ids without one.</param>
    /// <param name="Storage"><c>memory</c>, <c>enhmetafile</c>, <c>handle</c> (another GDI object) or <c>private</c>.</param>
    /// <param name="Size">Bytes, or -1 when the producer declined or the storage has no size.</param>
    /// <param name="RenderMs">Milliseconds <c>GetClipboardData</c> took.</param>
    /// <param name="Treatment">BetterClipboard's treatment: <c>portable</c>, <c>preserve-only</c> or <c>never: reason</c>.</param>
    /// <param name="Class">This probe's class of the format (see <see cref="Classes"/>).</param>
    private sealed record FormatInfo(int Order, uint Id, string Name, string Storage, long Size, double RenderMs, string Treatment, string Class);

    /// <summary>One saved format in <c>manifest.json</c>.</summary>
    /// <param name="Order">Position in the producer's enumeration.</param>
    /// <param name="Name">Canonical name.</param>
    /// <param name="Storage"><c>memory</c> or <c>enhmetafile</c>.</param>
    /// <param name="Size">Bytes in the file.</param>
    /// <param name="File">File name inside the folder.</param>
    /// <param name="Treatment">BetterClipboard's treatment, as described.</param>
    /// <param name="Class">This probe's class.</param>
    public sealed record SavedFormat(int Order, string Name, string Storage, long Size, string File, string Treatment, string Class);

    /// <summary>Returns the value after <paramref name="flag"/>, or <see langword="null"/>.</summary>
    /// <param name="args">Command line.</param>
    /// <param name="flag">The flag, e.g. <c>--save</c>.</param>
    /// <returns>The value, or <see langword="null"/> when the flag is missing or last.</returns>
    public static string? ValueOf(string[] args, string flag)
    {
        int index = Array.IndexOf(args, flag);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>Returns the whole seconds after <paramref name="flag"/>, or 0 when the flag is missing or not a number.</summary>
    /// <param name="args">Command line.</param>
    /// <param name="flag">The flag, e.g. <c>--hold</c>.</param>
    /// <returns>The seconds, clamped to 0..600 (a probe never holds the clipboard's ownership longer than ten minutes).</returns>
    public static int SecondsOf(string[] args, string flag) =>
        int.TryParse(ValueOf(args, flag), out int seconds) ? Math.Clamp(seconds, 0, 600) : 0;

    /// <summary>Returns the comma-separated names after <paramref name="flag"/>.</summary>
    /// <param name="args">Command line.</param>
    /// <param name="flag">The flag, e.g. <c>--skip</c>.</param>
    /// <returns>The names (empty when the flag is missing).</returns>
    public static IReadOnlyList<string> ListOf(string[] args, string flag) =>
        ValueOf(args, flag) is { } value ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

    /// <summary>Prints an error and returns the usage exit code.</summary>
    /// <param name="message">What went wrong.</param>
    /// <returns>2.</returns>
    public static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    /// <summary><c>--describe</c>: the clipboard now, and optionally saved.</summary>
    /// <param name="saveDir">Folder to save a BC-TEST copy into, or <see langword="null"/>.</param>
    /// <returns>0, or 1 when the clipboard could not be opened.</returns>
    /// <exception cref="InvalidOperationException">The hidden owner window could not be created.</exception>
    /// <exception cref="IOException">The save folder is not empty, or a write failed.</exception>
    public static int Describe(string? saveDir)
    {
        using var owner = new HiddenWindow();
        if (!OpenWithRetry(owner.Handle))
        {
            Console.Error.WriteLine("The clipboard stayed locked.");
            return 1;
        }

        var formats = new List<FormatInfo>();
        var payloads = new Dictionary<int, byte[]>();
        // Orders of the formats listed with no data behind them (see the header: "markers").
        var markers = new HashSet<int>();
        nint ownerWindow;
        long openTicks = Stopwatch.GetTimestamp();
        uint sequence;
        try
        {
            ownerWindow = Native.GetClipboardOwner();
            sequence = Native.GetClipboardSequenceNumber();
            var ids = new List<uint>();
            for (uint id = Native.EnumClipboardFormats(0); id != 0; id = Native.EnumClipboardFormats(id))
            {
                ids.Add(id);
            }

            bool hasUnicode = ids.Contains(CF_UNICODETEXT);
            uint? dibFlavor = ids.FirstOrDefault(i => i is CF_DIB or CF_DIBV5) is var first && first != 0 ? first : null;
            for (int order = 0; order < ids.Count; order++)
            {
                uint id = ids[order];
                string name = NameOf(id);
                string storage = StorageOf(id);
                var started = Stopwatch.GetTimestamp();
                long size = -1;
                byte[]? bytes = null;
                if (storage == "memory")
                {
                    nint handle = Native.GetClipboardData(id);
                    bytes = handle == 0 ? null : CopyHandle(handle);
                    size = bytes?.Length ?? -1;
                    if (handle == 0)
                    {
                        // Listed, but the producer hands nothing over: a marker whose presence is the message.
                        markers.Add(order);
                    }
                }
                else if (storage == "enhmetafile")
                {
                    nint handle = Native.GetClipboardData(id);
                    if (handle != 0)
                    {
                        uint length = Native.GetEnhMetaFileBits(handle, 0, null);
                        bytes = new byte[length];
                        if (length > 0 && Native.GetEnhMetaFileBits(handle, length, bytes) == length)
                        {
                            size = length;
                        }
                        else
                        {
                            bytes = null;
                        }
                    }
                }

                double renderMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (bytes is not null)
                {
                    payloads[order] = bytes;
                }

                string treatment = TreatmentOf(id, name, storage, hasUnicode, dibFlavor);
                if (markers.Contains(order) && treatment is "portable" or "preserve-only")
                {
                    // ClipboardReader.TryCopy returns null for a 0 handle: the marker is lost in either mode.
                    treatment = "never: marker, no data";
                }

                formats.Add(new FormatInfo(order, id, name, markers.Contains(order) ? "marker" : storage, size, renderMs, treatment, ClassOf(name)));
            }
        }
        finally
        {
            Native.CloseClipboard();
        }

        double heldMs = Stopwatch.GetElapsedTime(openTicks).TotalMilliseconds;
        Native.GetWindowThreadProcessId(ownerWindow, out uint ownerPid);
        string ownerName = ownerPid == 0 ? "(none)" : SafeProcessName(ownerPid);
        Console.WriteLine($"Clipboard #{sequence}: {formats.Count} formats, owner {ownerName} (window class {ClassNameOf(ownerWindow)}), held open {heldMs:0} ms");
        Console.WriteLine($"{"#",3} {"id",6} {"storage",-11} {"bytes",12} {"ms",8}  {"BetterClipboard",-30} {"class",-17} name");
        foreach (var f in formats)
        {
            Console.WriteLine($"{f.Order,3} {f.Id,6} {f.Storage,-11} {(f.Size < 0 ? "-" : f.Size.ToString("N0")),12} {f.RenderMs,8:0.0}  {f.Treatment,-30} {f.Class,-17} {f.Name}");
        }

        var portable = formats.Where(f => f.Treatment == "portable").ToList();
        var preserve = formats.Where(f => f.Treatment is "portable" or "preserve-only").ToList();
        Console.WriteLine($"Portable mode keeps {portable.Count} formats, {portable.Sum(f => Math.Max(0, f.Size)):N0} bytes, render {portable.Sum(f => f.RenderMs):0} ms");
        Console.WriteLine($"Preserve mode keeps {preserve.Count} formats, {preserve.Sum(f => Math.Max(0, f.Size)):N0} bytes, render {preserve.Sum(f => f.RenderMs):0} ms");
        var enhanced = formats.FirstOrDefault(f => f.Storage == "enhmetafile" && f.Size > 0);
        if (enhanced is not null)
        {
            Console.WriteLine($"Never kept today: the enhanced metafile, {enhanced.Size:N0} bytes, render {enhanced.RenderMs:0} ms");
        }

        var lostMarkers = formats.Where(f => f.Storage == "marker").Select(f => f.Name).ToList();
        if (lostMarkers.Count > 0)
        {
            Console.WriteLine($"Never kept today: {lostMarkers.Count} marker(s) without data: {string.Join(", ", lostMarkers)}");
        }

        if (saveDir is not null)
        {
            Save(saveDir, formats, payloads);
        }

        return 0;
    }

    /// <summary>
    /// Whether a <c>CF_HDROP</c> payload lists at least one file and every listed path holds <see cref="TestMarker"/>: a
    /// copy of test files only, which <c>--save</c> may write to disk.
    /// </summary>
    /// <param name="payload">The format's bytes: a <c>DROPFILES</c> header, then the paths, each NUL-terminated, ending
    /// with an empty one.</param>
    /// <returns><see langword="true"/> for a well-formed list of marked paths; <see langword="false"/> for any other
    /// list, a malformed one included (a header that points outside the payload, ANSI paths).</returns>
    private static bool FileListHoldsMarker(byte[] payload)
    {
        // DROPFILES: pFiles (DWORD), pt (POINT, 8 bytes), fNC (BOOL), fWide (BOOL) = 20 bytes.
        if (payload.Length < 20)
        {
            return false;
        }

        int offset = BitConverter.ToInt32(payload, 0);
        bool wide = BitConverter.ToInt32(payload, 16) != 0;
        if (!wide || offset < 20 || offset >= payload.Length)
        {
            return false;
        }

        string[] paths = Encoding.Unicode.GetString(payload, offset, (payload.Length - offset) & ~1)
            .Split('\0').TakeWhile(p => p.Length > 0).ToArray();
        return paths.Length > 0 && paths.All(p => p.Contains(TestMarker, StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether a format's bytes hold <see cref="TestMarker"/> as UTF-8 or UTF-16LE text anywhere: the check for copies that
    /// carry no text, HTML or file list (a drawing's SVG names its shapes' text).
    /// </summary>
    /// <param name="payload">The format's bytes.</param>
    /// <returns><see langword="true"/> when the marker appears in either encoding; compressed formats (an ODF package)
    /// hide it and answer <see langword="false"/>.</returns>
    private static bool PayloadHoldsMarker(byte[] payload) =>
        payload.AsSpan().IndexOf(Encoding.UTF8.GetBytes(TestMarker)) >= 0
        || payload.AsSpan().IndexOf(Encoding.Unicode.GetBytes(TestMarker)) >= 0;

    /// <summary>Writes a described copy to <paramref name="saveDir"/>, only when it is marked as test content.</summary>
    /// <param name="saveDir">Destination folder (created; must be empty or new).</param>
    /// <param name="formats">The described formats.</param>
    /// <param name="payloads">Their bytes by order (memory formats and the enhanced metafile).</param>
    /// <exception cref="IOException">The folder holds files already, or a write failed.</exception>
    private static void Save(string saveDir, List<FormatInfo> formats, Dictionary<int, byte[]> payloads)
    {
        // The marker check reads text, HTML and a file list's paths first: never write a real copy to disk. A file copy
        // (File Explorer's) carries no text, so its paths must each hold the marker: copies of BC-TEST files only. A copy
        // of shapes (LibreOffice Draw's) carries neither: then any format that holds the marker as plain bytes (its SVG
        // does) marks it, which a real copy never does by accident.
        bool marked = formats.Where(f => f.Name is "CF_UNICODETEXT" or "HTML Format" && payloads.ContainsKey(f.Order))
            .Any(f => (f.Name == "CF_UNICODETEXT" ? Encoding.Unicode.GetString(payloads[f.Order]) : Encoding.UTF8.GetString(payloads[f.Order]))
                .Contains(TestMarker, StringComparison.Ordinal))
            || formats.Where(f => f.Name == "CF_HDROP" && payloads.ContainsKey(f.Order))
                .Any(f => FileListHoldsMarker(payloads[f.Order]))
            || (!formats.Any(f => f.Name is "CF_UNICODETEXT" or "HTML Format" or "CF_HDROP")
                && payloads.Values.Any(PayloadHoldsMarker));
        if (!marked)
        {
            Console.WriteLine($"Not saved: the copy's text, HTML and file paths do not hold {TestMarker}.");
            return;
        }

        Directory.CreateDirectory(saveDir);
        if (Directory.EnumerateFileSystemEntries(saveDir).Any())
        {
            throw new IOException($"{saveDir} is not empty.");
        }

        var saved = new List<SavedFormat>();
        foreach (var f in formats.Where(f => payloads.ContainsKey(f.Order) || f.Storage == "marker"))
        {
            if (f.Storage == "marker")
            {
                // No bytes to write: the manifest entry is the whole record (--replay --markers places it with a NULL handle).
                saved.Add(new SavedFormat(f.Order, f.Name, f.Storage, 0, string.Empty, f.Treatment, f.Class));
                continue;
            }

            string file = $"{f.Order:00}_{Regex.Replace(f.Name, @"[^A-Za-z0-9._-]+", "_")}.bin";
            File.WriteAllBytes(Path.Combine(saveDir, file), payloads[f.Order]);
            saved.Add(new SavedFormat(f.Order, f.Name, f.Storage, payloads[f.Order].Length, file, f.Treatment, f.Class));
        }

        File.WriteAllText(Path.Combine(saveDir, "manifest.json"), JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Saved {saved.Count} formats to {saveDir}");
    }

    /// <summary><c>--list</c>: a saved copy's formats.</summary>
    /// <param name="dir">The saved folder.</param>
    /// <returns>0.</returns>
    /// <exception cref="IOException">The manifest is missing.</exception>
    public static int List(string dir)
    {
        foreach (var f in Load(dir))
        {
            Console.WriteLine($"{f.Order,3} {f.Storage,-11} {f.Size,12:N0}  {f.Treatment,-30} {f.Class,-17} {f.Name}");
        }

        return 0;
    }

    /// <summary><c>--replay</c>: a saved copy back on the clipboard, with formats left out as asked.</summary>
    /// <param name="dir">The saved folder.</param>
    /// <param name="skip">Formats or classes to leave out.</param>
    /// <param name="only">Formats or classes to keep (empty = all). Markers are placed only with <paramref name="withMarkers"/>, whatever this says.</param>
    /// <param name="withEnhancedMetafile">Place the enhanced metafile too.</param>
    /// <param name="withMarkers">
    /// Place the markers (formats listed with no data) the way their producer did: a NULL handle, which makes this
    /// probe's window their delayed renderer. They vanish with the window, so pair it with <paramref name="holdSeconds"/>.
    /// </param>
    /// <param name="holdSeconds">
    /// Seconds to keep the owner window alive afterwards, pumping its messages (a request to render a marker is answered
    /// with nothing, as Scintilla answers it), so a paste meanwhile sees the markers. 0 = exit at once.
    /// </param>
    /// <returns>0, or 1 when the clipboard could not be opened.</returns>
    /// <exception cref="IOException">The manifest is missing.</exception>
    /// <exception cref="InvalidOperationException">EmptyClipboard failed, or a saved name cannot be registered.</exception>
    public static int Replay(string dir, IReadOnlyList<string> skip, IReadOnlyList<string> only, bool withEnhancedMetafile,
        bool withMarkers, int holdSeconds)
    {
        var chosen = Load(dir)
            .Where(f => f.Storage == "marker"
                ? withMarkers && !Matches(f, skip)
                : (f.Storage == "memory" || (f.Storage == "enhmetafile" && withEnhancedMetafile))
                  && !Matches(f, skip) && (only.Count == 0 || Matches(f, only)))
            .OrderBy(f => f.Order)
            .ToList();
        using var owner = new HiddenWindow();
        if (!OpenWithRetry(owner.Handle))
        {
            Console.Error.WriteLine("The clipboard stayed locked.");
            return 1;
        }

        try
        {
            if (!Native.EmptyClipboard())
            {
                throw new InvalidOperationException($"EmptyClipboard failed ({Marshal.GetLastPInvokeError()}).");
            }

            foreach (var f in chosen)
            {
                uint id = IdOf(f.Name);
                if (f.Storage == "marker")
                {
                    // A NULL handle is delayed rendering: listed at once, rendered (here: never) when someone asks.
                    // SetClipboardData answers 0 for it even on success, so the placement is checked after the close.
                    Native.SetClipboardData(id, 0);
                    Console.WriteLine($"placed {f.Name} (marker, no data)");
                    continue;
                }

                byte[] bytes = File.ReadAllBytes(Path.Combine(dir, f.File));
                nint handle;
                if (f.Storage == "enhmetafile")
                {
                    handle = Native.SetEnhMetaFileBits((uint)bytes.Length, bytes);
                }
                else
                {
                    handle = Native.GlobalAlloc(0x0002, (nuint)Math.Max(1, bytes.Length));
                    nint pointer = Native.GlobalLock(handle);
                    Marshal.Copy(bytes, 0, pointer, bytes.Length);
                    Native.GlobalUnlock(handle);
                }

                // Ownership passes to the system on success; a failure is reported and the handle is leaked (a probe).
                bool placed = Native.SetClipboardData(id, handle) != 0;
                Console.WriteLine($"{(placed ? "placed" : "FAILED")} {f.Name} ({bytes.Length:N0} bytes)");
            }
        }
        finally
        {
            Native.CloseClipboard();
        }

        Console.WriteLine($"Clipboard #{Native.GetClipboardSequenceNumber()}: {chosen.Count} formats placed.");
        foreach (var f in chosen.Where(f => f.Storage == "marker"))
        {
            Console.WriteLine($"  {f.Name}: {(Native.IsClipboardFormatAvailable(IdOf(f.Name)) ? "listed" : "NOT listed")}");
        }

        if (holdSeconds > 0)
        {
            Console.WriteLine($"Holding the clipboard's ownership {holdSeconds} s (markers live as long as this window).");
            Console.Out.Flush();
            PumpFor(TimeSpan.FromSeconds(holdSeconds));
        }

        return 0;
    }

    /// <summary>
    /// Dispatches this thread's window messages for <paramref name="duration"/>, so the owner window answers the requests
    /// Windows sends it (WM_RENDERFORMAT for a marker: the STATIC class's default answer renders nothing, like Scintilla).
    /// </summary>
    /// <param name="duration">How long.</param>
    private static void PumpFor(TimeSpan duration)
    {
        var until = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < until)
        {
            while (Native.PeekMessage(out var message, 0, 0, 0, 1))
            {
                Native.TranslateMessage(in message);
                Native.DispatchMessage(in message);
            }

            // A probe may sleep between pumps: a render request waits at most this long.
            Thread.Sleep(10);
        }
    }

    /// <summary>Whether a saved format matches one of the names or classes given.</summary>
    /// <param name="format">The saved format.</param>
    /// <param name="names">
    /// Names, or classes written as <c>@class</c>: <c>@app</c> = BetterClipboard's preserve-only formats,
    /// <c>@bc-portable</c> = what it keeps with the setting off, <c>@bc-preserve</c> = what it keeps with the setting on
    /// (so <c>--only @bc-preserve</c> replays exactly what a paste from its history writes today).
    /// </param>
    /// <returns><see langword="true"/> when it matches.</returns>
    private static bool Matches(SavedFormat format, IReadOnlyList<string> names) =>
        names.Any(n => n == format.Name
                       || (n == "@app" && format.Treatment == "preserve-only")
                       || (n == "@bc-portable" && format.Treatment == "portable")
                       || (n == "@bc-preserve" && format.Treatment is "portable" or "preserve-only")
                       || (n.StartsWith('@') && n[1..] == format.Class));

    /// <summary>Reads a saved copy's manifest.</summary>
    /// <param name="dir">The saved folder.</param>
    /// <returns>The saved formats.</returns>
    /// <exception cref="IOException">The manifest is missing or empty.</exception>
    private static List<SavedFormat> Load(string dir) =>
        JsonSerializer.Deserialize<List<SavedFormat>>(File.ReadAllText(Path.Combine(dir, "manifest.json")))
        ?? throw new IOException("The manifest is empty.");

    /// <summary>Opens the clipboard, retrying for about a second: another reader (BetterClipboard) may hold it.</summary>
    /// <param name="owner">The window that opens it.</param>
    /// <returns><see langword="true"/> once open.</returns>
    private static bool OpenWithRetry(nint owner)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (Native.OpenClipboard(owner))
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    /// <summary>The canonical name of a format id, as BetterClipboard persists it.</summary>
    /// <param name="id">Format id.</param>
    /// <returns>A <c>CF_*</c> name, the registered name, or <c>#0xNNNN</c>.</returns>
    private static string NameOf(uint id)
    {
        if (StandardNames.TryGetValue(id, out var standard))
        {
            return standard;
        }

        var buffer = new char[256];
        int length = Native.GetClipboardFormatName(id, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : $"#0x{id:X4}";
    }

    /// <summary>The id of a canonical name in this session (registering it when needed).</summary>
    /// <param name="name">Canonical name.</param>
    /// <returns>The id.</returns>
    /// <exception cref="InvalidOperationException">The name cannot be registered (a <c>#0x</c> name).</exception>
    private static uint IdOf(string name)
    {
        foreach (var (id, standard) in StandardNames)
        {
            if (standard == name)
            {
                return id;
            }
        }

        if (name.StartsWith("#0x", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{name} has no name to register.");
        }

        return Native.RegisterClipboardFormat(name);
    }

    /// <summary>How a format's handle is stored.</summary>
    /// <param name="id">Format id.</param>
    /// <returns><c>memory</c>, <c>enhmetafile</c>, <c>handle</c> or <c>private</c>.</returns>
    private static string StorageOf(uint id) => id switch
    {
        CF_ENHMETAFILE => "enhmetafile",
        CF_BITMAP or CF_METAFILEPICT or CF_PALETTE or 0x0080 or 0x0082 or 0x0083 or 0x008E => "handle",
        >= 0x0300 and <= 0x03FF => "handle",
        >= 0x0200 and <= 0x02FF => "private",
        _ => "memory",
    };

    /// <summary>What BetterClipboard's reader does with a format (<c>ClipboardReader.Read</c>).</summary>
    /// <param name="id">Format id.</param>
    /// <param name="name">Canonical name.</param>
    /// <param name="storage">Its storage.</param>
    /// <param name="hasUnicode">Whether <c>CF_UNICODETEXT</c> is on the clipboard.</param>
    /// <param name="dibFlavor">The DIB flavor enumerated first (the producer's own), if any.</param>
    /// <returns><c>portable</c>, <c>preserve-only</c> or <c>never: reason</c>.</returns>
    private static string TreatmentOf(uint id, string name, string storage, bool hasUnicode, uint? dibFlavor)
    {
        if (storage is "handle" or "enhmetafile")
        {
            return "never: handle format";
        }

        if (storage == "private" || (id < 0xC000 && !StandardNames.ContainsKey(id)))
        {
            return "never: private range";
        }

        if (PrivacyMarkers.Contains(name))
        {
            return "never: privacy marker";
        }

        if (PortableNames.Contains(name) || (id is CF_DIB or CF_DIBV5 && id == dibFlavor))
        {
            return "portable";
        }

        if (id is CF_DIB or CF_DIBV5)
        {
            return "never: synthesized DIB";
        }

        if (hasUnicode && id is CF_TEXT or CF_OEMTEXT)
        {
            return "never: synthesized text";
        }

        return id == CF_LOCALE ? "never: locale" : "preserve-only";
    }

    /// <summary>This probe's class of a format name.</summary>
    /// <param name="name">Canonical name.</param>
    /// <returns>A class name, or <c>other</c>.</returns>
    private static string ClassOf(string name)
    {
        if (OleBookkeeping.Contains(name))
        {
            return "ole-bookkeeping";
        }

        if (ShellBookkeeping.Contains(name))
        {
            return "shell-bookkeeping";
        }

        foreach (var (className, pattern) in Classes)
        {
            if (pattern.IsMatch(name))
            {
                return className;
            }
        }

        return PortableNames.Contains(name) || name.StartsWith("CF_", StringComparison.Ordinal) ? "standard" : "other";
    }

    /// <summary>Copies an HGLOBAL's bytes.</summary>
    /// <param name="handle">Clipboard-owned handle (never freed here).</param>
    /// <returns>The bytes, or <see langword="null"/> when it is not lockable memory.</returns>
    private static byte[]? CopyHandle(nint handle)
    {
        long size = (long)Native.GlobalSize(handle);
        if (size <= 0 || size > Array.MaxLength)
        {
            return null;
        }

        nint pointer = Native.GlobalLock(handle);
        if (pointer == 0)
        {
            return null;
        }

        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, (int)size);
            return bytes;
        }
        finally
        {
            Native.GlobalUnlock(handle);
        }
    }

    /// <summary>A process's name, or a placeholder when it cannot be read.</summary>
    /// <param name="pid">Process id.</param>
    /// <returns>The name.</returns>
    private static string SafeProcessName(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return $"pid {pid} (exited)";
        }
    }

    /// <summary>A window's class name.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The class name, or <c>-</c>.</returns>
    private static string ClassNameOf(nint window)
    {
        var buffer = new char[256];
        int length = window == 0 ? 0 : Native.GetClassName(window, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "-";
    }
}

/// <summary>A message-only window to own the clipboard while the probe holds it (EmptyClipboard needs an owner).</summary>
sealed class HiddenWindow : IDisposable
{
    /// <summary>Creates the window.</summary>
    /// <exception cref="InvalidOperationException">Windows refused to create it.</exception>
    public HiddenWindow()
    {
        Handle = Native.CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        if (Handle == 0)
        {
            throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastPInvokeError()}).");
        }
    }

    /// <summary>The window handle.</summary>
    public nint Handle { get; }

    /// <summary>Destroys the window; content it placed on the clipboard stays (it was rendered at once).</summary>
    public void Dispose() => Native.DestroyWindow(Handle);
}

/// <summary>The Win32 calls the probe makes.</summary>
static class Native
{
    /// <summary>Opens the clipboard for <paramref name="owner"/>.</summary>
    /// <param name="owner">Opening window.</param>
    /// <returns>Success.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool OpenClipboard(nint owner);

    /// <summary>Closes the clipboard.</summary>
    /// <returns>Success.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool CloseClipboard();

    /// <summary>Empties the clipboard and makes the opener its owner.</summary>
    /// <returns>Success.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EmptyClipboard();

    /// <summary>Enumerates the clipboard's formats.</summary>
    /// <param name="format">The previous format, 0 to start.</param>
    /// <returns>The next format, 0 at the end.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint EnumClipboardFormats(uint format);

    /// <summary>A registered format's name.</summary>
    /// <param name="format">Format id.</param>
    /// <param name="name">Buffer.</param>
    /// <param name="max">Buffer length.</param>
    /// <returns>The name's length, 0 when it has none.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClipboardFormatNameW")]
    public static extern int GetClipboardFormatName(uint format, [Out] char[] name, int max);

    /// <summary>Registers (or finds) a format name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Its id.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClipboardFormatW")]
    public static extern uint RegisterClipboardFormat(string name);

    /// <summary>A format's data (renders a delayed format in its producer first).</summary>
    /// <param name="format">Format id.</param>
    /// <returns>The handle, 0 when unavailable.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetClipboardData(uint format);

    /// <summary>Places a format's data.</summary>
    /// <param name="format">Format id.</param>
    /// <param name="memory">The handle.</param>
    /// <returns>The handle, 0 on failure.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetClipboardData(uint format, nint memory);

    /// <summary>The clipboard's owner window.</summary>
    /// <returns>The window, 0 when none.</returns>
    [DllImport("user32.dll")]
    public static extern nint GetClipboardOwner();

    /// <summary>Whether a format is listed (no rendering, no open clipboard needed).</summary>
    /// <param name="format">Format id.</param>
    /// <returns><see langword="true"/> when listed.</returns>
    [DllImport("user32.dll")]
    public static extern bool IsClipboardFormatAvailable(uint format);

    /// <summary>A window message, as <c>PeekMessage</c> fills it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Message
    {
        /// <summary>The window.</summary>
        public nint Window;

        /// <summary>The message.</summary>
        public uint Id;

        /// <summary>WPARAM.</summary>
        public nuint WParam;

        /// <summary>LPARAM.</summary>
        public nint LParam;

        /// <summary>Time posted.</summary>
        public uint Time;

        /// <summary>Cursor X then.</summary>
        public int X;

        /// <summary>Cursor Y then.</summary>
        public int Y;
    }

    /// <summary>Takes the next message of this thread, if any.</summary>
    /// <param name="message">The message.</param>
    /// <param name="window">Window filter (0 = any).</param>
    /// <param name="first">First message id.</param>
    /// <param name="last">Last message id.</param>
    /// <param name="remove">1 = PM_REMOVE.</param>
    /// <returns>Whether a message was taken.</returns>
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    public static extern bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    /// <summary>Translates key messages.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Whether a character message was posted.</returns>
    [DllImport("user32.dll")]
    public static extern bool TranslateMessage(in Message message);

    /// <summary>Sends a message to its window procedure.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The procedure's answer.</returns>
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    public static extern nint DispatchMessage(in Message message);

    /// <summary>The clipboard's sequence number.</summary>
    /// <returns>The number.</returns>
    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    /// <summary>A window's thread and process.</summary>
    /// <param name="window">The window.</param>
    /// <param name="processId">Its process id.</param>
    /// <returns>Its thread id.</returns>
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    /// <summary>A window's class name.</summary>
    /// <param name="window">The window.</param>
    /// <param name="name">Buffer.</param>
    /// <param name="max">Buffer length.</param>
    /// <returns>The length.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    public static extern int GetClassName(nint window, [Out] char[] name, int max);

    /// <summary>Creates a window.</summary>
    /// <param name="exStyle">Extended style.</param>
    /// <param name="className">Class.</param>
    /// <param name="title">Title.</param>
    /// <param name="style">Style.</param>
    /// <param name="x">Left.</param>
    /// <param name="y">Top.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="parent">Parent (HWND_MESSAGE = -3 for a message-only window).</param>
    /// <param name="menu">Menu.</param>
    /// <param name="instance">Instance.</param>
    /// <param name="param">Creation parameter.</param>
    /// <returns>The window, 0 on failure.</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateWindowExW")]
    public static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    /// <summary>Destroys a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Success.</returns>
    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(nint window);

    /// <summary>Allocates global memory.</summary>
    /// <param name="flags">GMEM_* flags.</param>
    /// <param name="bytes">Size.</param>
    /// <returns>The handle.</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint GlobalAlloc(uint flags, nuint bytes);

    /// <summary>Locks global memory.</summary>
    /// <param name="memory">The handle.</param>
    /// <returns>The pointer.</returns>
    [DllImport("kernel32.dll")]
    public static extern nint GlobalLock(nint memory);

    /// <summary>Unlocks global memory.</summary>
    /// <param name="memory">The handle.</param>
    /// <returns>Whether it is still locked.</returns>
    [DllImport("kernel32.dll")]
    public static extern bool GlobalUnlock(nint memory);

    /// <summary>A global memory block's size.</summary>
    /// <param name="memory">The handle.</param>
    /// <returns>The size, 0 for handles that are not global memory.</returns>
    [DllImport("kernel32.dll")]
    public static extern nuint GlobalSize(nint memory);

    /// <summary>An enhanced metafile's bytes.</summary>
    /// <param name="metafile">The metafile.</param>
    /// <param name="size">Buffer size (0 to ask the size).</param>
    /// <param name="buffer">Buffer, or <see langword="null"/>.</param>
    /// <returns>The size.</returns>
    [DllImport("gdi32.dll")]
    public static extern uint GetEnhMetaFileBits(nint metafile, uint size, [Out] byte[]? buffer);

    /// <summary>An enhanced metafile from bytes.</summary>
    /// <param name="size">Byte count.</param>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The metafile, 0 on failure.</returns>
    [DllImport("gdi32.dll")]
    public static extern nint SetEnhMetaFileBits(uint size, byte[] bytes);
}
