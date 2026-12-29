using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Content;

/// <summary>What becomes of a payload once it is pasted (<see cref="IPasteHands.WriteAsync"/>).</summary>
public enum PayloadStay
{
    /// <summary>
    /// The next one takes its place. Written so that Windows' history and other clipboard managers leave it alone, and that the
    /// target's reading of it shows.
    /// </summary>
    Passing,

    /// <summary>It stays on the clipboard, written like any copy: it is what one card holds.</summary>
    AsACopy,

    /// <summary>
    /// It stays, but it is no card of its own: several cards in one, or a text behind the line break of its paste. Clipboard
    /// histories are told to leave it alone, or Windows' own, and BetterClipboard at its next start, would show a card that nobody
    /// has ever copied.
    /// </summary>
    OutOfHistories,
}

/// <summary>
/// What a paste in several steps does to the world around it (<see cref="PasteSequence.RunAsync"/>): the history, the
/// clipboard and the keyboard. An interface so that the order of the steps, which is where a paste of several cards goes
/// wrong, is tested without any of them.
/// </summary>
public interface IPasteHands
{
    /// <summary>
    /// Whether the paste goes into a browser or a program built on one, whose page takes a paste on its own time
    /// (<see cref="TargetHabits"/>). Asked after the first Ctrl+V, when the target has settled.
    /// </summary>
    bool IntoABrowser { get; }

    /// <summary>Loads the formats of a card that goes as the history keeps it, prepared for a paste.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Its formats; none when it was deleted meanwhile.</returns>
    Task<IReadOnlyList<ClipFormatData>> LoadAsync(ClipEntry entry);

    /// <summary>Puts a payload on the clipboard, in place of the one before.</summary>
    /// <param name="formats">The payload.</param>
    /// <param name="stay">What becomes of it after its paste.</param>
    /// <returns>A task completing once it is there.</returns>
    /// <exception cref="IOException">Another program holds the clipboard and does not let go.</exception>
    Task WriteAsync(IReadOnlyList<ClipFormatData> formats, PayloadStay stay);

    /// <summary>
    /// Sends Ctrl+V into the target, if that still has the keyboard: never into another window, and the target is not
    /// brought back, for the user or the target itself moved on.
    /// </summary>
    /// <returns>Whether it was sent and taken.</returns>
    Task<bool> PasteAsync();

    /// <summary>
    /// Waits until the target has read what was written last: the next payload would otherwise take its place before it was
    /// pasted.
    /// </summary>
    /// <param name="patience">How long to wait.</param>
    /// <returns>What was read of it.</returns>
    Task<PayloadReadings> WaitUntilTakenAsync(PastePatience patience);

    /// <summary>
    /// The paste goes on although nothing has happened for a second: the keys the user types stay held back for the cards that are
    /// still to come. Returns at once.
    /// </summary>
    /// <remarks>
    /// Whoever holds them lets them go when a paste says nothing for some seconds, so that one that died cannot keep the keyboard;
    /// what the user typed would then land between two cards.
    /// </remarks>
    void KeepHoldingKeys();
}

/// <summary>How a paste in several steps ended.</summary>
/// <param name="Pasted">How many steps reached the target.</param>
/// <param name="Missing">How many cards turned out to have nothing left when their turn came (deleted during the paste).</param>
/// <param name="Left">
/// The steps that did not reach the target, because it lost the keyboard, was closed or, a terminal, did not come for them
/// (<see cref="WasIgnored"/>): none after a paste that went through. <see cref="PasteSequence.DeliverAsync"/> puts them on the clipboard
/// together.
/// </param>
public sealed record PasteSequenceResult(int Pasted, int Missing, IReadOnlyList<PasteStep> Left)
{
    /// <summary>
    /// Whether the target is still there, with the keyboard, and only did not come for the first step of <see cref="Left"/>. Known of
    /// terminals alone: the user goes on in that window, so what is left waits as the line it was made for.
    /// </summary>
    public bool WasIgnored { get; init; }
}

