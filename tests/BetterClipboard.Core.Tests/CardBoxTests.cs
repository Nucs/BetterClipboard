using System.Globalization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>Where the box beside a card stands while cards are selected, and how the card's number fits it (CLAUDE.md §2.94).</summary>
public sealed class CardBoxTests
{
    /// <summary>
    /// The box stands in the middle of its card. A card higher than one with a picture has it no lower than that one: a text of forty
    /// lines is higher than the list, and the middle of it is out of view while its first lines are read.
    /// </summary>
    /// <param name="cardHeight">The card's height.</param>
    /// <param name="top">Where the box begins on it.</param>
    [Theory]
    [InlineData(58, 20)]
    [InlineData(90, 36)]
    [InlineData(168, 75)]
    [InlineData(169, 75)]
    [InlineData(716, 75)]
    [InlineData(18, 0)]
    [InlineData(10, 0)]
    public void Box_StandsInTheMiddle_ButInView(double cardHeight, double top) => Assert.Equal(top, CardBox.TopIn(cardHeight));

    /// <summary>
    /// The room holds the box with air on both sides, and more of it than the cards step aside for: what is free there anyway counts
    /// in, or the cards would move farther than they have to.
    /// </summary>
    [Fact]
    public void Room_HoldsTheBox()
    {
        double beside = CardBox.Room - CardBox.Inset - CardBox.Size;
        Assert.True(CardBox.Inset > 0, "The list cuts off what stands at its very edge.");
        Assert.True(beside >= CardBox.Size / 2, "The box would touch its card.");
        Assert.True(CardBox.Step < CardBox.Room, "Nothing of the room is there at rest.");
        Assert.True(CardBox.Step >= CardBox.Size, "The cards make less room than the box takes.");
    }

    /// <summary>Up to three digits fit the box; a language that writes thousands apart adds nothing to a longer number.</summary>
    /// <param name="number">The card's number.</param>
    /// <param name="text">What stands in the box.</param>
    /// <param name="size">How large.</param>
    [Theory]
    [InlineData(1, "1", 11)]
    [InlineData(99, "99", 11)]
    [InlineData(100, "100", 9)]
    [InlineData(1234, "1234", 9)]
    public void Number_FitsTheBox(int number, string text, double size)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(text, CardBox.Text(number));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        Assert.Equal(size, CardBox.FontSizeFor(number));
    }
}
