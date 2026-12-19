namespace BetterClipboard.Core.Model;

/// <summary>
/// Where a clip came from. Persisted as an integer (<c>clips.origin</c>) — append only, never renumber.
/// </summary>
/// <remarks>
/// The origin changes how duplicates are merged: a live <see cref="Captured"/> copy of existing content
/// bumps it to the top (the user just copied it again), while an import of existing content must
/// <b>not</b> reorder history — imports run at every startup and would otherwise shuffle old items back
/// to the top each time.
/// </remarks>
public enum ClipOrigin
{
    /// <summary>Observed live by our clipboard listener.</summary>
    Captured = 0,

    /// <summary>Imported from the WinRT <c>Clipboard.GetHistoryItemsAsync()</c> history (Win+V).</summary>
    WindowsHistory = 1,

    /// <summary>Imported by decrypting Windows' on-disk pinned store (<c>...\Clipboard\Pinned</c>).</summary>
    WindowsPinned = 2,

    /// <summary>
    /// A screenshot ShareX saved to one of its screenshot folders, picked up by the ShareX integration.
    /// </summary>
    /// <remarks>
    /// Hybrid on purpose. Like <see cref="Captured"/> it is a new event, so an existing duplicate is bumped
    /// and paused capture skips it. Like an import it never lifts a tombstone and is skipped when older
    /// than the last "clear history": the startup catch-up scan can rediscover files, and that must not
    /// bring back a screenshot the user deleted.
    /// </remarks>
    ShareX = 3,

    /// <summary>
    /// A command the user ran with Win+R (the Run dialog) — seen as a change of Windows' Run history while
    /// BetterClipboard watched it, found by a rescan since the last one, or run again from the panel.
    /// </summary>
    /// <remarks>
    /// A new event like <see cref="Captured"/>: an existing duplicate is bumped (the user just ran it again),
    /// paused capture skips it, and it lifts a tombstone — running something again is as explicit as copying
    /// it again. Safe because a rescan only ever reports runs newer than its stored snapshot of the Run
    /// history, never the old list (that arrives as <see cref="RunDialogHistory"/>). The store marks it with
    /// a run time, which puts it in the Run tab.
    /// </remarks>
    RunDialog = 4,

    /// <summary>
    /// A Win+R command Windows still remembered when the Run history was first read (the feature switched on
    /// for this history) — run at some unknown time before BetterClipboard watched.
    /// </summary>
    /// <remarks>
    /// An import: an existing duplicate is not reordered (it only gains a run time), pause does not apply,
    /// and it never resurrects content the user deleted or cleared — switching the feature off and on again
    /// re-reads the same old list and must not bring deleted commands back.
    /// </remarks>
    RunDialogHistory = 5,

    /// <summary>
    /// A file or folder from the panel's Everything tab (something the user opened in voidtools Everything)
    /// that the user pasted, copied or kept there (pin, group, forget).
    /// </summary>
    /// <remarks>
    /// Always the result of an explicit action, never of a background scan, so it behaves exactly like a live
    /// <see cref="Captured"/> copy: an existing duplicate is bumped, a tombstone is lifted (the user asked for
    /// it again), and pause, ignored apps, the size limit and "Forget forever" apply. Only the files the user
    /// acts on are stored; the rest of Everything's run history stays in Everything, shown live by the tab.
    /// </remarks>
    Everything = 6,

    /// <summary>
    /// A PowerShell command from the panel's Pwsh tab (read live from PowerShell's history file) that the user
    /// pasted, copied or kept there (pin, group).
    /// </summary>
    /// <remarks>
    /// An explicit action, never a background scan, so it behaves like a live <see cref="Captured"/> copy (the
    /// <see cref="Everything"/> rules): a duplicate is bumped, a tombstone is lifted, and pause, ignored apps
    /// ("PowerShell"), the size limit and "Forget forever" apply. The thousands of commands in the file stay there —
    /// only the ones acted on become history (see <see cref="Shells.ShellTab"/>).
    /// </remarks>
    PowerShell = 7,

    /// <summary>
    /// A Command Prompt command from the panel's Cmd tab (read from open cmd windows, or kept by BetterClipboard
    /// after its window closed) that the user pasted, copied or kept there.
    /// </summary>
    /// <remarks>Behaves exactly like <see cref="PowerShell"/>; ignored apps match "cmd".</remarks>
    Cmd = 8,

