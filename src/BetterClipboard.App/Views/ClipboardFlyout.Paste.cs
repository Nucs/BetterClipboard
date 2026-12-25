using BetterClipboard.App.ViewModels;

namespace BetterClipboard.App.Views;

/// <summary>
/// The panel's part in an instant paste (CLAUDE.md §2.52): the selected card's formats are read while the user looks at it,
/// so Enter finds them in memory (<c>AppController.PrefetchFormats</c>). The paste itself, and why its steps come in their
/// order, is <c>AppController.Paste.cs</c>; the panel's put-away around it is <see cref="PutAwayForPaste"/> and
/// <see cref="FinishPuttingAway"/>.
/// </summary>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// How long what a paste had to say stays in the bar at least: the pasted cards move to the top meanwhile, and the list's
    /// count that follows would end the message before anybody has read it.
    /// </summary>
    private static readonly TimeSpan PasteMessageTime = TimeSpan.FromSeconds(6);

    /// <summary>What a paste said in the bar, and until when it stays there (<see cref="Environment.TickCount64"/>); <see langword="null"/> for nothing.</summary>
    private (string Message, long Until)? pasteMessage;

    /// <summary>
    /// Reads ahead whenever the selection moves (the arrow keys, the mouse over a row, a load arming its card), and keeps the
    /// message of a paste in the bar for its time.
    /// </summary>
    private void InitializePaste()
    {
        ItemsList.SelectionChanged += (_, _) => PrefetchSelected();
        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                // The user went on to another list, whose own words count now.
                case nameof(FlyoutViewModel.Filter) or nameof(FlyoutViewModel.SearchText) or nameof(FlyoutViewModel.GroupSelection):
                    pasteMessage = null;
                    break;

                case nameof(FlyoutViewModel.StatusText) when pasteMessage is { } said && ViewModel.StatusText != said.Message:
                    // The list's count gives way. Another message does not (ShowInBar notes it before it shows), nor do cards
                    // selected since, whose bar stands there now (ClipboardFlyout.SelectionBar.cs).
                    if (ViewModel.StatusText != barMessage && cardSelection.IsEmpty && Environment.TickCount64 < said.Until)
                    {
                        ShowInBar(said.Message);
                    }
                    else
                    {
                        pasteMessage = null;
                    }

                    break;
            }
        };
    }

    /// <summary>
    /// Says in the panel's bar what became of a paste (CLAUDE.md §2.94), for a panel that stayed on screen or is there again.
    /// </summary>
    /// <param name="message">One sentence, in the interface language.</param>
    /// <returns><see langword="false"/> when the panel is not on screen: nothing was said.</returns>
    internal bool TellInBar(string message)
    {
        if (!IsOpen)
        {
            return false;
        }

        pasteMessage = (message, Environment.TickCount64 + (long)PasteMessageTime.TotalMilliseconds);
        ShowInBar(message);
        return true;
    }

    /// <summary>
    /// Starts reading the selected card's formats, while the panel is on screen and the card is a stored entry. A card of
    /// something not stored (an Everything pick, a shell command, an archived prompt) has nothing in the store to read.
    /// </summary>
    /// <remarks>
    /// Not while the panel is hidden: the view reset after every use arms a card there too, and reading it then would hold
    /// its formats in memory for as long as the panel stays hidden. A summon reads its armed card once it is on screen
    /// (<see cref="ShowAt"/>).
    /// </remarks>
    private void PrefetchSelected()
    {
        if (IsOpen && Selected is { Pick: null, Command: null, Prompt: null } card)
        {
            controller.PrefetchFormats(card.Entry);
        }
    }
}
