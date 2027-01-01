using BetterClipboard.Core.Content;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.App;

/// <content>
/// Pasting, copying and handing out several cards at once (CLAUDE.md §2.94). What goes in which paste is
/// <see cref="PastePlan"/>'s, the order and the waits are <see cref="PasteSequence"/>'s; here are the panel around it, the reading
/// of the cards, and what the history and the user hear afterwards.
/// </content>
public sealed partial class AppController
{
    /// <summary>
    /// Lets the pictures of a paste through while they are made into files: the bitmaps of two 4K screens at a time, or of four
    /// smaller ones.
    /// </summary>
    private readonly PictureGate pictureGate = new(capacity: 70L * 1024 * 1024, most: 4);

    /// <summary>
    /// How long the reading of the cards may take before the user gets the keyboard back: some big bitmaps are encoded for
    /// seconds. Less than <see cref="PasteKeyGuard.MaximumEngagement"/>, whose own release says in the log that something went
    /// wrong.
    /// </summary>
    private static readonly TimeSpan LongReading = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Completes when the paste that has the turn is over; <see langword="null"/> while none has it. A paste of several cards
    /// takes the turn (<see cref="TakePasteTurnAsync"/>), and so does every paste that had to wait for one. The silent restart
    /// waits for it as well. UI thread only.
    /// </summary>
    private Task? pasteTurn;

    /// <summary>
    /// Pastes several cards into the window the user came from, in the order given, or only puts them on the clipboard.
    /// </summary>
    /// <remarks>
    /// The target gets the foreground before the cards are read, unlike with one card: reading writes a file for every picture
    /// that needs one, and meanwhile the user's window stands there as it will be pasted into, and settles. What the user types
    /// from the Enter on is held back until the last Ctrl is up. A terminal is told from other windows here, for the cards are read
    /// for it as files and texts, never as a whole.
    /// </remarks>
    /// <param name="cards">The cards, in paste order; a single one pastes exactly as it does alone.</param>
    /// <param name="plainText">Everything as text: files and pictures as their paths, one per line.</param>
    /// <param name="paste">Inject Ctrl+V into the target (otherwise only copy).</param>
    /// <param name="timeline">The paste's timeline, started at the key that asked for it; <see langword="null"/> starts one now.</param>
    /// <param name="spot">
    /// Where the user let the cards go (CLAUDE.md §2.95): a click there comes before the first Ctrl+V. A single card goes this way then as well.
    /// <see langword="null"/> pastes into the window the user came from, at its caret.
    /// </param>
    /// <returns>A task completing when done; failures are logged, never thrown (fire-and-forget safe).</returns>
    internal async Task PasteCardsAsync(
        IReadOnlyList<ChosenCard> cards, bool plainText, bool paste = true, PasteTimeline? timeline = null, DropSpot? spot = null)
    {
        if (cards.Count <= 1 && spot is null)
        {
            await (cards is [var only] ? PasteCardAsync(only, plainText, paste, timeline) : Task.CompletedTask);
            return;
        }

        timeline ??= PasteTimeline.StartNow();
        bool waits = pasteTurn is not null;
        using var turn = await TakePasteTurnAsync();
        if (waits)
        {
            timeline.Mark("turn");
        }

        try
        {
            CardDelivery? result = null;
            var lastSent = TimeSpan.Zero;
            await RunDeliveryAsync(paste, timeline, async delivery =>
            {
                delivery.Activate();
                bool pointed = await delivery.PointAsync().ConfigureAwait(false);
                bool canPaste = delivery.Inject && pointed && !ProcessIntegrity.IsAboveCurrent(delivery.Target);
                var planning = PastePlan.MakeAsync(cards, PastePlan.MannerFor(plainText, canPaste, PasteHands.IntoATerminal(delivery.Target)), ReadCardAsync);
                if (await Task.WhenAny(planning, Task.Delay(LongReading)).ConfigureAwait(false) != planning)
                {
                    await delivery.ReleaseKeysAsync().ConfigureAwait(false);
                }

                var plan = await planning.ConfigureAwait(false);

                // Named for what happened: a report that a terminal got only the first of several files tells by it whether it was known as one.
                timeline.Mark(plan.Manner == PasteManner.AsCommandLine ? "cards for a terminal" : "cards");

                // From here to the last Ctrl+V nothing the user types may come between; still held after a short reading.
                await delivery.HoldKeysAsync().ConfigureAwait(false);
                var hands = new PasteHands(delivery.Writer, delivery.Target, timeline, History.GetFormatsAsync) { IntoDrawnField = spot?.Place.IsDrawn == true };
                result = await PasteSequence.DeliverAsync(plan, canPaste, ReadCardAsync, hands).ConfigureAwait(false);
                lastSent = hands.LastSent;
                return !pointed ? PasteOutcome.NotForeground
                    : delivery.Inject && !canPaste && plan.Steps.Count > 0 ? PasteOutcome.TargetElevated
                    : hands.Outcome;
            }, spot);

            AppLog.Info(result!.Describe(timeline, lastSent, dropped: spot is not null));
            if (result.Missing < cards.Count)
            {
                // One use, however many cards (AppController.Rating.cs).
                NoteRatedPaste();
            }

            TellAboutCards(result.Missing, result.Waiting, result.Lost);

            // After the paste (AppController.Paste.cs): nothing but the paste between the key and the Ctrl+V.
            _ = NoteCardsUsedAsync(result.Contents);
        }
        catch (Exception) when (ClosingDown)
        {
            // The clipboard's thread ended under the paste. The payload on its way to the target stays on the clipboard
            // (ClipboardMonitor.Offer.cs); the silent restart, the one exit nobody asked for, waits for a paste instead.
            AppLog.Info($"A paste of {cards.Count} cards ended with BetterClipboard.");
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
            // Every use goes to the very top: in this order the cards end up as the list had them. Stored cards that follow one
            // another move in one change of the history; a live card between them is stored in its turn.
            var stored = new List<long>();
            foreach (var content in contents.Cards.Where(content => content.HasContent).OldestFirst(content => content.Card))
            {
                if (content.Card.IsStored)
                {
                    stored.Add(content.Card.Entry.Id);
                    continue;
                }

                await MoveToTopAsync(stored);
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
            }

            await MoveToTopAsync(stored);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Recording the use of several cards failed ({ex.GetType().Name}: {ex.Message}).");
        }

        async Task MoveToTopAsync(List<long> ids)
        {
            if (ids.Count > 0 && Settings.Current.MoveToTopOnPaste)
            {
                await History.MarkUsedAsync([.. ids]);
            }

            ids.Clear();
        }
    }

