namespace BetterClipboard.Core.Model;

/// <summary>
/// A raw snapshot of clipboard content handed from the platform layer (live listener or an importer) to
/// the capture pipeline. It is not yet classified, deduplicated or persisted.
/// </summary>
/// <remarks>
/// Captures are immutable once built and may cross threads freely (listener thread → service worker).
/// Keep them small: the listener already dropped formats over the size cap, and nothing here should be
/// retained after <see cref="Services.ClipHistoryService"/> has stored it.
/// </remarks>
public sealed class ClipCapture
{
    /// <summary>
    /// The captured formats in the clipboard's enumeration order (most descriptive first — the order
    /// they will be replayed in). Privacy marker formats are never included.
    /// </summary>
    public required IReadOnlyList<ClipFormatData> Formats { get; init; }

    /// <summary>
    /// When the content was copied. For live captures this is "now"; imports carry the original
    /// Windows timestamp so imported items slot into history chronologically.
    /// </summary>
    public DateTimeOffset CapturedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>The application that produced the content, when known.</summary>
    public SourceAppInfo? Source { get; init; }

    /// <summary>Where the capture came from; controls duplicate-merge behavior (see <see cref="ClipOrigin"/>).</summary>
    public ClipOrigin Origin { get; init; } = ClipOrigin.Captured;

    /// <summary>
    /// The document inside <see cref="Source"/> the content came from, when an integration knows it (a Notepad++ tab's name);
    /// stored as <see cref="ClipEntry.SourceTitle"/>. A bump keeps an earlier title when this is <see langword="null"/>.
    /// </summary>
    public string? SourceTitle { get; init; }

    /// <summary>
    /// The file the content was read from, when an integration read it from disk (a screenshot ShareX, Snipping Tool or
    /// Win+PrtScn saved); stored as <see cref="ClipEntry.File"/>. A bump replaces an earlier file with this one (the newest
    /// save is the likeliest to still exist) and keeps it when this is <see langword="null"/>, so a clipboard copy of the
    /// same picture that comes after the file never drops its path.
    /// </summary>
    public SourceFile? File { get; init; }

    /// <summary>
    /// Request to pin the stored entry (used when importing items the user pinned in Win+V). Pinning is
    /// only ever added by a capture, never removed — an import cannot unpin something the user pinned here.
    /// </summary>
    public bool Pin { get; init; }

    /// <summary>
    /// Finds a format by canonical name.
    /// </summary>
    /// <param name="name">Canonical format name (ordinal comparison).</param>
    /// <returns>The first matching format, or <see langword="null"/> when absent.</returns>
    public ClipFormatData? Find(string name)
    {
        foreach (var format in Formats)
        {
            if (string.Equals(format.Name, name, StringComparison.Ordinal))
            {
                return format;
            }
        }

        return null;
    }

    /// <summary>
    /// This capture without its picture's uncompressed bitmap, when the picture is there as a PNG too: the same pixels at a
    /// tenth of the size or less. For a capture that is too large with both (<c>ClipHistoryService</c>); the bitmap is made
    /// again when the entry goes back onto the clipboard.
    /// </summary>
    /// <returns>The smaller capture; <see langword="null"/> when there is nothing to leave out, or only the bitmap has the picture.</returns>
    public ClipCapture? WithoutBitmapTwin()
    {
        if (!Formats.Any(f => f.Name is ClipFormatNames.Png or ClipFormatNames.PngMime) || !Formats.Any(IsBitmap))
        {
            return null;
        }

        // Every member by hand (a test compares them all): this type is no record, whose equality would compare payloads.
        return new ClipCapture
        {
            Formats = [.. Formats.Where(f => !IsBitmap(f))],
            CapturedAtUtc = CapturedAtUtc,
            Source = Source,
            Origin = Origin,
            SourceTitle = SourceTitle,
            File = File,
            Pin = Pin,
        };

        static bool IsBitmap(ClipFormatData format) => format.Name is ClipFormatNames.Dib or ClipFormatNames.DibV5;
    }

    /// <summary>Total payload size across all formats, in bytes (what the entry will cost on disk).</summary>
    public long TotalBytes
    {
        get
        {
            long total = 0;
            foreach (var format in Formats)
            {
                total += format.Data.LongLength;
            }

            return total;
        }
    }
}
