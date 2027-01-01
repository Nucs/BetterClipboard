using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>Which keys belong to the cards selected in the panel (<see cref="CardSelectionKeys"/>, CLAUDE.md §2.94).</summary>
public sealed class CardSelectionKeysTests
{
    /// <summary>The virtual keys under test.</summary>
    private const int Space = 0x20, Delete = 0x2E, C = 0x43, P = 0x50;

    /// <summary>
    /// A press with cards selected and an empty search: the key, the modifiers held (c, s, a for Ctrl, Shift, Alt or Windows), and
    /// what it does.
    /// </summary>
    public static TheoryData<int, string, CardKeyAction> WhileSelecting => new()
    {
        { Space, "c", CardKeyAction.Toggle },
        { C, "c", CardKeyAction.Copy },
        { P, "c", CardKeyAction.Pin },
        { Delete, "", CardKeyAction.Delete },
        { Delete, "s", CardKeyAction.Delete },
        { Delete, "c", CardKeyAction.Delete },

        // Typed, or another program's: a space, the letters, AltGr (Ctrl and Alt), the toggles of the search box (Alt+C).
        { Space, "", CardKeyAction.NotHandled },
        { Space, "s", CardKeyAction.NotHandled },
        { Space, "cs", CardKeyAction.NotHandled },
        { Space, "ca", CardKeyAction.NotHandled },
        { C, "", CardKeyAction.NotHandled },
        { C, "a", CardKeyAction.NotHandled },
        { C, "ca", CardKeyAction.NotHandled },
        { C, "cs", CardKeyAction.NotHandled },
        { P, "", CardKeyAction.NotHandled },

        // The panel pins with Ctrl+P whatever else is held: the selection must follow it, or one press would pin a single card.
        { P, "cs", CardKeyAction.Pin },
        { P, "ca", CardKeyAction.Pin },

        // Keys of one card, and Enter and Esc, whose turns are decided elsewhere.
        { 0x71, "", CardKeyAction.NotHandled },
        { 0x72, "", CardKeyAction.NotHandled },
        { 0x54, "c", CardKeyAction.NotHandled },
        { 0x31, "c", CardKeyAction.NotHandled },
        { 0x0D, "", CardKeyAction.NotHandled },
        { 0x1B, "", CardKeyAction.NotHandled },
    };

    /// <summary>The keys while cards are selected.</summary>
    /// <param name="key">The virtual key.</param>
    /// <param name="modifiers">The modifiers held: c, s, a.</param>
    /// <param name="expected">What it does.</param>
    [Theory]
    [MemberData(nameof(WhileSelecting))]
    public void Selecting_KeysActOnTheSelection(int key, string modifiers, CardKeyAction expected) =>
        Assert.Equal(expected, Press(key, modifiers, selecting: true));

    /// <summary>
    /// With nothing selected every key keeps the meaning it always had, but for Ctrl+Space, which starts a selection: the proof
    /// that using one card is unchanged.
    /// </summary>
    [Fact]
    public void NothingSelected_OnlyCtrlSpaceIsTaken()
    {
        for (int key = 0; key < 256; key++)
        {
            foreach (string modifiers in new[] { "", "c", "s", "a", "cs", "ca", "sa", "csa" })
            {
                var expected = key == Space && modifiers == "c" ? CardKeyAction.Toggle : CardKeyAction.NotHandled;
                Assert.Equal(expected, Press(key, modifiers, selecting: false));
            }
        }
    }

    /// <summary>While the arrow keys walk the groups column, Ctrl+Space picks a group, as before; the other keys act on the cards.</summary>
    [Fact]
    public void WalkingTheGroups_SpaceIsTheirs()
    {
        Assert.Equal(CardKeyAction.NotHandled, Press(Space, "c", selecting: true, inGroups: true));
        Assert.Equal(CardKeyAction.NotHandled, Press(Space, "c", selecting: false, inGroups: true));
        Assert.Equal(CardKeyAction.Delete, Press(Delete, "", selecting: true, inGroups: true));
        Assert.Equal(CardKeyAction.Copy, Press(C, "c", selecting: true, inGroups: true));
    }