    /// <summary>
    /// Reads what the cards are made of, writing a file for every picture that has none of its own: call it only once they
    /// are really wanted (a paste, a drop), never while the user is still choosing.
    /// </summary>
    /// <remarks>It runs on the thread pool and never comes back to the UI thread, so a drop may wait for it there.</remarks>
    /// <param name="cards">The cards, in order.</param>
    /// <returns>One content per card, in the same order; a card that cannot be read has none, and the others still come.</returns>
    internal Task<CardContents> ReadCardsAsync(IReadOnlyList<ChosenCard> cards) => Task.Run(() => CardContents.ReadAsync(cards, ReadCardAsync));

    /// <summary>
    /// Tells the user about cards that did not arrive, in the panel's bar while the panel is on screen, otherwise as a
    /// notification; does nothing when all of them did. UI thread.
    /// </summary>
    /// <param name="missing">How many were left out because nothing is left of them (<see cref="CardContents.Missing"/>).</param>
    /// <param name="waiting">How many wait on the clipboard for the user's own Ctrl+V; 0 for a copy and a drop.</param>
    /// <param name="lost">How many could not even wait there (<see cref="CardDelivery.Lost"/>); 0 for a copy and a drop.</param>
    internal void TellAboutCards(int missing, int waiting = 0, int lost = 0)
    {
        var sentences = SeveralCardsText.Sentences(missing, waiting, lost);
        if (sentences.Count == 0 || (sentences is [var only] && flyout?.TellInBar(only) == true))
        {
            return;
        }

        tray?.ShowNotification(SeveralCardsText.Title(waiting), UiText.JoinSentences(sentences));
    }

    /// <summary>
    /// Waits until no paste has the turn, and takes it: two at once would write over each other's payloads. UI thread.
    /// </summary>
    /// <returns>The turn, to be disposed on the UI thread when the paste is over.</returns>
    private async Task<PasteTurn> TakePasteTurnAsync()
    {
        // Again after each: another one that waited may have taken the turn first.
        while (pasteTurn is { } running)
        {
            await running;
        }

        // Asynchronously: whoever waits goes on in a call of its own, not inside the end of this turn.
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pasteTurn = over.Task;
        return new PasteTurn(this, over);
    }

    /// <summary>The turn of one paste (<see cref="TakePasteTurnAsync"/>).</summary>
    /// <param name="owner">Whose <see cref="pasteTurn"/> it is.</param>
    /// <param name="over">Completes <see cref="pasteTurn"/>.</param>
    private sealed class PasteTurn(AppController owner, TaskCompletionSource over) : IDisposable
    {
        /// <summary>Ends the turn, a moment from now (<see cref="EndAsync"/>). Returns at once.</summary>
        public void Dispose() => _ = EndAsync();

        /// <summary>
        /// Leaves the paste's last payload on the clipboard for as long as programs need to read it, then ends the turn. That
        /// payload is an ordinary copy, so nobody sees whether the target has it, and the paste that waits would write over it at
        /// once.
        /// </summary>
        /// <returns>A task completing when the next paste may begin.</returns>
        private async Task EndAsync()
        {
            await Task.Delay(PasteTakeRule.BlindWait);
            owner.pasteTurn = null;
            over.SetResult();
        }
    }

