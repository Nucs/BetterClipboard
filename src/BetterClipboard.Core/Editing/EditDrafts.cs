using System.Globalization;
using System.Text;
using System.Text.Json;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Editing;

/// <summary>
/// An edit the user left unsaved (CLAUDE.md §2.71, the owner's "Keep the draft"): the editor closed with changes — Esc,
/// a click outside it, the panel put away when the user went to another window — and Edit on the same card brings the
/// text back.
/// </summary>
/// <param name="Key">The card it belongs to (<see cref="EditDrafts.EntryKey"/> and its siblings).</param>
/// <param name="Text">The unsaved text, as the editor had it.</param>
/// <param name="BaseHash">
/// The content hash of the text the edit started from: when the card holds another text by the time the draft comes back
/// (Notepad++ updated its tab meanwhile), the editor says so and lets the user reload or keep editing (the owner: "a change
/// from outside is ignored while editing, when change detected prompt user to decide").
/// </param>
/// <param name="SavedUtc">When the draft was left; the newest drafts are kept first.</param>
/// <param name="Caret">
/// Where the caret was in <paramref name="Text"/> when the draft was left (the selection's start), so typing goes on there
/// when it comes back; <see langword="null"/> when not known (a draft kept without it), and the caret then goes to the
/// text's end. Without it the editor put the caret at the start, and the first key typed into a brought-back draft landed
/// before its text (seen in the QA). A value past the text is clamped when the draft is shown.
/// </param>
public sealed record EditDraft(string Key, string Text, string BaseHash, DateTimeOffset SavedUtc, int? Caret = null);

/// <summary>
/// The drafts' keys and how they are kept in the encrypted store (state <see cref="StateName"/>), so neither a restart nor
/// the silent restart after Settings (CLAUDE.md §2.46) loses an unsaved edit.
/// </summary>
/// <remarks>
/// <para>
/// <b>Keys</b> name a card across loads of the panel: a stored card by its entry id (<c>e:42</c>), an archived prompt by
/// its agent and text hash, a shell command by its shell and content hash, an Everything pick by its file list's hash.
/// Those cards are rebuilt with new synthetic ids at every load, so their ids cannot be keys.
/// </para>
/// <para>
/// <b>Format</b>: <c>{"v":1,"drafts":[{"key":…,"text":…,"base":…,"saved":ticks,"caret":n}, …]}</c>, newest first, at
/// most <see cref="MaxDrafts"/>; <c>caret</c> only when known. Read leniently: a value that is not this JSON reads as no
/// drafts (it is rewritten at the next change), an item without a key or a text is skipped, and a missing or negative
/// caret reads as not known. Written with <see cref="Utf8JsonWriter"/>, no reflection.
/// </para>
/// </remarks>
public static class EditDrafts
{
    /// <summary>The store's state name for the drafts (<c>state.edit.drafts</c>).</summary>
    public const string StateName = "edit.drafts";

    /// <summary>
    /// The most drafts kept. A user leaving fifty edits unsaved at once is unlikely; past it the oldest goes (and is
    /// logged), so the state value stays bounded however many are left.
    /// </summary>
    public const int MaxDrafts = 50;

    /// <summary>The draft key of a stored card.</summary>
    /// <param name="entryId">The entry id.</param>
    /// <returns>The key, <c>e:</c> and the id.</returns>
    public static string EntryKey(long entryId) => "e:" + entryId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The draft key of an archived prompt's card (the Claude and Codex tabs).</summary>
    /// <param name="agent">The agent the prompt was sent to.</param>
    /// <param name="textHash">The prompt's text hash in the archive.</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException"><paramref name="textHash"/> is blank.</exception>
    public static string PromptKey(PromptAgent agent, string textHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(textHash);
        return "p:" + ((int)agent).ToString(CultureInfo.InvariantCulture) + ":" + textHash;
    }

    /// <summary>The draft key of a live shell command's card (the Pwsh and Cmd tabs).</summary>
    /// <param name="shell">The shell.</param>
    /// <param name="contentHash">The command's content hash.</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException"><paramref name="contentHash"/> is blank.</exception>
    public static string CommandKey(ShellKind shell, string contentHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        return "s:" + ((int)shell).ToString(CultureInfo.InvariantCulture) + ":" + contentHash;
    }

