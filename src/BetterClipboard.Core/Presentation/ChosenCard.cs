using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One card a user chose, together with others or alone, as everything behind the panel needs it: the entry it shows and,
/// for a card that is not stored, what it was made of. It outlives its row, so a selection can hold cards the list no
/// longer shows (another tab, a search, the pages a reload drops).
/// </summary>
/// <remarks>
/// At most one of <paramref name="Pick"/>, <paramref name="Command"/> and <paramref name="Prompt"/> is set. With one of
/// them <paramref name="Entry"/> is only its presentation: its id is negative and means nothing to the store.
/// </remarks>
/// <param name="Entry">The history entry, or the presentation of a card that is not stored.</param>
/// <param name="Pick">The file or folder opened in Everything, for its live card.</param>
/// <param name="Command">The command as its shell remembers it, for its live card.</param>
/// <param name="Prompt">The archived prompt, for its live card; its full text is read when needed.</param>
public sealed record ChosenCard(ClipEntry Entry, EverythingPick? Pick = null, ShellCommand? Command = null, PromptSummary? Prompt = null)
{
    /// <summary>Whether the card is an entry of the history; otherwise its entry's id must not reach the store.</summary>
    public bool IsStored => Pick is null && Command is null && Prompt is null;

    /// <summary>The key that finds this card again after the list was loaded anew (<see cref="CardKey.Of"/>).</summary>
    public CardKey Key => CardKey.Of(this);
}
