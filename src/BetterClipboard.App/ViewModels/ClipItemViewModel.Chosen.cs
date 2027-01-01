using BetterClipboard.Core.Presentation;

namespace BetterClipboard.App.ViewModels;

/// <content>The card as everything behind the panel takes it when it is chosen, alone or among others (CLAUDE.md §2.94).</content>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// The card without its view: what a paste, a copy or a drag of several cards takes. Made anew at every call, with the
    /// entry as it is now.
    /// </summary>
    public ChosenCard Chosen => new(Entry, Pick, Command, Prompt);

    /// <summary>
    /// The key that finds this card again after the list was loaded anew; unlike <see cref="Id"/> also for a card that is
    /// not stored.
    /// </summary>
    public CardKey Key => Chosen.Key;
}
