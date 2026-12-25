using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What the user hears when several cards that were pasted, copied or dragged did not all arrive (CLAUDE.md §2.94): one wording
/// for all of them, for the panel's bar as well as for a notification. Pure, so that every wording and every length is tested.
/// </summary>
/// <remarks>
/// One sentence has room in the bar at the panel's usual width, two do not. A notification holds both
/// (<see cref="HistoryLimitsText"/> says how much Windows shows of one).
/// </remarks>
public static class SeveralCardsText
{
    /// <summary>The sentences to tell, the one that asks for something first.</summary>
    /// <param name="missing">How many cards were left out because nothing is left of them.</param>
    /// <param name="waiting">How many cards did not reach the target any more and wait on the clipboard.</param>
    /// <param name="lost">How many cards reached neither; never together with <paramref name="waiting"/>.</param>
    /// <returns>No sentence when everything arrived, otherwise one or two.</returns>
    public static IReadOnlyList<string> Sentences(int missing, int waiting, int lost = 0)
    {
        var sentences = new List<string>(2);
        if (waiting > 0)
        {
            sentences.Add(UiText.Plural(
                waiting,
                $"Not everything was pasted: {waiting:N0} card is on the clipboard now.",
                $"Not everything was pasted: {waiting:N0} cards are on the clipboard now."));
        }

        if (lost > 0)
        {
            sentences.Add(UiText.Plural(
                lost,
                $"Not everything was pasted: {lost:N0} card did not arrive.",
                $"Not everything was pasted: {lost:N0} cards did not arrive."));
        }

        if (missing > 0)
        {
            sentences.Add(UiText.Plural(
                missing,
                $"{missing:N0} card was left out: its file or content is gone.",
                $"{missing:N0} cards were left out: their files or content are gone."));
        }

        return sentences;
    }

    /// <summary>The title of the notification that carries the sentences.</summary>
    /// <param name="waiting">How many cards wait on the clipboard: the user is told what to press then.</param>
    /// <returns>The title.</returns>
    public static string Title(int waiting) =>
        waiting > 0 ? UiText.Translate("Copied: press Ctrl+V to paste") : UiText.Translate("Some cards were left out");
}
