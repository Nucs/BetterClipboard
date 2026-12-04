using System.Globalization;
using System.Text;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Search;

namespace BetterClipboard.Core.Shells;

/// <summary>
/// The rules of the panel's shell tabs (Pwsh, Cmd): which rows they show, in which order, and the user's "hide"
/// choices. Each tab merges two sources: history entries kept from it (<see cref="Storage.ClipFilter.PowerShell"/>,
/// <see cref="Storage.ClipFilter.Cmd"/>) and the commands the shell remembers, read live (<see cref="ShellCommand"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>A live view, stored only on action</b> — the Everything tab's design (CLAUDE.md §2.14). PowerShell's history
/// file already keeps every command forever, and it holds thousands: importing them would bury the clipboard
/// history under them and spend its item limit. So a command becomes a history entry only when the user pastes,
/// copies, pins or groups it.
/// </para>
/// <para>
/// <b>Merging</b> (<see cref="MergedTabOrder{TItem}"/>): newest first by each row's newest activity — a stored entry's
/// last use, a live command's last time seen typed — with pinned entries on top when the "pinned on top" setting asks for
/// it. A live command that is also stored (same content hash) shows once, as the entry, which carries pins and groups, at
/// the newer of the two times. PowerShell's commands carry no times: they keep the file's order, a kept command shows
/// where PowerShell's history has it, and only a command used after the newest one PowerShell saved
/// (<c>newestTypedUtc</c>) goes above them all. Forgotten commands never show; hidden ones neither.
/// </para>
/// <para>
/// Until 2026-11-11 every stored entry came first, whatever its age: a command pasted from the tab once stayed its first
/// row for good (the same fault as the prompt tabs', CLAUDE.md §2.21).
/// </para>
/// <para>
/// <b>Hiding.</b> Delete on a live command cannot delete anything from the shell (BetterClipboard only reads), so it
/// hides the command until it is typed again: the hide remembers <see cref="ShellCommand.Count"/>, and a higher count
/// shows it again. Kept in the encrypted store (<see cref="HiddenStateName"/>), newest first, as many as Settings allows
/// (<see cref="Settings.AppSettings.MaxHiddenPowerShellCommands"/>, <see cref="Settings.AppSettings.MaxHiddenCmdCommands"/>:
/// no limit by default; the newest 1,000 until 2026-11-21).
/// </para>
/// <para>
/// <b>Every row.</b> A tab shows all of its rows (CLAUDE.md §2.62): every live command the shell remembers and every entry
/// kept from it. The panel merges them at once and turns them into cards a page at a time as the list scrolls
/// (<see cref="Presentation.RowPages{TRow}"/>). Until 2026-11-21 a tab showed the newest 500 live commands and loaded 200 kept
/// entries (the constants <c>MaxCommands</c> and <c>MaxStoredEntries</c>, and <c>CapCommands</c>).
/// </para>
/// </remarks>
public static class ShellTab
{
    /// <summary>The store state name of a shell's hidden commands (<see cref="FormatHidden"/>).</summary>
    /// <param name="shell">The shell.</param>
    /// <returns><c>pwsh.hidden</c> or <c>cmd.hidden</c>.</returns>
    public static string HiddenStateName(ShellKind shell) => shell == ShellKind.PowerShell ? "pwsh.hidden" : "cmd.hidden";