    /// <summary>
    /// A prompt from the panel's Claude tab (one the user sent to Claude Code, kept in the prompt archive) that the user
    /// pasted, copied or kept there (pin, group).
    /// </summary>
    /// <remarks>
    /// An explicit action, never a background scan, so it behaves like a live <see cref="Captured"/> copy (the
    /// <see cref="PowerShell"/> rules): a duplicate is bumped, a tombstone is lifted, and pause, ignored apps ("claude"),
    /// the size limit and "Forget forever" apply. The archive itself is not history: its thousands of prompts stay in
    /// their own table (<see cref="Prompts.PromptAgent"/>, CLAUDE.md §2.21) until one is acted on.
    /// </remarks>
    ClaudeCode = 9,

    /// <summary>A prompt from the panel's Codex tab that the user pasted, copied or kept there.</summary>
    /// <remarks>Behaves exactly like <see cref="ClaudeCode"/>; ignored apps match "codex".</remarks>
    Codex = 10,

    /// <summary>
    /// A screenshot Windows' own tools saved to the Screenshots folder — Snipping Tool's auto-save (Win+Shift+S, PrtScn)
    /// or Win+PrtScn — picked up by the Windows screenshots integration (the panel's Snipping tab).
    /// </summary>
    /// <remarks>
    /// The same hybrid as <see cref="ShareX"/>, for the same reasons. Like a live copy it is a new event: an existing
    /// duplicate is bumped — Snipping Tool copies every snip to the clipboard too, and the pixel hash merges the file with
    /// that copy — and pause, ignored apps (the source tells the tool: "SnippingTool", "Win+PrtScn"), the size limit and
    /// "Forget forever" apply. Like an import it never lifts a tombstone and is skipped when older than the last "clear
    /// history": the startup catch-up rediscovers files, and must not bring back a screenshot the user deleted.
    /// </remarks>
    WindowsScreenshot = 11,

    /// <summary>
    /// The text of an unsaved Notepad++ tab ("new 3"), read from the backup file Notepad++ keeps for it and tracked by the
    /// Notepad++ integration (CLAUDE.md §2.41): updated in place while it changes a little and the tab alone holds the entry,
    /// split into a new copy once more than a fifth of its text is gone (<see cref="Documents.TrackedDocumentRule"/>) or
    /// once something else holds the entry too (a copy of it, an import, an edit, another tab with the same text).
    /// </summary>
    /// <remarks>
    /// The <see cref="ShareX"/> hybrid, for the same reason. Like a live copy a new version is a new event: pause skips it
    /// (unless it is the first activation's import of the tabs Notepad++ already remembers), ignored apps ("notepad++"), the
    /// size limit and "Forget forever" apply, and a version equal to an existing entry bumps it. Like an import it never
    /// lifts a tombstone and is skipped when older than the last "clear history": every start reads the tabs again, and
    /// must not bring back text the user deleted.
    /// </remarks>
    NotepadPlusPlusTab = 12,

    /// <summary>
    /// The full path of a file opened in Notepad++, recorded as if it was copied (CLAUDE.md §2.41). Opening the same file
    /// again moves its one entry from its old date to now.
    /// </summary>
    /// <remarks>
    /// A new event like <see cref="RunDialog"/>: an existing duplicate is bumped (the same path copied before is the same
    /// entry), paused capture skips it, and it lifts a tombstone — opening a file is as explicit as copying its path. Only
    /// openings seen while BetterClipboard watches count; the files Notepad++ restores from its last session are not
    /// openings.
    /// </remarks>
    NotepadPlusPlusFile = 13,

    /// <summary>
    /// Text or a file list the user edited in the panel's editor and saved as a card of its own (CLAUDE.md §2.71): *Save as
    /// copy*, or *Save* on a card another app keeps (a Notepad++ tab, a prompt, a command, a Win+R command, an Everything
    /// pick), which is never changed in place so that app's later changes keep landing on the original.
    /// </summary>
    /// <remarks>
    /// Saved through <see cref="Services.ClipHistoryService.SaveEditAsync"/>, never through the capture path, because it is
    /// the most explicit action there is: an existing duplicate is bumped (the copy is that card), a tombstone is lifted,
    /// and neither "pause capturing" nor ignored apps apply; the size limit and "Forget forever" do (the save is refused
    /// and the editor says why). The copy keeps the original's source app, so it is listed in the original's tab — a
    /// Notepad++ tab's edited copy in the Notepad++ tab — but carries no Win+R run time: an edited command was never run,
    /// and running arbitrary text is one mistaken click from harm. Older versions read the number as an unknown origin
    /// and treat the card like a copy.
    /// </remarks>
    Edited = 14,
}