    /// <summary>The draft key of an Everything pick's card.</summary>
    /// <param name="filesHash">The pick's file list hash (<see cref="Everything.EverythingPick.FilesHash"/>).</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException"><paramref name="filesHash"/> is blank.</exception>
    public static string PickKey(string filesHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filesHash);
        return "f:" + filesHash;
    }

    /// <summary>The entry id a stored card's key names.</summary>
    /// <param name="key">A draft key.</param>
    /// <param name="entryId">The id, when the key is a stored card's.</param>
    /// <returns><see langword="true"/> for a stored card's key.</returns>
    public static bool TryGetEntryId(string? key, out long entryId)
    {
        entryId = 0;
        return key is not null && key.StartsWith("e:", StringComparison.Ordinal)
            && long.TryParse(key.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out entryId) && entryId > 0;
    }

    /// <summary>Writes drafts as the state value: newest first, each key once, at most <see cref="MaxDrafts"/>.</summary>
    /// <param name="drafts">The drafts, in any order (a key given twice keeps its newest draft).</param>
    /// <returns>The JSON text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="drafts"/> is <see langword="null"/>.</exception>
    public static string Format(IEnumerable<EditDraft> drafts)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteStartArray("drafts");
            foreach (var draft in Newest(drafts))
            {
                writer.WriteStartObject();
                writer.WriteString("key", draft.Key);
                writer.WriteString("text", draft.Text);
                writer.WriteString("base", draft.BaseHash);
                writer.WriteNumber("saved", draft.SavedUtc.UtcTicks);
                if (draft.Caret is int caret and >= 0)
                {
                    writer.WriteNumber("caret", caret);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// Reads the state value back: newest first, each key once. A value that is not the drafts' JSON reads as none; an item
    /// without a key or text is skipped; a missing base hash reads as empty (the draft then always asks whether to reload);
    /// a missing or unreadable time reads as the oldest; a missing, negative or unreadable caret reads as not known.
    /// </summary>
    /// <param name="value">The stored value, or <see langword="null"/>.</param>
    /// <returns>The drafts, at most <see cref="MaxDrafts"/>.</returns>
    public static IReadOnlyList<EditDraft> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var drafts = new List<EditDraft>();
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("drafts", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    StringOf(item, "key") is not { Length: > 0 } key || StringOf(item, "text") is not { } text)
                {
                    continue;
                }

                long ticks = item.TryGetProperty("saved", out var saved) && saved.ValueKind == JsonValueKind.Number &&
                             saved.TryGetInt64(out var read) && read >= DateTimeOffset.MinValue.UtcTicks && read <= DateTimeOffset.MaxValue.UtcTicks
                    ? read
                    : DateTimeOffset.MinValue.UtcTicks;

                // A caret that is not a whole number of zero or more reads as not known (the text's end), never as an error.
                int? caret = item.TryGetProperty("caret", out var at) && at.ValueKind == JsonValueKind.Number &&
                             at.TryGetInt32(out var position) && position >= 0
                    ? position
                    : null;
                drafts.Add(new EditDraft(key, text, StringOf(item, "base") ?? string.Empty, new DateTimeOffset(ticks, TimeSpan.Zero), caret));
            }
        }
        catch (JsonException)
        {
            // Not the drafts' JSON (a hand edit, a damaged value): no drafts; the next change writes a good value.
            return [];
        }

        return Newest(drafts).ToList();
    }

    /// <summary>The drafts newest first, each key once (its newest), at most <see cref="MaxDrafts"/>.</summary>
    /// <param name="drafts">The drafts.</param>
    /// <returns>The kept drafts.</returns>
    private static IEnumerable<EditDraft> Newest(IEnumerable<EditDraft> drafts) =>
        drafts.OrderByDescending(d => d.SavedUtc)
              .DistinctBy(d => d.Key, StringComparer.Ordinal)
              .Take(MaxDrafts);

    /// <summary>A string member of a JSON object, or <see langword="null"/> when missing or not a string.</summary>
    /// <param name="item">The object.</param>
    /// <param name="name">The member's name.</param>
    /// <returns>Its value.</returns>
    private static string? StringOf(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