    /// <summary>
    /// Merges stored entries and live commands into a tab's rows (see class remarks).
    /// </summary>
    /// <param name="stored">The tab's stored entries, any order.</param>
    /// <param name="commands">
    /// Live commands, newest first; a text listed twice shows once (its first listing decides whether it is hidden).
    /// </param>
    /// <param name="hidden">Hidden commands (<see cref="ParseHidden"/>).</param>
    /// <param name="forgottenFingerprints">The commands' <see cref="ShellCommand.Fingerprint"/>s that are on the "Forget forever" list.</param>
    /// <param name="pinnedFirst">Put pinned entries on top (the "pinned on top" setting).</param>
    /// <param name="newestTypedUtc">
    /// For a shell whose commands carry no times (PowerShell): when its newest command was typed — the history file's last
    /// write. A stored entry used at or after it goes above every command. <see langword="null"/> for the Command Prompt,
    /// whose commands carry their own times.
    /// </param>
    /// <param name="ranking">
    /// FUZZ's order (CLAUDE.md §2.78; <see cref="MergedTabOrder{TItem}"/>'s rank mode), or <see langword="null"/> for the order
    /// by time. The stored entries then carry their qualities (the store's FUZZ query), the commands' come from
    /// <paramref name="qualityOf"/>.
    /// </param>
    /// <param name="qualityOf">A command's match quality; required with <paramref name="ranking"/>.</param>
    /// <returns>The rows in display order, each with the time it sorts by (<see cref="ShellTabRow.Time"/>).</returns>
    /// <exception cref="ArgumentNullException">
    /// An argument is <see langword="null"/> (<paramref name="ranking"/> may be; <paramref name="qualityOf"/> only without it).
    /// </exception>
    public static IReadOnlyList<ShellTabRow> Merge(
        IReadOnlyList<ClipEntry> stored,
        IReadOnlyList<ShellCommand> commands,
        IReadOnlyList<HiddenCommand> hidden,
        IReadOnlySet<string> forgottenFingerprints,
        bool pinnedFirst,
        DateTimeOffset? newestTypedUtc = null,
        SearchRanking? ranking = null,
        Func<ShellCommand, double>? qualityOf = null)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(forgottenFingerprints);

        // Filtered before the merge: a forgotten or hidden command never shows, and so never places its stored twin either
        // (that entry then goes by its own last use). A repeat is dropped before the hide is checked, as before.
        var hiddenCounts = ToLookup(hidden);
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var shown = new List<ShellCommand>(commands.Count);
        foreach (var command in commands)
        {
            if (!listed.Add(command.ContentHash)
                || forgottenFingerprints.Contains(command.Fingerprint)
                || IsHidden(command, hiddenCounts))
            {
                continue;
            }

            shown.Add(command);
        }