/// <summary>What became of a choice of cards that was pasted or copied, for the history, the log and the user.</summary>
/// <param name="Contents">Every chosen card with its content: what the history learns from the use.</param>
/// <param name="Pastes">How many Ctrl+V reached the target; 0 for a copy.</param>
/// <param name="Missing">How many cards were left out because nothing is left of them; the user is told.</param>
/// <param name="Waiting">
/// How many cards did not reach the target any more and wait on the clipboard, all together, for the user's own Ctrl+V; the
/// user is told. 0 for a copy, which was never meant to go further.
/// </param>
/// <param name="Lost">
/// How many cards reached neither the target nor the clipboard, because another program held it all the time; the user is told.
/// Instead of <paramref name="Waiting"/>, never beside it.
/// </param>
public sealed record CardDelivery(CardContents Contents, int Pastes, int Missing, int Waiting, int Lost = 0)
{
    /// <summary>
    /// The log's line about it: how many cards went how, and when the first and the last Ctrl+V were sent. Counts and times
    /// only, never a name or a path; English, like every line of the log.
    /// </summary>
    /// <param name="timeline">The timeline from the key to the first Ctrl+V, or to the write when nothing was pasted.</param>
    /// <param name="lastSent">When the last Ctrl+V was sent, counted from the key.</param>
    /// <param name="dropped">Whether the user let the cards go somewhere instead of pressing a key (CLAUDE.md §2.95): the times count from then.</param>
    /// <returns>The line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="timeline"/> is <see langword="null"/>.</exception>
    public string Describe(PasteTimeline timeline, TimeSpan lastSent, bool dropped = false)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        string start = dropped ? "drop" : "key";
        int arrived = Contents.Cards.Count - Missing - Waiting - Lost;
        string total = StageTimeline.Milliseconds(timeline.Total);
        string line =
            Pastes > 1 ? $"Pasted {Count(arrived)} with {Pastes} Ctrl+V, the first sent {total} ms after the {start} ({timeline.DescribeStages()}){timeline.DescribeHold()}; the last {StageTimeline.Milliseconds(lastSent)} ms after it"
            : Pastes == 1 ? $"Pasted {Count(arrived)} with one Ctrl+V, sent {total} ms after the {start} ({timeline.DescribeStages()}){timeline.DescribeHold()}"
            : Waiting + Lost > 0 ? "No card was pasted"
            : arrived > 0 ? $"Copied {Count(arrived)} at once ({timeline.DescribeStages()})"
            : "No card was pasted or copied";
        if (Waiting > 0)
        {
            line += $"; {Count(Waiting)} did not arrive, on the clipboard now";
        }

        if (Lost > 0)
        {
            line += $"; {Count(Lost)} did not arrive and could not wait on the clipboard";
        }

        return Missing > 0 ? $"{line}; {Count(Missing)} had nothing left." : line + ".";

        static string Count(int cards) => cards == 1 ? "1 card" : FormattableString.Invariant($"{cards} cards");
    }
}

/// <summary>
/// Delivers the steps of a paste one after the other: write, Ctrl+V, wait until the target has read it, next (CLAUDE.md
/// §2.94).
/// </summary>
public static class PasteSequence
{
    /// <summary>
    /// How often a paste that waits for its target says that it goes on (<see cref="IPasteHands.KeepHoldingKeys"/>): well within the
    /// five seconds after which the guard of the user's keys gives a silent paste up.
    /// </summary>
    private static readonly TimeSpan SignOfLife = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Delivers a plan: its pastes one after the other or, when BetterClipboard may not or cannot type into the target, its only
    /// payload onto the clipboard. What does not reach the target any more ends on the clipboard as well, all at once, so that a
    /// choice of cards is never half lost; unless another program holds the clipboard all the time, and then the user hears of it
    /// (<see cref="CardDelivery.Lost"/>).
    /// </summary>
    /// <remarks>
    /// The rest is planned anew: a picture that was to go as a bitmap of its own is a file now, for it shares the clipboard with
    /// others. What has been read as a file or a text is not read again, so a picture keeps the file that was written for it. Only a
    /// terminal that is still there and did not come for its text gets the rest as planned, in one line: of files beside a text it would
    /// paste the text alone.
    /// </remarks>
    /// <param name="plan">The plan, made for the same <paramref name="canPaste"/> (<see cref="PastePlan.MannerFor"/>).</param>
    /// <param name="canPaste">Whether BetterClipboard sends the Ctrl+V itself.</param>
    /// <param name="read">Reads one card, for the plan of the rest.</param>
    /// <param name="hands">What touches the history, the clipboard and the target.</param>
    /// <returns>What arrived, what waits on the clipboard, what is gone and what was lost.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/>, <paramref name="read"/> or <paramref name="hands"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">Another program held the clipboard and did not let go, and nothing could be written to it.</exception>
    public static async Task<CardDelivery> DeliverAsync(PastePlan plan, bool canPaste, CardReader read, IPasteHands hands)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(hands);
        if (!canPaste)
        {
            return new CardDelivery(plan.Contents, 0, plan.Contents.Missing + await CopyAsync(plan.Steps, hands).ConfigureAwait(false), 0);
        }

