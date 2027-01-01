namespace BetterClipboard.Core.Presentation;

/// <summary>What a key does to the cards selected in the panel (<see cref="CardSelectionKeys.ActionFor"/>).</summary>
public enum CardKeyAction
{
    /// <summary>The key is not the selection's: it keeps the meaning it has in the panel.</summary>
    NotHandled = 0,

    /// <summary>Take the key and do nothing: it repeats because it is held down, and a press acts once.</summary>
    Swallow = 1,

    /// <summary>Select the current card, or take it out.</summary>
    Toggle = 2,

    /// <summary>Put the selected cards on the clipboard, without pasting them.</summary>
    Copy = 3,

    /// <summary>Delete the selected cards, after a question when there are several.</summary>
    Delete = 4,

    /// <summary>Pin the selected cards, or unpin them when all of them are pinned.</summary>
    Pin = 5,
}

/// <summary>What a key that moves through the rows does to the selected cards on its way (<see cref="CardSelectionKeys.ForMove"/>).</summary>
public enum MoveSelection
{
    /// <summary>Nothing: only the current card changes, and the selected ones stay as they are.</summary>
    None = 0,

    /// <summary>Shift: the run from the anchor to the row the key reaches is selected (<see cref="CardSelection.SelectRun"/>).</summary>
    Run = 1,

    /// <summary>Ctrl and Shift: that run is added to what is selected.</summary>
    AddRun = 2,

    /// <summary>
    /// Ctrl+Space, a move of no rows: the card it is on is selected, or taken out (<see cref="CardSelection.Toggle"/>). A move like
    /// the others, so that "type, Down, Ctrl+Space" keeps its order when all of it waits for the search.
    /// </summary>
    Toggle = 3,
}

/// <summary>
/// Which keys belong to the cards selected in the panel (CLAUDE.md §2.94). One place for both ways a key reaches the panel, from
/// its own search box and from the hook of a panel that leaves the keyboard with the app, so that the two cannot drift apart.
/// </summary>
/// <remarks>
/// <para>
/// Not here: Enter, whose rule stands in the paste (selected cards win over the best match); and Esc, which gives the selection up
/// in its turn among the things Esc closes.
/// </para>
/// <para>
/// <b>The search box keeps its text's keys.</b> Ctrl+C is the text's while part of it is selected, and Del while it has something
/// to erase; the box has the keyboard all the time, and a user who edits what they typed must not delete cards.
/// </para>
/// </remarks>
public static class CardSelectionKeys
{
    /// <summary>The virtual key of Space (<c>VK_SPACE</c>).</summary>
    private const int Space = 0x20;

    /// <summary>The virtual key of Del (<c>VK_DELETE</c>).</summary>
    private const int Delete = 0x2E;

    /// <summary>The virtual key of the C key.</summary>
    private const int KeyC = 0x43;

    /// <summary>The virtual key of the P key.</summary>
    private const int KeyP = 0x50;

    /// <summary>Decides whether a key is the selection's, and what it does.</summary>
    /// <remarks>
    /// <para>
    /// <b>A held key acts once.</b> Copying and deleting end the selection, and the repeats that follow while the key stays down
    /// would act on the current card, which nobody selected: they are swallowed whatever is selected by then
    /// (<paramref name="repeatsTakenKey"/>).
    /// </para>
    /// <para>
    /// <b>Ctrl+Space works with nothing selected</b>: it is how the keyboard starts. While the arrow keys walk the groups column it
    /// is the groups' (<see cref="PanelNavigation.PickKey"/>), as it was before cards could be selected.
    /// </para>
    /// <para>
    /// <b>Ctrl+P is taken with any other modifier, too,</b> because the panel has always pinned the current card then: the same
    /// press must not mean the selection once and a single card the next time.
    /// </para>
    /// </remarks>
    /// <param name="virtualKey">The key's virtual key code.</param>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="altOrWin">Whether Alt or the Windows key is held: AltGr arrives as Ctrl and Alt, and types a letter.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down.</param>
    /// <param name="repeatsTakenKey">Whether it repeats a press of the same key that was the selection's; only looked at for a repeat.</param>
    /// <param name="selecting">Whether any card is selected, shown or not.</param>
    /// <param name="inGroups">Whether the arrow keys walk the groups column right now.</param>
    /// <param name="textSelected">Whether part of the search's text is selected.</param>
    /// <param name="textAfterCaret">Whether the caret of the search box stands before some of its text.</param>
    /// <returns>What to do; <see cref="CardKeyAction.NotHandled"/> leaves the key to the panel.</returns>
    public static CardKeyAction ActionFor(
        int virtualKey, bool ctrl, bool shift, bool altOrWin, bool isRepeat, bool repeatsTakenKey, bool selecting, bool inGroups, bool textSelected, bool textAfterCaret)
    {
        // First, and whatever else is true by now: the press has done its work, and the selection may be gone with it.
        if (isRepeat && repeatsTakenKey)
        {
            return CardKeyAction.Swallow;
        }

        var action = virtualKey switch
        {
            Space when ctrl && !shift && !altOrWin && !inGroups => CardKeyAction.Toggle,
            _ when !selecting => CardKeyAction.NotHandled,
            KeyC when ctrl && !shift && !altOrWin && !textSelected => CardKeyAction.Copy,
            KeyP when ctrl => CardKeyAction.Pin,

            // With Shift, Del has deleted the card whatever the search holds since the first version.
            Delete when shift || !(textSelected || textAfterCaret) => CardKeyAction.Delete,
            _ => CardKeyAction.NotHandled,
        };

        // A key that was held down before it became the selection's (Ctrl pressed after Space): nobody pressed it for this.
        return isRepeat && action != CardKeyAction.NotHandled ? CardKeyAction.Swallow : action;
    }

    /// <summary>
    /// What Up, Down, Page Up or Page Down does to the selected cards, by the keys held with it: Explorer's Shift and Ctrl+Shift.
    /// </summary>
    /// <remarks>
    /// Ctrl alone selects nothing: in Explorer it moves without selecting, which is what these keys do here without any key held.
    /// </remarks>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <returns>What the move does; <see cref="MoveSelection.None"/> without Shift.</returns>
    public static MoveSelection ForMove(bool ctrl, bool shift) =>
        !shift ? MoveSelection.None : ctrl ? MoveSelection.AddRun : MoveSelection.Run;
}
