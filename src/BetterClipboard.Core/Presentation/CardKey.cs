using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What makes a card the same card after the list was loaded again: a stored entry's id, or for a card that is not stored
/// (a file opened in Everything, a shell's command, an agent's prompt) where it comes from together with its content.
/// Anything that remembers cards for longer than one load, the selected cards above all, keeps this instead of
/// <c>ClipItemViewModel.Id</c>.
/// </summary>
/// <remarks>
/// <para>
/// Footgun avoided: a card that is not stored has a negative id that the next load deals out anew, so an id remembered
/// across a load may name another card.
/// </para>
/// <para>
/// Keeping such a card (a pin, a group, a paste) stores it, and the tab then shows the stored entry in its place: that is
/// another key. A selection made before still pastes the same content, because it holds the card itself beside the key.
/// </para>
/// </remarks>
/// <param name="EntryId">The stored entry's id; 0 for a card that is not stored.</param>
/// <param name="Live">Where a card that is not stored comes from and its content hash; <see langword="null"/> for a stored entry.</param>
public readonly record struct CardKey(long EntryId, string? Live)
{
    /// <summary>The key of a chosen card.</summary>
    /// <remarks>
    /// The source is part of the key: the same command typed into PowerShell and into Command Prompt is a card in each
    /// tab, and choosing one must not mark the other.
    /// </remarks>
    /// <param name="card">The card.</param>
    /// <returns>Its key, the same for every load of the list that shows it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="card"/> is <see langword="null"/>.</exception>
    public static CardKey Of(ChosenCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card switch
        {
            // The entry of a live card carries the content hash its stored copy would have (made once when the card is
            // built), so nothing is hashed here: this runs for every row a list shows.
            { Pick: not null } => new CardKey(0, "everything:" + card.Entry.ContentHash),
            { Command: { } command } => new CardKey(0, (command.Shell == ShellKind.Cmd ? "cmd:" : "powershell:") + command.ContentHash),
            { Prompt: { } prompt } => new CardKey(0, (prompt.Agent == PromptAgent.Codex ? "codex:" : "claude:") + prompt.TextHash),
            _ => new CardKey(card.Entry.Id, null),
        };
    }
}
