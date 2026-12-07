namespace BetterClipboard.Core.Storage;

/// <summary>
/// Which slice of history a query returns (the filter pills in the flyout).
/// </summary>
public enum ClipFilter
{
    /// <summary>Everything.</summary>
    All = 0,

    /// <summary>Only pinned entries.</summary>
    Pinned = 1,

    /// <summary>Text-like entries: plain text, rich text and color literals.</summary>
    Text = 2,

    /// <summary>Image entries.</summary>
    Images = 3,

    /// <summary>Link entries.</summary>
    Links = 4,

    /// <summary>
    /// File lists (files copied in Explorer) and text entries that are nothing but file-system paths
    /// (<see cref="Model.ClipEntry.PathCount"/> above 0, e.g. <c>C:\a\b.txt</c> or <c>src/app.cs</c> copied as
    /// text) — the latter also stay under <see cref="Text"/>.
    /// </summary>
    Files = 5,

    /// <summary>
    /// Everything that came from ShareX: screenshots picked up from its folders (<see cref="Model.ClipOrigin.ShareX"/>)
    /// and anything ShareX put on the clipboard (source app <c>ShareX.exe</c>).
    /// </summary>
    ShareX = 6,

    /// <summary>
    /// Commands run with Win+R (the Run dialog): every entry with a run time (<see cref="Model.ClipEntry.LastRunUtc"/>),
    /// whatever its origin — kept here long after Windows' own list of 26 forgot them.
    /// </summary>
    Run = 7,

    /// <summary>
    /// The stored half of the panel's Everything tab: items pasted, copied or kept from the tab
    /// (<see cref="Model.ClipOrigin.Everything"/>) and anything voidtools Everything put on the clipboard (source
    /// app <c>Everything.exe</c>, e.g. Ctrl+C or Ctrl+Shift+C on a result).
    /// </summary>
    /// <remarks>
    /// The tab also lists the files opened in Everything, live from Everything's run history. Those are not
    /// history entries, so this filter alone (the command line's <c>-f everything</c>) never returns them.
    /// </remarks>
    Everything = 8,

    /// <summary>
    /// The stored half of the panel's Pwsh tab: PowerShell commands pasted, copied or kept from the tab
    /// (<see cref="Model.ClipOrigin.PowerShell"/>, or a row such a keep bumped, whose source app became "PowerShell").
    /// </summary>
    /// <remarks>
    /// The tab also lists every command in PowerShell's history file, read live; those are not history entries, so
    /// this filter alone (the command line's <c>-f pwsh</c>) never returns them.
    /// </remarks>
    PowerShell = 9,

    /// <summary>
    /// The stored half of the panel's Cmd tab: Command Prompt commands pasted, copied or kept from the tab
    /// (<see cref="Model.ClipOrigin.Cmd"/>, or a row such a keep bumped, whose source app became "Command Prompt").
    /// </summary>
    /// <remarks>The commands read from cmd windows (and kept after they closed) are not history entries.</remarks>
    Cmd = 10,

    /// <summary>
    /// The stored half of the panel's Claude tab: prompts pasted, copied or kept from the tab
    /// (<see cref="Model.ClipOrigin.ClaudeCode"/>, or a row such a keep bumped), and anything Claude Code itself put on the
    /// clipboard (source app "Claude Code": its executable describes itself so).
    /// </summary>
    /// <remarks>
    /// The tab also lists every prompt in the prompt archive; those are not history entries, so this filter alone (the
    /// command line's <c>-f claude</c>) never returns them — <c>bclip prompts</c> does.
    /// </remarks>
    ClaudeCode = 11,

    /// <summary>
    /// The stored half of the panel's Codex tab: prompts pasted, copied or kept from the tab
    /// (<see cref="Model.ClipOrigin.Codex"/>, or a row such a keep bumped, whose source app became "Codex").
    /// </summary>
    /// <remarks>The archived prompts are not history entries (see <see cref="ClaudeCode"/>).</remarks>
    Codex = 12,