        var run = await RunAsync(plan.Steps, hands).ConfigureAwait(false);
        int missing = plan.Contents.Missing + run.Missing;
        if (run.Left.Count == 0)
        {
            return new CardDelivery(plan.Contents, run.Pasted, missing, 0);
        }

        CardContent[] left = [.. run.Left.SelectMany(step => step.Cards)];
        var (rest, gone) = run.WasIgnored
            ? ([new PasteStep(left, PasteOffer.Text) { CommandLine = string.Concat(run.Left.Select(step => step.CommandLine)) }], 0)
            : await PlanAgainAsync().ConfigureAwait(false);
        try
        {
            gone += await CopyAsync(rest, hands).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            AppLog.Warn($"What a paste of several cards had left could not wait on the clipboard: {ex.Message}");
            return new CardDelivery(plan.Contents, run.Pasted, missing + gone, 0, Lost: left.Length - gone);
        }

        return new CardDelivery(plan.Contents, run.Pasted, missing + gone, left.Length - gone);

        async Task<(IReadOnlyList<PasteStep> Steps, int Gone)> PlanAgainAsync()
        {
            var manner = PastePlan.MannerFor(plainText: plan.Manner == PasteManner.AsText, canPaste: false);
            var again = await PastePlan.MakeAsync([.. left.Select(content => content.Card)], manner, ReadAgainAsync, plan.Names).ConfigureAwait(false);
            return (again.Steps, again.Contents.Missing);
        }

