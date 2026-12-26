using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What the user hears about cards that did not arrive, and before several are deleted (<see cref="SeveralCardsText"/>), in every
/// language.
/// </summary>
public sealed class SeveralCardsTextTests
{
    /// <summary>
    /// Under "Delete 5 items?" stands what is easy to miss: how many the list does not show, and how many were pinned to be kept. A
    /// line each, none without a reason; all of them are no "5 of them", and the only card is "it".
    /// </summary>
    /// <param name="cards">How many cards would be deleted.</param>
    /// <param name="notShown">How many of them the list does not show.</param>
    /// <param name="pinned">How many of them are pinned.</param>
    /// <param name="expected">The lines.</param>
    [Theory]
    [InlineData(5, 0, 0)]
    [InlineData(5, 2, 0, "2 of them are not shown in this list.")]
    [InlineData(5, 1, 0, "1 of them is not shown in this list.")]
    [InlineData(5, 0, 2, "2 of them are pinned.")]
    [InlineData(5, 0, 1, "1 of them is pinned.")]
    [InlineData(5, 0, 5, "All of them are pinned.")]
    [InlineData(2, 0, 2, "Both of them are pinned.")]
    [InlineData(2, 0, 1, "1 of them is pinned.")]
    [InlineData(5, 3, 1, "3 of them are not shown in this list.", "1 of them is pinned.")]
    [InlineData(1, 1, 0, "It is not shown in this list.")]
    [InlineData(1, 1, 1, "It is pinned and not shown in this list.")]
    public void DeleteNotes_SayWhatIsEasyToMiss(int cards, int notShown, int pinned, params string[] expected)
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            Assert.Equal(expected, SeveralCardsText.DeleteNotes(cards, notShown, pinned));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// Every language says it in words of its own, in every form it has for a count, and names each count: in figures, or as a word
    /// for one and two, which Hebrew writes out.
    /// </summary>
    [Fact]
    public void DeleteNotes_SpeakEveryLanguage()
    {
        (int Cards, int NotShown, int Pinned)[] questions = [(1, 1, 1), (2, 0, 2), (6, 0, 6), .. new[] { 1, 2, 3, 5, 21, 1234 }.Select(pinned => (2000, 0, pinned))];
        string previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            string[] english = [.. questions.Select(question => Assert.Single(SeveralCardsText.DeleteNotes(question.Cards, question.NotShown, question.Pinned)))];
            foreach (var language in UiText.AllShipped.Where(language => language.Tag != "en"))
            {
                UiText.Language = language.Tag;
                string[] own = [.. questions.Select(question => Assert.Single(SeveralCardsText.DeleteNotes(question.Cards, question.NotShown, question.Pinned)))];

                Assert.Empty(own.Intersect(english));
                Assert.Equal(own.Length, own.Distinct().Count());
                Assert.All(questions.Zip(own).Where(row => row.First.Cards == 2000 && row.First.Pinned > 2), row => Assert.Contains(row.First.Pinned.ToString("N0"), row.Second, StringComparison.Ordinal));
            }
        }
        finally { UiText.Language = previous; }
    }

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
