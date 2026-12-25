namespace BetterClipboard.Core.Presentation;

/// <summary>What a click on a card does (<see cref="CardClick.ActionFor"/>).</summary>
public enum CardClickAction
{
    /// <summary>Paste the card, what a click is for while nothing is selected.</summary>
    Paste = 0,

    /// <summary>Paste the card as plain text.</summary>
    PasteAsText = 1,

    /// <summary>Select the card, or take it out (<see cref="CardSelection.Toggle"/>).</summary>
    Toggle = 2,

    /// <summary>Select the run from the anchor to the card (<see cref="CardSelection.SelectRun"/>).</summary>
    SelectRun = 3,

    /// <summary>Add that run to the cards that are selected.</summary>
    AddRun = 4,
}

/// <summary>
/// What a click on a card of the panel does, by the keys held and by whether cards are selected (CLAUDE.md §2.94): Explorer's
/// selection keys, on a list where a plain click has pasted since the first version.
/// </summary>
public static class CardClick
{
    /// <summary>Decides what a click on a card does.</summary>
    /// <remarks>
    /// <para>
    /// <b>While cards are selected no click pastes</b>, whatever is held: a click that missed the Ctrl key would paste one card,
    /// put the panel away and lose the selection. The cards are pasted with Enter, the bar's button or their menu.
    /// </para>
    /// <para>
    /// <b>Shift+click with nothing selected</b> stays what it has been for a text, a paste as plain text. A picture has no plain
    /// text, so there it starts a selection, as in every picture gallery.
    /// </para>
    /// </remarks>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="selecting">Whether any card is selected, shown or not.</param>
    /// <param name="isPicture">Whether the clicked card is a picture.</param>
    /// <returns>What to do with the card.</returns>
    public static CardClickAction ActionFor(bool ctrl, bool shift, bool selecting, bool isPicture) => (ctrl, shift) switch
    {
        (true, true) => CardClickAction.AddRun,
        (true, false) => CardClickAction.Toggle,
        (false, true) when selecting => CardClickAction.SelectRun,
        (false, true) => isPicture ? CardClickAction.Toggle : CardClickAction.PasteAsText,
        _ => selecting ? CardClickAction.Toggle : CardClickAction.Paste,
    };

    /// <summary>
    /// Whether a click on the open peek of a picture counts for the card under it; otherwise it only closes the peek.
    /// </summary>
    /// <remarks>
    /// The peek opens by itself over the very picture the mouse rests on. Who chooses pictures looks first and then clicks what
    /// they see: a click that only closed the peek was lost, and the picture missing in the paste. A plain click with nothing
    /// selected would paste, though, and many click a peek only to be rid of it.
    /// </remarks>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="selecting">Whether any card is selected, shown or not.</param>
    /// <returns><see langword="true"/> when <see cref="ActionFor"/> says what it does.</returns>
    public static bool CountsThroughPeek(bool ctrl, bool shift, bool selecting) => ctrl || shift || selecting;
}