        Task<CardContent> ReadAgainAsync(ChosenCard card, bool whole, PasteFileNames taken) =>
            !whole && left.FirstOrDefault(content => !content.IsWhole && ReferenceEquals(content.Card, card)) is { } known
                ? Task.FromResult(known)
                : read(card, whole, taken);
    }

    /// <summary>
    /// Runs the steps. The last payload is left on the clipboard as an ordinary copy, whatever became of the steps after it; one
    /// that is no card of its own is kept out of clipboard histories (<see cref="PayloadStay.OutOfHistories"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A text that comes after another text begins on a new line, as it would in one paste with it
    /// (<see cref="ReplayFormats.OnNewLine"/>): a chat shows the picture between them somewhere else, and an editor drops it,
    /// so the two texts would stand in one word. Not in a terminal, where the paths stand between them and a line break would run the
    /// line (<see cref="PasteStep.CommandLine"/>).
    /// </para>
    /// <para>
    /// <b>A terminal that does not come for its text ends the paste.</b> It has a use for every text, so something is in the way: Windows
    /// Terminal asks before it pastes several lines or more than 5 KB, and as long as its question shows, every Ctrl+V falls on that; the
    /// same with its settings page; and up to 1.18 it turns away for good when another program has the clipboard open. What came behind a
    /// long log was lost without a word (QA of 2026-12-26). So there the last payload is watched too, before it is written to stay.
    /// </para>
    /// <para>
    /// The next step's formats are loaded while the target takes the current one, so a big picture costs the user no time of
    /// its own.
    /// </para>
    /// </remarks>
    /// <param name="steps">The steps, in order.</param>
    /// <param name="hands">What touches the history, the clipboard and the target.</param>
    /// <returns>What was delivered and what was not.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="IOException">Another program held the clipboard and did not let go, before anything was pasted.</exception>
    public static async Task<PasteSequenceResult> RunAsync(IReadOnlyList<PasteStep> steps, IPasteHands hands)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(hands);
        int pasted = 0;
        int missing = 0;
        bool lineIsOpen = false;
        TargetHabits? habits = null;
        (IReadOnlyList<ClipFormatData> Formats, PayloadStay Stay)? passing = null;
        Task<IReadOnlyList<ClipFormatData>>? ahead = null;
        for (int index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var formats = await (ahead ?? FormatsOfAsync(step, hands)).ConfigureAwait(false);
            ahead = null;
            if (formats.Count == 0)
            {
                missing += step.Cards.Count;
                continue;
            }

            bool isACard = step.IsACard;
            string? text = step.CommandLine is null ? ReplayFormats.TextOf(formats) : null;
            if (!string.IsNullOrEmpty(text))
            {
                if (lineIsOpen)
                {
                    formats = ReplayFormats.OnNewLine(formats);
                    isACard = false;
                }

                lineIsOpen = !PastePlan.EndsLine(text[^1]);
            }

            bool last = index == steps.Count - 1;
            bool toATerminal = step.CommandLine is not null;
            bool passes = !last || toATerminal;
            var stay = isACard ? PayloadStay.AsACopy : PayloadStay.OutOfHistories;
            try
            {
                await hands.WriteAsync(formats, passes ? PayloadStay.Passing : stay).ConfigureAwait(false);
            }
            catch (IOException ex) when (pasted > 0)
            {
                // Part of it has arrived, so this is no paste that failed as a whole: the rest gets one more chance at the
                // clipboard, and the user hears of it.
                AppLog.Warn($"A paste of several cards stopped after {pasted}: {ex.Message}");
                return new PasteSequenceResult(pasted, missing, [.. steps.Skip(index)]);
            }

            passing = passes ? (formats, stay) : null;
            if (!await hands.PasteAsync().ConfigureAwait(false))
            {
                return new PasteSequenceResult(pasted, missing, [.. steps.Skip(index)]);
            }

            if (passes)
            {
                ahead = last ? null : FormatsOfAsync(steps[index + 1], hands);
                habits ??= new TargetHabits(hands.IntoABrowser, toATerminal);
                var readings = await WaitUntilTakenAsync(hands, habits.PatienceFor(step.Offer)).ConfigureAwait(false);
                if (toATerminal && readings.WasTaken == false)
                {
                    return new PasteSequenceResult(pasted, missing, [.. steps.Skip(index)]) { WasIgnored = true };
                }

                habits.Note(step.Offer, readings);
            }

            pasted++;
        }

        // What the target took last was only passing through, and stays now: into a terminal, or when the cards after it were gone.
        if (passing is { } left)
        {
            try
            {
                await hands.WriteAsync(left.Formats, left.Stay).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                // Everything has arrived; only the user's next Ctrl+V finds what another program has put there.
                AppLog.Warn($"The end of a paste of several cards could not stay on the clipboard: {ex.Message}");
            }
        }

        return new PasteSequenceResult(pasted, missing, []);
    }

    /// <summary>
    /// Waits until the target has read the payload, and says every <see cref="SignOfLife"/> that the paste goes on
    /// (<see cref="IPasteHands.KeepHoldingKeys"/>). Only here: this wait has an end of its own, however slow the target is, so a
    /// paste that hangs anywhere else is still given up.
    /// </summary>
    /// <param name="hands">What sees the target.</param>
    /// <param name="patience">How long to wait.</param>
    /// <returns>What was read of the payload.</returns>
    private static async Task<PayloadReadings> WaitUntilTakenAsync(IPasteHands hands, PastePatience patience)
    {
        var taken = hands.WaitUntilTakenAsync(patience);
        while (await Task.WhenAny(taken, Task.Delay(SignOfLife)).ConfigureAwait(false) != taken)
        {
            hands.KeepHoldingKeys();
        }

        return await taken.ConfigureAwait(false);
    }

    /// <summary>
    /// Puts the only payload of cards that go together on the clipboard, as an ordinary copy but for the histories, which leave it
    /// alone unless it is one card after all.
    /// </summary>
    /// <param name="steps">The plan's steps: one, or none when nothing is left of any card. The clipboard then stays as it is.</param>
    /// <param name="hands">What touches the history and the clipboard.</param>
    /// <returns>How many of the cards turned out to be gone.</returns>
    /// <exception cref="IOException">Another program holds the clipboard and does not let go.</exception>
    private static async Task<int> CopyAsync(IReadOnlyList<PasteStep> steps, IPasteHands hands)
    {
        if (steps is not [var step])
        {
            return 0;
        }

        var formats = await FormatsOfAsync(step, hands).ConfigureAwait(false);
        if (formats.Count == 0)
        {
            return step.Cards.Count;
        }

        await hands.WriteAsync(formats, step.IsACard ? PayloadStay.AsACopy : PayloadStay.OutOfHistories).ConfigureAwait(false);
        return 0;
    }

    /// <summary>The payload of a step, loaded or made.</summary>
    /// <param name="step">The step.</param>
    /// <param name="hands">Loads a stored card's formats.</param>
    /// <returns>The formats; none when the card is gone or could not be read, so that the other steps still go.</returns>
    private static async Task<IReadOnlyList<ClipFormatData>> FormatsOfAsync(PasteStep step, IPasteHands hands)
    {
        try
        {
            return step.StoredCard is { } entry ? await hands.LoadAsync(entry).ConfigureAwait(false) : step.Formats();
        }
        catch (Exception ex)
        {
            // Content-free. Never faulted either: a step read ahead may never be awaited.
            AppLog.Warn($"Reading a card for its paste failed ({ex.GetType().Name}); the other cards go without it.");
            return [];
        }
    }
}