    /// <summary>
    /// The panel's Snipping tab: screenshots Windows' own tools saved — Snipping Tool's auto-save and Win+PrtScn
    /// (<see cref="Model.ClipOrigin.WindowsScreenshot"/>) — and whatever Snipping Tool put on the clipboard (source
    /// <c>SnippingTool.exe</c>), which is how a snip arrives when its file is not saved or came first.
    /// </summary>
    /// <remarks>
    /// Also matched by the source names the import gives ("Snipping Tool", "Win+PrtScn"): an import that bumped a row
    /// first stored by an earlier copy keeps that row's origin but takes the source name.
    /// </remarks>
    Snipping = 13,

    /// <summary>
    /// The panel's Notepad++ tab: the text of unsaved Notepad++ tabs (<see cref="Model.ClipOrigin.NotepadPlusPlusTab"/>), the
    /// paths of files opened in Notepad++ (<see cref="Model.ClipOrigin.NotepadPlusPlusFile"/>), and whatever Notepad++ put on
    /// the clipboard (source <c>notepad++.exe</c>, whose file description is "Notepad++").
    /// </summary>
    /// <remarks>
    /// Also matched by the source name "Notepad++": an opened file or a tab's text that bumped a row first stored by an
    /// earlier copy keeps that row's origin but takes the source.
    /// </remarks>
    NotepadPlusPlus = 14,
}

/// <summary>
/// A page request against the history.
/// </summary>
/// <remarks>
/// Paging is offset-based: cheap for the few hundred rows a user actually scrolls through, but items
/// arriving while paging shift offsets by one — the UI tolerates that by de-duplicating on
/// <see cref="Model.ClipEntry.Id"/> when appending pages.
/// </remarks>
public sealed record ClipQuery
{
    /// <summary>
    /// Free-text search. Whitespace-separated terms are ANDed; terms of 3+ characters use the trigram
    /// full-text index (substring semantics), shorter terms fall back to a <c>LIKE</c> scan.
    /// <see langword="null"/>/blank means no search.
    /// </summary>
    public string? SearchText { get; init; }

    /// <summary>
    /// How <see cref="SearchText"/> matches — the search box's "Aa" (match case), "W" (whole word) and ".*" (regular
    /// expression) toggles. <see cref="SearchOptions.None"/>, the default, is the classic search described there.
    /// </summary>
    /// <remarks>
    /// Anything else makes the store run each candidate's indexed text through <see cref="SearchMatcher"/>: exact,
    /// but a regular expression scans the whole slice (filter, <see cref="GroupIds"/> and <see cref="UsedSince"/> still
    /// narrow it).
    /// An invalid pattern makes the query throw <see cref="SearchPatternException"/>; a pattern that needs the
    /// backtracking engine and runs too long on one entry, <see cref="SearchTooSlowException"/>.
    /// </remarks>
    public SearchOptions SearchOptions { get; init; }

    /// <summary>The slice to return.</summary>
    public ClipFilter Filter { get; init; } = ClipFilter.All;

    /// <summary>Rows to skip (paging).</summary>
    public int Offset { get; init; }

    /// <summary>Maximum rows to return; clamped to 1–1000 by the store.</summary>
    public int Limit { get; init; } = 100;

    /// <summary>Whether pinned entries sort before unpinned ones (otherwise pure recency).</summary>
    public bool PinnedFirst { get; init; } = true;

    /// <summary>
    /// Order the page by stored size, largest first (equal sizes most recently used first), instead of by recency;
    /// <see cref="PinnedFirst"/> is then ignored. <c>bclip list --sort size</c>: what an AI assistant asks for when the size
    /// budget fills up and it is to free space (CLAUDE.md §2.60).
    /// </summary>
    /// <remarks>
    /// There is no index on the size, so SQLite sorts the matching rows (their small columns only; the sort runs in memory,
    /// <c>temp_store = MEMORY</c>): fine for a command run now and then, not for a list the panel reloads.
    /// </remarks>
    public bool LargestFirst { get; init; }

