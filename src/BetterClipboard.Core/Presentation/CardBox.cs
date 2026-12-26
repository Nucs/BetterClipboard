using System.Globalization;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The box beside every card while cards are selected (CLAUDE.md §2.94): where it stands, and how the card's number is written in
/// it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Left of the card, in room that comes and goes with the selection</b> (the owner's pick among four places, 2026-12-26, after a
/// frame round every selected card had been too loud). The first selected card makes all cards step aside by <see cref="Step"/>,
/// and the last one that is let go brings them back: who never selects sees nothing of it. What Settings lets a card show, and
/// where, makes no difference to a box that is not on the card.
/// </para>
/// <para>
/// All lengths are device-independent pixels. Two places in the app share them: the list gives its rows the room
/// (<c>ClipboardFlyout.SelectionBoxes.cs</c>), and <c>CardBoxes</c> draws into it.
/// </para>
/// </remarks>
public static class CardBox
{
    /// <summary>
    /// How wide and how high a box is. Windows' own check box has 20: beside cards that stand this close together it would look like
    /// a form to fill in.
    /// </summary>
    public const double Size = 18;

    /// <summary>How far the cards step aside for the boxes, and how much narrower they are for as long as boxes show.</summary>
    public const double Step = 20;

    /// <summary>
    /// What belongs to a card's box: everything left of the card, from the list's edge on. A click anywhere in it is one on the box,
    /// so nobody has to aim at 18 pixels. Wider than <see cref="Step"/> by what is free there without boxes.
    /// </summary>
    public const double Room = 28;

    /// <summary>
    /// How far a box stands from the list's edge. With the panel's own margin beside the list it has as much air on that side as
    /// towards its card.
    /// </summary>
    public const double Inset = 1;

    /// <summary>
    /// The lowest a box begins, from the top of its card: in the middle of the highest card with a picture, which has a title and a line
    /// of words on either side of it.
    /// </summary>
    private const double LowestTop = 97;

    /// <summary>Where a box begins, from the top of its card.</summary>
    /// <param name="cardHeight">The card's height.</param>
    /// <returns>
    /// In the middle of the card, but never lower than on a card with a picture: one of forty lines is higher than the whole list,
    /// and its box would be out of view while its words are in it.
    /// </returns>
    public static double TopIn(double cardHeight) => Math.Clamp((cardHeight - Size) / 2, 0, LowestTop);

    /// <summary>A card's number, as its box shows it.</summary>
    /// <param name="number">The card's place among the selected cards, from 1.</param>
    /// <returns>Plain digits: a separator for thousands would only take room.</returns>
    public static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// How large the digits are. From three on they make the box wider than high, and it grows towards its card: smaller ones keep it off
    /// the card, up to the ninety-nine thousandth.
    /// </summary>
    /// <param name="number">The card's place among the selected cards.</param>
    /// <returns>The font size.</returns>
    public static double FontSizeFor(int number) => number < 100 ? 11 : number < 10_000 ? 9 : 7.5;

    /// <summary>
    /// What holds the smaller digits in the middle of the box: a font that small stands a pixel low in its line, 7 above and 5 below at
    /// 100 %. Half of this room is the way they go up.
    /// </summary>
    /// <param name="number">The card's place among the selected cards.</param>
    /// <returns>The room below the digits; none for those of the usual size, which stand in the middle.</returns>
    public static double RoomBelow(int number) => number < 100 ? 0 : 2;
}