        var order = new MergedTabOrder<ShellCommand>(stored, pinnedFirst, c => c.ContentHash, c => c.LastSeen, ranking, qualityOf);
        return order.Next(shown, last: true, newestTypedUtc)
            .Select(r => new ShellTabRow(r.Entry, r.Item, r.Time))
            .ToList();
    }

    /// <summary>Whether a command is hidden: hidden at its current count or a higher one (not typed since).</summary>
    /// <param name="command">The command.</param>
    /// <param name="hidden">Hidden counts by content hash (<see cref="ToLookup"/>).</param>
    /// <returns><see langword="true"/> when the tab must not show it.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static bool IsHidden(ShellCommand command, IReadOnlyDictionary<string, int> hidden)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(hidden);
        return hidden.TryGetValue(command.ContentHash, out var count) && command.Count <= count;
    }

    /// <summary>
    /// Records a hide: the command stays hidden until it is typed again (its count grows past the current one).
    /// </summary>
    /// <param name="hidden">The current hides, newest first (not changed).</param>
    /// <param name="contentHash">The command's <see cref="ShellCommand.ContentHash"/>.</param>
    /// <param name="count">Its current <see cref="ShellCommand.Count"/>.</param>
    /// <param name="limit">
    /// Most hides kept (<see cref="Settings.ListLimit"/>: 0 or less = no limit, the default); the oldest go first, which
    /// can only bring an old command back. The caller passes the shell's setting.
    /// </param>
    /// <returns>The new hides, newest first (this one), at most <paramref name="limit"/> when one is set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hidden"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="contentHash"/> is null or blank.</exception>
    public static IReadOnlyList<HiddenCommand> Hide(IReadOnlyList<HiddenCommand> hidden, string contentHash, int count, int limit = 0)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        int keep = Settings.ListLimit.Effective(limit);

        // Sized by what is there, never by the limit: an unlimited one is int.MaxValue.
        var next = new List<HiddenCommand>(Math.Min(hidden.Count + 1, keep)) { new(contentHash, Math.Max(1, count)) };
        next.AddRange(hidden.Where(h => !string.Equals(h.ContentHash, contentHash, StringComparison.Ordinal)).Take(keep - 1));
        return next;
    }

    /// <summary>
    /// The hides under a limit: the newest <paramref name="limit"/> (a lowered setting applies at once,
    /// <c>AppController.Limits.cs</c>), or all of them when there is none.
    /// </summary>
    /// <param name="hidden">The hides, newest first (not changed).</param>
    /// <param name="limit">Most hides kept (<see cref="Settings.ListLimit"/>: 0 or less = no limit).</param>
    /// <returns>The hides kept, newest first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hidden"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<HiddenCommand> Trim(IReadOnlyList<HiddenCommand> hidden, int limit)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        return hidden.Take(Settings.ListLimit.Effective(limit)).ToList();
    }

    /// <summary>The hides as a lookup by content hash (the first, i.e. newest, wins for a hash listed twice).</summary>
    /// <param name="hidden">The hides, newest first.</param>
    /// <returns>Count by content hash.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hidden"/> is <see langword="null"/>.</exception>
    public static IReadOnlyDictionary<string, int> ToLookup(IReadOnlyList<HiddenCommand> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var h in hidden)
        {
            lookup.TryAdd(h.ContentHash, h.Count);
        }

        return lookup;
    }

    /// <summary>
    /// Reads the stored hides: one per line, the count, a tab, the content hash; newest first. Malformed lines are
    /// skipped — a bad line can only un-hide one command. No command text is ever stored here, only its hash.
    /// </summary>
    /// <param name="value">The state value; <see langword="null"/> or empty when nothing is hidden.</param>
    /// <returns>
    /// Every hide stored, newest first. Not trimmed: the limit is applied when the list is written (<see cref="Hide"/>,
    /// <see cref="Trim"/>), so a raised or lifted limit loses nothing that is still stored.
    /// </returns>
    public static IReadOnlyList<HiddenCommand> ParseHidden(string? value)
    {
        var result = new List<HiddenCommand>();
        if (string.IsNullOrEmpty(value))
        {
            return result;
        }

        foreach (var line in value.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = line.IndexOf('\t', StringComparison.Ordinal);
            var hash = tab < 0 ? string.Empty : line[(tab + 1)..].TrimEnd('\r');
            if (tab <= 0 || hash.Length == 0
                || !int.TryParse(line.AsSpan(0, tab), NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 1)
            {
                continue;
            }

            result.Add(new HiddenCommand(hash, count));
        }

        return result;
    }

    /// <summary>Writes hides for <see cref="ParseHidden"/>, in the given order (newest first), at most <paramref name="limit"/> when one is set.</summary>
    /// <param name="hidden">The hides.</param>
    /// <param name="limit">Most hides written (<see cref="Settings.ListLimit"/>: 0 or less = no limit, the default).</param>
    /// <returns>The state value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hidden"/> is <see langword="null"/>.</exception>
    public static string FormatHidden(IReadOnlyList<HiddenCommand> hidden, int limit = 0)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        var builder = new StringBuilder();
        foreach (var h in hidden.Take(Settings.ListLimit.Effective(limit)))
        {
            builder.Append(h.Count.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(h.ContentHash).Append('\n');
        }

        return builder.ToString();
    }
}

/// <summary>One row of a shell tab: a stored entry or a live command — exactly one of them.</summary>
/// <param name="Entry">A history entry kept from the tab, or <see langword="null"/> for a live command.</param>
/// <param name="Command">A live command, or <see langword="null"/> for a stored entry.</param>
/// <param name="Time">
/// The time the row sorts by (<see cref="MergedTabRow{TItem}.Time"/>): an entry's last use, or its command's last time
/// seen typed when that is newer — the card shows it; a live command's own time; <see langword="null"/> for a PowerShell
/// command (its file keeps no times).
/// </param>
public sealed record ShellTabRow(ClipEntry? Entry, ShellCommand? Command, DateTimeOffset? Time = null);

/// <summary>A hidden command: its content hash and the count it had when hidden.</summary>
/// <param name="ContentHash">The command's <see cref="ShellCommand.ContentHash"/>.</param>
/// <param name="Count">Its <see cref="ShellCommand.Count"/> at the hide; a higher count shows it again.</param>
public sealed record HiddenCommand(string ContentHash, int Count);
