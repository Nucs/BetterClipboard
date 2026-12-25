using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>What the user hears about cards that did not arrive (<see cref="SeveralCardsText"/>), in every language.</summary>
public sealed class SeveralCardsTextTests
{
    /// <summary>
    /// Nothing is said when everything arrived; what the user has to do comes before what cannot be helped; one card is not
    /// "cards".
    /// </summary>
    [Fact]
    public void Sentences_SayWhatHappened()
    {
        Assert.Empty(SeveralCardsText.Sentences(missing: 0, waiting: 0));
        Assert.Equal(["1 card was left out: its file or content is gone."], SeveralCardsText.Sentences(missing: 1, waiting: 0));
        Assert.Equal(
            ["Not everything was pasted: 1 card is on the clipboard now.", "3 cards were left out: their files or content are gone."],
            SeveralCardsText.Sentences(missing: 3, waiting: 1));
        Assert.Equal("Some cards were left out", SeveralCardsText.Title(waiting: 0));
        Assert.Equal("Copied: press Ctrl+V to paste", SeveralCardsText.Title(waiting: 2));

        // Neither there nor on the clipboard: nothing tells the user to press Ctrl+V.
        Assert.Equal(["Not everything was pasted: 1 card did not arrive."], SeveralCardsText.Sentences(missing: 0, waiting: 0, lost: 1));
        Assert.Equal(
            ["Not everything was pasted: 3 cards did not arrive.", "2 cards were left out: their files or content are gone."],
            SeveralCardsText.Sentences(missing: 2, waiting: 0, lost: 3));
    }

    /// <summary>
    /// Every language has words of its own that name the count, both sentences fit the notification, and one fits the panel's
    /// bar (about 66 characters at its usual width).
    /// </summary>
    [Fact]
    public void EveryLanguage_FitsTheNotificationAndTheBar()
    {
        var previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            string english = SeveralCardsText.Title(0) + SeveralCardsText.Sentences(1234, 1234)[0] + SeveralCardsText.Sentences(1234, 0)[0] + SeveralCardsText.Sentences(0, 0, 1234)[0];
            foreach (var language in UiText.AllShipped)
            {
                UiText.Language = language.Tag;
                foreach (int waiting in new[] { 0, 2 })
                {
                    Assert.True(SeveralCardsText.Title(waiting).Length <= HistoryLimitsText.MaxNotificationTitle, language.Tag);
                    Assert.True(HistoryLimitsTextTests.ToastLines(SeveralCardsText.Title(waiting), 35) <= 2, language.Tag);
                }

                // One of every plural form the shipped languages have for whole numbers a selection can reach. What did not arrive
                // waits on the clipboard or is lost, never both.
                foreach ((int count, bool lost) in new[] { 1, 2, 3, 5, 21, 1234 }.SelectMany(count => new[] { (count, false), (count, true) }))
                {
                    var sentences = SeveralCardsText.Sentences(count, lost ? 0 : count, lost ? count : 0);
                    string text = UiText.JoinLine(" ", sentences);
                    Assert.True(text.Length <= HistoryLimitsText.MaxNotificationText, $"{language.Tag}, {count}: {text.Length} characters");
                    Assert.True(HistoryLimitsTextTests.ToastLines(text, 38) <= 4, $"{language.Tag}, {count}: {HistoryLimitsTextTests.ToastLines(text, 38)} lines");
                    Assert.All(sentences, sentence => Assert.True(sentence.Length <= 68, $"{language.Tag}, {count}: {sentence.Length} characters"));
                    if (count > 2)
                    {
                        Assert.All(sentences, sentence => Assert.Contains(count.ToString("N0"), sentence, StringComparison.Ordinal));
                    }
                }

                if (language.Tag != "en")
                {
                    var own = SeveralCardsText.Sentences(1234, 1234);
                    Assert.DoesNotContain(own[0], english, StringComparison.Ordinal);
                    Assert.DoesNotContain(own[1], english, StringComparison.Ordinal);
                    Assert.DoesNotContain(SeveralCardsText.Sentences(0, 0, 1234)[0], english, StringComparison.Ordinal);
                    Assert.DoesNotContain(SeveralCardsText.Title(0), english, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }
}
