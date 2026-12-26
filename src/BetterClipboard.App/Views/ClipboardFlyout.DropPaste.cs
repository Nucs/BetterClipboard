using System.Diagnostics;
using BetterClipboard.App.Interop;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using Windows.UI.ViewManagement;

namespace BetterClipboard.App.Views;

/// <summary>
/// What becomes of cards once they have left the panel (CLAUDE.md §2.95): the panel gets out of their way, and where the program under them
/// takes no drop, letting go of them pastes them at the pointer.
/// </summary>
/// <remarks>
/// <para>
/// <b>A program that takes drops keeps taking them</b>, by Windows' own drag (<c>ClipboardFlyout.DragOut.cs</c>). But a file's rename box, the Run
/// box, File Explorer's address bar, the fields of many dialogs and the classic console take none, or not where the pointer is. There
/// "Paste here" stands beside the cards (<see cref="DropSign"/>), and once they are let go BetterClipboard clicks at that spot and pastes, the same
/// way as after an Enter (<c>AppController.PasteCardsAsync</c>): the clipboard then holds the cards, and the history learns of their use.
/// </para>
/// <para>
/// <b>Fields nobody can see from outside</b>, of programs that draw everything themselves, show at the end: when no program took the cards and the
/// pointer turns into Windows' text pointer where they were let go, they are pasted there as well (<see cref="DropPlaceFinder.ByPointerShape"/>).
/// </para>
/// <para>
/// <b>The panel gets out of the way</b> as soon as the cards have left it for good (<see cref="PanelAside"/>), for it opens right where the user types.
/// It is not cloaked, hidden or moved, but made see-through and let through by the mouse, which is what the owner asked to see: from
/// then on there is no way back to a group's icon. Whatever ends the drag, it is whole again, on the screen or not
/// (<see cref="ComeBack"/>); every way it is put away or summoned asks for that too.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// How long the sign stays after the button came up when the drag does not end: usually it does within hundredths of a second. Taken away sooner, the
    /// drop could still go to the program behind it; left there, it would swallow the user's next clicks.
    /// </summary>
    private static readonly TimeSpan SignStaysAfterRelease = TimeSpan.FromMilliseconds(250);

    /// <summary>What says "Paste here"; made at the first place that needs it, and kept for the next drags.</summary>
    private DropSign? dropSign;

    /// <summary>Whether the sign could not be made, which is logged once. Cards are pasted without it all the same.</summary>
    private bool dropSignFailed;

    /// <summary>The drag the panel stands aside for, or <see langword="null"/> while it stands as ever.</summary>
    private CardDragRun? asideFor;

    /// <summary>How much of the panel shows while it stands aside.</summary>
    private double asideShows;

    /// <summary>
    /// Whether the panel stands aside for cards dragged out of it: open as far as everything else is concerned, but hardly or not at all in
    /// sight, and the mouse goes through it.
    /// </summary>
    public bool IsAside => asideFor is not null;

    /// <summary>Takes the panel out of the way of the cards, a little more at every look, once they have left it for good.</summary>
    /// <param name="run">The drag.</param>
    /// <param name="at">The pointer.</param>
    /// <param name="now">The moment, on the clock of the looks.</param>
    private void StandAside(CardDragRun run, ScreenPoint at, TimeSpan now)
    {
        if (run.IsGivenUp || !presented)
        {
            return;
        }

        run.Animates ??= new UISettings().AnimationsEnabled;
        var place = AppWindow.Position;
        var size = AppWindow.Size;
        double shows = run.Aside.Look(
            PanelAside.Outside(place.X, place.Y, place.X + size.Width, place.Y + size.Height, at.X, at.Y, Scale), now, run.Animates.Value);
        if (!run.Aside.HasLeft || (IsAside && shows == asideShows))
        {
            return;
        }

        if (!IsAside)
        {
            asideFor = run;

            // Windows of their own, which would stay behind. They come again with the panel (ComeBack).
            EndUpdateTip();
            CloseKeepOpenTip();
        }

        asideShows = shows;
        WindowInterop.ShowThrough(hwnd, shows);
    }

    /// <summary>
    /// The panel is whole again, where it stood, and takes the mouse: when the drag is over and it stays on the screen, and once it is off the screen, for
    /// the next summon.
    /// </summary>
    /// <param name="run">The drag that is over. Nothing happens when the panel stands aside for another one by now, or for none.</param>
    private void ComeBack(CardDragRun? run)
    {
        if (run is null || !ReferenceEquals(asideFor, run))
        {
            return;
        }

        asideFor = null;
        WindowInterop.EndShowThrough(hwnd);
        if (focuslessInput is { } input)
        {
            input.LetsKeysPass = false;
        }

        if (presented && !closingForExit)
        {
            ScheduleUpdateTip();
            UpdateKeepOpenTip();
        }
    }

    /// <summary>
    /// The user calls a pinned panel back (<see cref="BringForward"/>) while a program still works on cards dropped into it: another use of the panel begins, so it is whole
    /// again at once, and the end of that drag no longer takes the keys from it. As after a new summon, only the history hears of the cards then.
    /// </summary>
    private void LeaveDropToProgram()
    {
        if (cardDrag is { IsHeld: false })
        {
            dropSign?.Hide();
            ComeBack(asideFor);
            cardDrag = null;
        }
    }

    /// <summary>
    /// Notes what lies under the cards while they are held, and says "Paste here" where a paste is what they need. One more of these looks, once the button is up, is
    /// taken where they were let go (<see cref="LookWhereLetGo"/>).
    /// </summary>
    /// <param name="run">The drag.</param>
    /// <param name="at">The pointer.</param>
    private void LookUnderCards(CardDragRun run, ScreenPoint at)
    {
        var finder = run.Finder ??= new DropPlaceFinder(kind => kind.Takes(run.Cards));
        var before = finder.Place;
        if (finder.Look(at, dropSign) is { } place && !ReferenceEquals(place, before) && run.IsHeld)
        {
            PutSignOver(place);
        }

        run.At = at;
        run.Under = finder.Under;
    }

    /// <summary>
    /// The button was just found up: notes what lies where the cards were let go, which decides about their end, also when the hand has gone on since.
    /// </summary>
    /// <param name="run">The drag.</param>
    /// <param name="now">
    /// Where the pointer is by now. It counts only when nobody knows better: without a trail, and when the last look at the held cards is long past
    /// (<see cref="CardDragTrack.EndedUnseen"/>).
    /// </param>
    private void LookWhereLetGo(CardDragRun run, ScreenPoint now)
    {
        if ((run.Trail?.WhereLetGo() ?? (run.Track is { EndedUnseen: true } ? now : null)) is { } at)
        {
            LookUnderCards(run, at);
        }
    }

    /// <summary>Puts "Paste here" beside the cards for as long as they are over a place. Without the sign Windows shows its "no" there.</summary>
    /// <param name="place">The place.</param>
    private void PutSignOver(DropPlace place)
    {
        if (dropSign is { Exists: false } gone)
        {
            // Closed from outside, with every window of this process.
            gone.Dispose();
            dropSign = null;
        }

        if (dropSign is null && !dropSignFailed)
        {
            try
            {
                dropSign = new DropSign(UiText.Translate("Paste here"));
            }
            catch (Exception ex)
            {
                dropSignFailed = true;
                AppLog.Warn($"\"Paste here\" cannot be shown beside dragged cards ({ex.GetType().Name} 0x{ex.HResult:X8}); they are pasted all the same.");
            }
        }

        dropSign?.Cover(place.Area);
    }

    /// <summary>
    /// The button is up and the program under the cards still works on them: what the user types from now on is meant for that program, not for the search of a panel they
    /// cannot see.
    /// </summary>
    private void LeaveKeysWhileAside()
    {
        if (IsAside && focuslessInput is { } input)
        {
            input.LetsKeysPass = true;
        }
    }

    /// <summary>The button is up and the drag goes on: takes the sign away before the user clicks into it (<see cref="SignStaysAfterRelease"/>).</summary>
    /// <param name="sinceUp">How long the button has been up.</param>
    private void TakeSignDown(TimeSpan sinceUp)
    {
        if (sinceUp > SignStaysAfterRelease)
        {
            dropSign?.Hide();
        }
    }

    /// <summary>The place cards are pasted into that no program took (<see cref="DropPlaceFinder.WaitForPlaceAsync"/>).</summary>
    /// <param name="run">The drag; it is over, and the sign is gone.</param>
    /// <returns>
    /// The place; <see langword="null"/> when there is none and the drag was in vain. Nobody waits for it any more once the panel was summoned again meanwhile: another use of it
    /// has begun.
    /// </returns>
    private async Task<DropPlace?> FindPlaceAsync(CardDragRun run) =>

        // No looks were taken for a finger or a pen, and on the panel itself nothing is pasted.
        run.Finder is { } finder && run.Under != hwnd ? await finder.WaitForPlaceAsync(run.At, () => ReferenceEquals(cardDrag, run)) : null;

    /// <summary>
    /// The cards were let go where a paste goes (<see cref="CardDragEnd.Paste"/>): pastes them there, as an Enter in the panel would at the caret. The panel
    /// goes as after every paste; pinned, it is back in its place as soon as the click is made.
    /// </summary>
    /// <param name="run">The drag, with its <see cref="CardDragRun.Place"/>.</param>
    /// <returns>A task completing when the cards are pasted, or could not be (logged).</returns>
    private async Task PasteWhereLetGoAsync(CardDragRun run)
    {
        // Over before the panel goes: what follows it is no longer part of a drag.
        cardDrag = null;
        ClearCardSelection();
        await controller.PasteCardsAsync(
            run.Cards,
            plainText: false,
            spot: new DropSpot(run.Place!, run.Place!.Aim(run.At) ?? run.At, Clicked: () => DispatcherQueue.TryEnqueueGuarded(() => ComeBack(run))));
        ComeBack(run);
        if (IsOpen)
        {
            // The mouse is where the cards went: it selects no card, and opens no peek, before it really moves.
            SuspendPointerSelection();
            LetGoIfMouseLeft();
        }
    }
}