    /// <summary>Text of the search box that is selected, or that Del would erase, keeps Ctrl+C and Del; Shift+Del always deletes cards.</summary>
    [Fact]
    public void TextOfTheSearch_KeepsItsKeys()
    {
        Assert.Equal(CardKeyAction.NotHandled, Press(C, "c", selecting: true, textSelected: true));
        Assert.Equal(CardKeyAction.NotHandled, Press(Delete, "", selecting: true, textSelected: true));
        Assert.Equal(CardKeyAction.NotHandled, Press(Delete, "", selecting: true, textAfterCaret: true));
        Assert.Equal(CardKeyAction.Delete, Press(Delete, "s", selecting: true, textSelected: true, textAfterCaret: true));

        // The caret inside the text takes nothing from Ctrl+C, and neither state anything from the other keys.
        Assert.Equal(CardKeyAction.Copy, Press(C, "c", selecting: true, textAfterCaret: true));
        Assert.Equal(CardKeyAction.Pin, Press(P, "c", selecting: true, textSelected: true, textAfterCaret: true));
        Assert.Equal(CardKeyAction.Toggle, Press(Space, "c", selecting: true, textSelected: true, textAfterCaret: true));
    }

    /// <summary>
    /// A held key acts once. Its repeats are swallowed also when the first press ended the selection: Del held down would go on to
    /// delete the current card, and Ctrl+P would unpin what it has just pinned.
    /// </summary>
    /// <param name="key">The virtual key.</param>
    /// <param name="modifiers">The modifiers held.</param>
    [Theory]
    [InlineData(Space, "c")]
    [InlineData(C, "c")]
    [InlineData(P, "c")]
    [InlineData(Delete, "")]
    public void HeldKey_ActsOnce(int key, string modifiers)
    {
        Assert.Equal(CardKeyAction.Swallow, Press(key, modifiers, selecting: true, isRepeat: true, repeatsTakenKey: true));
        Assert.Equal(CardKeyAction.Swallow, Press(key, modifiers, selecting: false, isRepeat: true, repeatsTakenKey: true));

        // Held before it became the selection's: it does nothing either.
        Assert.Equal(CardKeyAction.Swallow, Press(key, modifiers, selecting: true, isRepeat: true));

        // A new press is a new press, whatever the last one was.
        Assert.NotEqual(CardKeyAction.Swallow, Press(key, modifiers, selecting: true, repeatsTakenKey: true));
    }

    /// <summary>A key held down with nothing selected goes on as it always did: Del deletes one card after the other.</summary>
    [Fact]
    public void HeldKey_WithNothingSelected_IsLeftAlone()
    {
        Assert.Equal(CardKeyAction.NotHandled, Press(Delete, "", selecting: false, isRepeat: true));
        Assert.Equal(CardKeyAction.NotHandled, Press(P, "c", selecting: false, isRepeat: true));
    }

    /// <summary>Up, Down and the page keys select with Shift, add with Ctrl and Shift, and only move otherwise.</summary>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="expected">What the move does.</param>
    [Theory]
    [InlineData(false, false, MoveSelection.None)]
    [InlineData(true, false, MoveSelection.None)]
    [InlineData(false, true, MoveSelection.Run)]
    [InlineData(true, true, MoveSelection.AddRun)]
    public void Moves_SelectWithShift(bool ctrl, bool shift, MoveSelection expected) => Assert.Equal(expected, CardSelectionKeys.ForMove(ctrl, shift));

    /// <summary>Asks for one key-down.</summary>
    /// <param name="key">The virtual key.</param>
    /// <param name="modifiers">The modifiers held: c for Ctrl, s for Shift, a for Alt or Windows.</param>
    /// <param name="selecting">Whether cards are selected.</param>
    /// <param name="inGroups">Whether the arrow keys walk the groups column.</param>
    /// <param name="textSelected">Whether text of the search is selected.</param>
    /// <param name="textAfterCaret">Whether the caret stands before some of it.</param>
    /// <param name="isRepeat">Whether the key repeats.</param>
    /// <param name="repeatsTakenKey">Whether its press was the selection's.</param>
    /// <returns>What it does.</returns>
    private static CardKeyAction Press(
        int key, string modifiers, bool selecting, bool inGroups = false, bool textSelected = false, bool textAfterCaret = false, bool isRepeat = false, bool repeatsTakenKey = false) =>
        CardSelectionKeys.ActionFor(
            key, modifiers.Contains('c'), modifiers.Contains('s'), modifiers.Contains('a'), isRepeat, repeatsTakenKey, selecting, inGroups, textSelected, textAfterCaret);
}
