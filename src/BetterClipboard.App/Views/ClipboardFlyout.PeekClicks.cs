using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace BetterClipboard.App.Views;

/// <summary>
/// Clicks on pictures and the hover peek (CLAUDE.md §2.24, §2.94). The peek opens by itself half a second after the mouse came to
/// rest on a picture, over the whole monitor, and half a second is just when people click: a click meant for the picture must
/// reach it.
/// </summary>
/// <remarks>
/// <para>
/// <b>No peek opens where it would be in the way</b> (<see cref="CanShowPeek"/>, <see cref="CanShowTextPeek"/>): while the button is
/// down, for it would take the release from the card, and with it the click; and while cards are selected, for it would hide
/// their numbers and the neighbors to be clicked next. The eye still shows a picture in full.
/// </para>
/// <para>
/// <b>A press in the peek's first moments is the card's</b> (<see cref="PeekReaction"/>), whatever it does there: the hand was on its
/// way before the eye saw a peek. A later click on the peek closes it, and is the card's only when it chooses
/// (<see cref="CardClick.CountsThroughPeek"/>).
/// </para>
/// <para>
/// <b>Presses nobody tells of.</b> Windows gives the mouse to the peek's window as soon as that window shows, and WinUI passes a press
/// on only once the peek is drawn, a tenth of a second later on a busy PC (measured on 2026-12-25). In between no element gets the
/// press, and no event tells of it. So the looks at the mouse that follow a drag of cards (<see cref="LookAtCardDrag"/>) watch a new
/// peek for a button that is down without a press.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// How long a peek counts as new: about the time a hand takes to answer what the eye sees. A press within it was decided
    /// before; a user who clicks the peek away cannot be that quick.
    /// </summary>
    private static readonly TimeSpan PeekReaction = TimeSpan.FromMilliseconds(250);

    /// <summary>When the picture's peek opened, on the clock of <see cref="ClickKeyChanges.Now"/>.</summary>
    private long peekOpenedAt;

    /// <summary>
    /// When the mouse was last looked at for a press on the peek, on the same clock: a button found down went down after this. The
    /// looks come late on a busy thread, so the present moment says nothing about the press.
    /// </summary>
    private long peekLookedAt;

    /// <summary>
    /// Whether the last look found the button down while nobody had told of a press. The press may only be on its way, so the
    /// next look decides.
    /// </summary>
    private bool untoldPress;

    /// <summary>Whether the looks at the mouse must go on although no card is pressed or dragged.</summary>
    private bool WatchesForUntoldPress => untoldPress || WasPeekNewAt(peekLookedAt);

    /// <summary>Whether a picture's peek is open that nobody could have reacted to at a moment.</summary>
    /// <param name="moment">The moment, on the clock of <see cref="ClickKeyChanges.Now"/>.</param>
    /// <returns><see langword="false"/> also when no peek is open.</returns>
    private bool WasPeekNewAt(long moment) => peekPopup is not null && moment - peekOpenedAt < PeekReaction.TotalMicroseconds;

    /// <summary>A picture's peek has just been opened: from now on the mouse is watched for a press that WinUI loses.</summary>
    private void NotePeekOpened()
    {
        peekOpenedAt = peekLookedAt = ClickKeyChanges.Now;
        untoldPress = false;
        StartLooksAtMouse();
    }

    /// <summary>
    /// One look for a press on a new peek that no event told of. Two looks in a row must find the button down: the event of an
    /// ordinary press is there by the second, and then the press is somebody's (<see cref="cardPress"/>, or the peek is closed).
    /// </summary>
    /// <param name="down">Whether the button is down.</param>
    private void LookForUntoldPress(bool down)
    {
        bool before = untoldPress;
        untoldPress = down && peekPopup is not null && cardPress is null && cardDrag is null && (before || WasPeekNewAt(peekLookedAt));
        peekLookedAt = ClickKeyChanges.Now;
        if (before && untoldPress)
        {
            untoldPress = false;

            // As the keys are now: the press is two looks old, and the button still down.
            PressThroughPeek(KeysAt(ClickKeyChanges.Now), press: null, isNew: true);
        }
    }

    /// <summary>
    /// The button went down while a picture's peek was open. The peek closes, and the press is one on the card under it: for a drag
    /// (ClipboardFlyout.DragOut.cs), and for a click where one is meant (the class remarks).
    /// </summary>
    /// <param name="keys">The keys held at the press.</param>
    /// <param name="press">The press; <see langword="null"/> for one no event told of. No drag can begin from that one.</param>
    /// <param name="isNew">Whether the peek had only just opened.</param>
    private void PressThroughPeek(PressWithKeys keys, PointerRoutedEventArgs? press, bool isNew)
    {
        var card = hoverCard;
        var picture = hoverElement;
        HidePeek();

        // The peek covers the whole monitor: only a press where the picture lies in the list is on the card.
        if (card is not null && StillOverHoveredCard(picture) && ItemsList.ContainerFromItem(card) is SelectorItem row)
        {
            PressCard(card, row, press, keys, runsClick: isNew || CardClick.CountsThroughPeek(keys.Ctrl, keys.Shift, selecting: !cardSelection.IsEmpty));
        }
    }
}