    /// <summary>
    /// Only entries last copied or pasted at or after this instant (e.g. "what did I copy in the last
    /// hour" from the command line); <see langword="null"/> = no time limit. Compared against
    /// <see cref="Model.ClipEntry.LastUsedUtc"/>, so an old item copied again counts as recent.
    /// </summary>
    public DateTimeOffset? UsedSince { get; init; }

    /// <summary>
    /// Only entries in at least one of these <see cref="Model.ClipGroup"/>s: the panel's selected group icons (one, or
    /// several picked with Ctrl+click or Shift+click); <see langword="null"/> or empty = the regular view over the
    /// whole history. Combines with <see cref="Filter"/>, <see cref="SearchText"/>, <see cref="SearchOptions"/> and
    /// <see cref="UsedSince"/> (e.g. the images of two groups, or a search inside them).
    /// </summary>
    /// <remarks>
    /// The groups are merged, not listed one after the other: an entry in several of them is returned once, and the
    /// page is ordered like any other page (<see cref="PinnedFirst"/>, then most recently used), never group by group,
    /// so paging stays a plain offset over one list. Ids of groups that no longer exist match nothing, and duplicate
    /// ids are ignored.
    /// </remarks>
    public IReadOnlyList<long>? GroupIds { get; init; }

    /// <summary>
    /// Tabs whose entries are left out: the panel's tabs hidden with <i>Hide tab &amp; clipboard rows</i>
    /// (<see cref="Settings.AppSettings.HiddenTabRows"/>). An entry any of these tabs lists is not returned — unless it is
    /// in a group, which keeps it wherever it shows (the owner's choice, 2026-11-09). <see langword="null"/> or empty =
    /// nothing left out. Combines with every other condition here.
    /// </summary>
    /// <remarks>
    /// Each tab counts with exactly the filter it lists with, so a tab's rows are what its tab showed. <see cref="ClipFilter.All"/>
    /// here leaves nothing out (it is never hidden). Only the panel sets this: the command line lists everything.
    /// </remarks>
    public IReadOnlyList<ClipFilter>? HiddenRows { get; init; }

    /// <summary>
    /// The search as it reads typed through the PC's other keyboard layouts ("akuo" on an English layout is "שלום" on the
    /// Hebrew one), for FUZZ's "wrong layout" level (<see cref="SearchOptions.Fuzzy"/>; CLAUDE.md §2.78). The Windows layer
    /// works them out from the installed layouts; <see langword="null"/> or empty = none. Ignored without FUZZ.
    /// </summary>
    public IReadOnlyList<string>? SearchAlternates { get; init; }

    /// <summary>
    /// The moment a FUZZ search's ages are measured from (<see cref="Search.SearchRanking.RankedAt"/>), fixed for every page of
    /// one load so the pages agree; <see langword="null"/> = now. Ignored without FUZZ.
    /// </summary>
    public DateTimeOffset? RankedAt { get; init; }

    /// <summary>
    /// List only the cards found by their title, when there are any: when the search matches the title of some card in the
    /// query's slice (its <see cref="Filter"/>, <see cref="GroupIds"/>, <see cref="UsedSince"/> and <see cref="HiddenRows"/>),
    /// the result holds those cards alone, each marked <see cref="Model.ClipEntry.FoundByTitle"/>; the cards found by their
    /// text come back once no title in the slice matches. Off (the default), a search lists both together, as
    /// <c>bclip search</c> does.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The panel's rule (the owner's choice, 2026-12-07: "When the letters are in some card's title, list only the cards with
    /// that title; text matches appear only when no title matches"; CLAUDE.md §2.73). Two letters of a title then list the
    /// cards with that title, instead of burying them among the hundreds of texts that hold those two letters.
    /// </para>
    /// <para>
    /// The footgun: a short search matches many titles' letters, so while any titled card of the slice holds the letters, no
    /// card is found by its text at all. The slice decides: a tab without a matching title lists its text matches as before.
    /// Asked once per query, over the titled cards alone (the partial index <c>ix_clips_title</c>), so the price is the few
    /// titled rows of the history; ignored without a search. Under FUZZ the cards are ranked by how well their titles matched.
    /// </para>
    /// </remarks>
    public bool TitleMatchesOnly { get; init; }
}