    /// <summary>Pastes or copies one card, by what it is; the same as choosing it in the panel.</summary>
    /// <param name="card">The card.</param>
    /// <param name="plainText">Plain text, or the path as text.</param>
    /// <param name="paste">Inject Ctrl+V (otherwise only copy).</param>
    /// <param name="timeline">The paste's timeline; <see langword="null"/> starts one now.</param>
    /// <returns>A task completing when done; failures are logged, never thrown.</returns>
    private Task PasteCardAsync(ChosenCard card, bool plainText, bool paste, PasteTimeline? timeline) =>
        card.Pick is { } pick ? PastePickAsync(pick, plainText, paste, timeline)
        : card.Command is { } command ? PasteCommandAsync(command, paste, timeline)
        : card.Prompt is { } prompt ? PastePromptAsync(prompt, paste, timeline)
        : PasteAsync(card.Entry, plainText, paste, timeline);

    /// <summary>
    /// Reads what one card is made of now, not when its row was drawn: the entry may have been deleted, its files moved, its
    /// prompt taken out of the archive (a <see cref="CardReader"/>).
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="whole">Whether it may go as the history keeps it.</param>
    /// <param name="names">The file names this paste has given away.</param>
    /// <returns>Its files or its text, or that it goes as a whole; none of it when it has nothing left.</returns>
    /// <exception cref="Exception">The store could not be read (what <c>ClipHistoryService.GetFormatsAsync</c> throws).</exception>
    private async Task<CardContent> ReadCardAsync(ChosenCard card, bool whole, PasteFileNames names)
    {
        var nothing = new CardContent(card, [], null);
        if (card.Pick is { } pick)
        {
            return IsThere(pick.FullPath) ? nothing with { Files = [pick.FullPath] } : nothing;
        }

        if (card.Command is { } command)
        {
            return nothing with { Text = command.ClipboardText };
        }

        if (card.Prompt is { } prompt)
        {
            return await LoadPromptTextAsync(prompt).ConfigureAwait(false) is { } sent ? nothing with { Text = ClipboardTextOf(sent) } : nothing;
        }

        if (card.Entry.Kind == ClipKind.Files)
        {
            var formats = await History.GetFormatsAsync(card.Entry.Id).ConfigureAwait(false);
            IReadOnlyList<string> paths = formats.FirstOrDefault(f => f.Name == ClipFormatNames.HDrop) is { } drop ? DropFilesCodec.Decode(drop.Data) : [];
            IReadOnlyList<string> left = [.. paths.Where(IsThere)];

            // With some of its files gone the rest still goes: the list as it was copied would make Explorer refuse all of it.
            return left.Count > 0 && left.Count == paths.Count && whole ? nothing with { IsWhole = true } : nothing with { Files = left };
        }

        if (whole)
        {
            return nothing with { IsWhole = await History.GetEntryAsync(card.Entry.Id).ConfigureAwait(false) is not null };
        }

        if (card.Entry.Kind == ClipKind.Image)
        {
            return nothing with { Files = await PictureFileAsync(card.Entry, names).ConfigureAwait(false) is { } file ? [file] : [] };
        }

        var text = (await History.GetFormatsAsync(card.Entry.Id).ConfigureAwait(false)).FirstOrDefault(f => f.Name == ClipFormatNames.UnicodeText);
        return text is null ? nothing : nothing with { Text = UnicodeTextCodec.Decode(text.Data) };

        // Everything finds folders too, and Explorer copies them. A network path counts as there (FileOnDisk).
        static bool IsThere(string path) => FileOnDisk.Check(path, orFolder: true) != FilePresence.Missing;
    }

    /// <summary>
    /// The file a picture goes as: its own while that is there, which has the name the user knows and costs nothing, otherwise
    /// one in the temporary pictures folder. No two pictures of a paste get the same name.
    /// </summary>
    /// <param name="entry">The picture's entry.</param>
    /// <param name="names">The file names this paste has given away.</param>
    /// <returns>The file's path, or <see langword="null"/> when the picture cannot be read or saved (logged).</returns>
    private async Task<string?> PictureFileAsync(ClipEntry entry, PasteFileNames names)
    {
        if (entry.File is { } own && StillHolds(own) && names.TryTake(own.Path))
        {
            return own.Path;
        }

        // Before the first wait: the order of the cards decides which of two pictures of one second gets the plain name.
        string name = names.Claim(TempImageFiles.FileNameFor(entry.File, entry.CreatedUtc, TimeZoneInfo.Local));
        using var room = await pictureGate.EnterAsync(PictureGate.BytesOf(entry)).ConfigureAwait(false);
        return (await SaveImageToTempAsync(entry, name, names.TryClaim).ConfigureAwait(false)).Path;

        // Not only there: a file that was saved over since is another picture, and the user chose the one on the card (found in the
        // QA of 2026-12-25). A drive that is not asked (a network's) is believed, as everywhere (FileOnDisk).
        static bool StillHolds(SourceFile file)
        {
            var presence = FileOnDisk.Check(file.Path);
            if (presence != FilePresence.OnDisk)
            {
                return presence == FilePresence.Unknown;
            }

            try
            {
                return file.IsUnchanged(new FileInfo(file.Path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gone or closed off this very moment: the card's own picture always goes.
                return false;
            }
        }
    }
}
