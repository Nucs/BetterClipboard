using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Content;

/// <summary>
/// What a paste in several steps does to the world around it (<see cref="PasteSequence.RunAsync"/>): the history, the
/// clipboard and the keyboard. An interface so that the order of the steps, which is where a paste of several cards goes
/// wrong, is tested without any of them.
/// </summary>
public interface IPasteHands
{
    /// <summary>Loads the formats of a card that goes as the history keeps it, prepared for a paste.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>Its formats; none when it was deleted meanwhile.</returns>
    Task<IReadOnlyList<ClipFormatData>> LoadAsync(ClipEntry entry);

    /// <summary>Puts a payload on the clipboard, in place of the one before.</summary>
    /// <param name="formats">The payload.</param>
    /// <param name="last">
    /// Whether it stays there after the paste: written like a copy then. Otherwise it is only passing through, and is written
    /// so that Windows' history and other clipboard managers leave it alone and that the target's reading of it shows.
    /// </param>
    /// <returns>A task completing once it is there.</returns>
    /// <exception cref="IOException">Another program holds the clipboard and does not let go.</exception>
    Task WriteAsync(IReadOnlyList<ClipFormatData> formats, bool last);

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
    /// <param name="ignoredBefore">
    /// Whether the target let a payload of this class pass before: it will hardly take this one, and the wait for a target
    /// that reads nothing can be short.
    /// </param>
    /// <returns>Whether it was read; <see langword="false"/> when the wait ran out.</returns>
    Task<bool> WaitUntilTakenAsync(bool ignoredBefore);
}

/// <summary>How a paste in several steps ended.</summary>
/// <param name="Pasted">How many steps reached the target.</param>
/// <param name="Missing">How many cards turned out to have nothing left when their turn came (deleted during the paste).</param>
/// <param name="Left">
/// The steps that did not reach the target, because it lost the keyboard or was closed: none after a paste that went through.
/// The caller puts them on the clipboard together and tells the user.
/// </param>
public sealed record PasteSequenceResult(int Pasted, int Missing, IReadOnlyList<PasteStep> Left);

/// <summary>
/// Delivers the steps of a paste one after the other: write, Ctrl+V, wait until the target has read it, next (CLAUDE.md
/// §2.94).
/// </summary>
public static class PasteSequence
{
    /// <summary>
    /// Runs the steps. The last payload is left on the clipboard as an ordinary copy, whatever became of the steps after it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A text that comes after another text begins on a new line, as it would in one paste with it
    /// (<see cref="ReplayFormats.OnNewLine"/>): a chat shows the picture between them somewhere else, and an editor drops it,
    /// so the two texts would stand in one word.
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
    /// <exception cref="IOException">Another program held the clipboard and did not let go (from <see cref="IPasteHands.WriteAsync"/>).</exception>
    public static async Task<PasteSequenceResult> RunAsync(IReadOnlyList<PasteStep> steps, IPasteHands hands)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(hands);
        int pasted = 0;
        int missing = 0;
        bool lineIsOpen = false;
        var ignored = PasteOffer.None;
        IReadOnlyList<ClipFormatData>? passing = null;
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

            string? text = ReplayFormats.TextOf(formats);
            if (!string.IsNullOrEmpty(text))
            {
                if (lineIsOpen)
                {
                    formats = ReplayFormats.OnNewLine(formats);
                }

                lineIsOpen = !PastePlan.EndsLine(text[^1]);
            }

            bool last = index == steps.Count - 1;
            await hands.WriteAsync(formats, last).ConfigureAwait(false);
            passing = last ? null : formats;
            if (!await hands.PasteAsync().ConfigureAwait(false))
            {
                return new PasteSequenceResult(pasted, missing, [.. steps.Skip(index)]);
            }

            pasted++;
            if (!last)
            {
                ahead = FormatsOfAsync(steps[index + 1], hands);
                if (!await hands.WaitUntilTakenAsync(ignored.HasFlag(step.Offer)).ConfigureAwait(false))
                {
                    ignored |= step.Offer;
                }
            }
        }

        // The cards after the last payload were gone: what the target took last was only passing through, and stays now.
        if (passing is not null)
        {
            await hands.WriteAsync(passing, last: true).ConfigureAwait(false);
        }

        return new PasteSequenceResult(pasted, missing, []);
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
