using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.App;

/// <content>Pasting, copying and handing out several cards at once (CLAUDE.md §2.94).</content>
public sealed partial class AppController
{
    /// <summary>
    /// Pastes several cards into the window the user came from, in the order given, or only puts them on the clipboard.
    /// </summary>
    /// <param name="cards">The cards, in paste order; a single one pastes exactly as it does alone.</param>
    /// <param name="plainText">Everything as text: files and pictures as their paths, one per line.</param>
    /// <param name="paste">Inject Ctrl+V into the target (otherwise only copy).</param>
    /// <param name="timeline">The paste's timeline, started at the key that asked for it; <see langword="null"/> starts one now.</param>
    /// <returns>A task completing when done; failures are logged, never thrown (fire-and-forget safe).</returns>
    internal async Task PasteCardsAsync(IReadOnlyList<ChosenCard> cards, bool plainText, bool paste = true, PasteTimeline? timeline = null)
    {
        timeline ??= PasteTimeline.StartNow();
        try
        {
            var contents = await ReadCardsAsync(cards);
            timeline.Mark("formats");
            string text = string.Join("\r\n", contents.Cards.Where(card => card.Text is not null).Select(card => card.Text));
            IReadOnlyList<ClipFormatData> formats = contents.Files.Count > 0
                ? ReplayFormats.ForFiles(contents.Files, plainText)
                : [new ClipFormatData(ClipFormatNames.UnicodeText, UnicodeTextCodec.Encode(text))];
            await DeliverAsync(formats, paste, timeline);

            // After the paste (AppController.Paste.cs): nothing but the paste between the key and the Ctrl+V.
            _ = NoteCardsUsedAsync(contents);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Pasting {cards.Count} cards failed.", ex);
            flyout?.Dismiss(restoreFocus: true);
        }
    }

    /// <summary>
    /// What the history learns from a use of several cards (a paste, a copy, a drop into another program): stored cards move to
    /// the top while *Move pasted items to the top* is on, live ones are recorded like a copy, as after a paste of one card.
    /// Call it once the use is over: it writes to the store.
    /// </summary>
    /// <param name="contents">What was pasted or dropped; cards without content were not used and change nothing.</param>
    /// <returns>A task completing when stored; failures are logged, never thrown (fire-and-forget safe).</returns>
    internal async Task NoteCardsUsedAsync(CardContents contents)
    {
        try
        {
            // The card used longest ago first: every use goes to the very top, so the cards end up in the order the list had
            // them in, whatever order they were chosen in.
            foreach (var content in contents.Cards.Where(card => card.HasContent).OrderBy(card => card.Card.Entry.LastUsedUtc))
            {
                if (content.Card.Pick is not null)
                {
                    await StorePickAsync(ReplayFormats.ForFiles(content.Files, plainTextOnly: false), pin: false);
                }
                else if (content.Card.Command is { } command)
                {
                    await StoreCommandAsync(command, pin: false);
                }
                else if (content.Card.Prompt is { } prompt)
                {
                    await StorePromptAsync(prompt.Agent, content.Text!, pin: false);
                }
                else if (Settings.Current.MoveToTopOnPaste)
                {
                    await History.MarkUsedAsync(content.Card.Entry.Id);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Recording the use of several cards failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// Reads what the cards are made of, writing a file for every picture that has none of its own: call it only once they
    /// are really wanted (a paste, a drop), never while the user is still choosing.
    /// </summary>
    /// <param name="cards">The cards, in order.</param>
    /// <returns>One content per card, in the same order; a card that cannot be read has none, and the others still come.</returns>
    internal async Task<CardContents> ReadCardsAsync(IReadOnlyList<ChosenCard> cards)
    {
        var contents = new List<CardContent>(cards.Count);
        foreach (var card in cards)
        {
            try
            {
                contents.Add(await ReadCardAsync(card));
            }
            catch (Exception ex)
            {
                // Content-free: one unreadable card must not keep the others from the paste.
                AppLog.Warn($"Reading a chosen card failed ({ex.GetType().Name}); the other cards go without it.");
                contents.Add(new CardContent(card, [], null));
            }
        }

        return new CardContents(contents);
    }

    /// <summary>Reads what one card is made of (see <see cref="ReadCardsAsync"/>).</summary>
    /// <param name="card">The card.</param>
    /// <returns>Its files or its text; neither when it has nothing left.</returns>
    /// <exception cref="Exception">The store could not be read (what <c>ClipHistoryService.GetFormatsAsync</c> throws).</exception>
    private async Task<CardContent> ReadCardAsync(ChosenCard card)
    {
        if (card.Pick is { } pick)
        {
            return new CardContent(card, [pick.FullPath], null);
        }

        if (card.Command is { } command)
        {
            return new CardContent(card, [], command.ClipboardText);
        }

        if (card.Prompt is { } prompt)
        {
            return new CardContent(card, [], await LoadPromptTextAsync(prompt));
        }

        if (card.Entry.Kind == ClipKind.Image)
        {
            // The picture's own file while it is there: the name the user knows, and nothing written.
            string? path = card.Entry.File is { } file && FileOnDisk.Check(file.Path) != FilePresence.Missing
                ? file.Path
                : (await SaveImageToTempAsync(card.Entry)).Path;
            return new CardContent(card, path is null ? [] : [path], null);
        }

        var formats = await History.GetFormatsAsync(card.Entry.Id);
        if (card.Entry.Kind == ClipKind.Files && formats.FirstOrDefault(f => f.Name == ClipFormatNames.HDrop) is { } drop)
        {
            return new CardContent(card, [.. DropFilesCodec.Decode(drop.Data).Where(path => FileOnDisk.Check(path) != FilePresence.Missing)], null);
        }

        return new CardContent(card, [], formats.FirstOrDefault(f => f.Name == ClipFormatNames.UnicodeText) is { } text ? UnicodeTextCodec.Decode(text.Data) : null);
    }
}
