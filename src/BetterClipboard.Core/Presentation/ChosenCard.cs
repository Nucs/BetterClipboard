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

    /// <summary>
    /// Whether the card leaves the panel as a file rather than as text once it goes together with others, in a paste and in a
    /// drag alike: a picture, copied files, a file opened in Everything. A text that is nothing but paths stays a text, although
    /// the Files tab lists it.
    /// </summary>
    public bool IsFile => Pick is not null || (IsStored && Entry.Kind is ClipKind.Image or ClipKind.Files);

    /// <summary>
    /// Whether the user pinned it, to keep it whatever becomes of the rest. Never true for a live card: pinning keeps that one in the
    /// history first, and the entry takes its place.
    /// </summary>
    public bool IsPinned => IsStored && Entry.IsPinned;

    /// <summary>The key that finds this card again after the list was loaded anew (<see cref="CardKey.Of"/>).</summary>
    public CardKey Key => CardKey.Of(this);
}

/// <summary>The order in which several cards are stored or used (CLAUDE.md §2.94).</summary>
public static class CardOrder
{
    /// <summary>
    /// The card used longest ago first. What is stored or used goes to the very top of its list, so in this order the cards end up
    /// among themselves as the list had them, whatever order they were chosen in; one after the other as chosen, they come out the
    /// wrong way round.
    /// </summary>
    /// <typeparam name="T">What stands for a card.</typeparam>
    /// <param name="items">The cards, in any order.</param>
    /// <param name="cardOf">The card of an item.</param>
    /// <returns>The items in that order. Of two with one time the later row comes first: its id is the smaller one.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IEnumerable<T> OldestFirst<T>(this IEnumerable<T> items, Func<T, ChosenCard> cardOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(cardOf);
        return items.OrderBy(item => cardOf(item).Entry.LastUsedUtc).ThenBy(item => cardOf(item).Entry.Id);
    }
}
