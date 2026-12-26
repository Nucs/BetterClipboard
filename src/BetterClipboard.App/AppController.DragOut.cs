using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Input;

namespace BetterClipboard.App;

/// <content>What dragging cards out of the panel needs of the controller (CLAUDE.md §2.94; Views/ClipboardFlyout.DragOut.cs).</content>
public sealed partial class AppController
{
    /// <summary>
    /// Cards were let go over another program: the history learns that they were used, once and as after a paste, and the user,
    /// like the log, how many of them had nothing left to give. Call it on the UI thread when the panel is through with the drop: it
    /// may write to the store.
    /// </summary>
    /// <param name="content">What the drag offered.</param>
    /// <param name="taken">
    /// Whether the program took something. When it did not, no card was used, and only the reason is of interest: nothing was
    /// left of any of them.
    /// </param>
    /// <returns>A task completing when stored; failures are logged, never thrown (fire-and-forget safe).</returns>
    internal async Task NoteCardsDroppedAsync(CardDragContent content, bool taken)
    {
        try
        {
            if (!taken && !content.WasRead)
            {
                // A window that takes no drops, or not these: reading the cards now would write files for nobody.
                return;
            }

            var contents = await content.ReadAsync();
            if (contents.Missing > 0 && (taken || contents.Missing == contents.Cards.Count))
            {
                AppLog.Info($"{contents.Missing} of {contents.Cards.Count} dragged card(s) had nothing left to give.");
                TellAboutCards(contents.Missing);
            }

            if (taken)
            {
                await NoteCardsUsedAsync(contents);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Recording a drop failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// The user brought another window to the front with cards in hand (a rest on its taskbar button) and then gave the drag up:
    /// the panel goes on where it stands, over that window, which its next paste goes into, as if the shortcut had been pressed
    /// there.
    /// </summary>
    /// <param name="context">Where the user is now.</param>
    internal void KeepPanelOver(ForegroundContext context)
    {
        if (!ClosingDown && flyout is { IsOpen: true } panel)
        {
            BringPinnedForward(panel, context);
        }
    }
}
