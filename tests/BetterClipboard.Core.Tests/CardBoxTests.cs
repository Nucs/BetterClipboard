using System.Globalization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>Where the box beside a card stands while cards are selected, and how the card's number fits it (CLAUDE.md §2.94).</summary>
public sealed class CardBoxTests
{
    /// <summary>
    /// The box stands in the middle of its card, also of one with a picture, a title and a line of words on either side (212), the highest
    /// there is with a picture. A card higher than that has it no lower: a text of forty lines is higher than the list, and the middle of
    /// it is out of view while its first lines are read.
    /// </summary>
    /// <param name="cardHeight">The card's height.</param>
    /// <param name="top">Where the box begins on it.</param>
    [Theory]
    [InlineData(58, 20)]
    [InlineData(90, 36)]
    [InlineData(168, 75)]
    [InlineData(190, 86)]
    [InlineData(212, 97)]
    [InlineData(716, 97)]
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

    /// <summary>
    /// A number of any length fits the room beside its card; a language that writes thousands apart adds nothing to a longer one. Digits are
    /// a little more than half as wide as they are high, and the box adds 2 at each side of them.
    /// </summary>
    /// <param name="number">The card's number.</param>
    /// <param name="text">What stands in the box.</param>
    /// <param name="size">How large.</param>
    [Theory]
    [InlineData(1, "1", 11)]
    [InlineData(99, "99", 11)]
    [InlineData(100, "100", 9)]
    [InlineData(1234, "1234", 9)]
    [InlineData(9999, "9999", 9)]
    [InlineData(10000, "10000", 7.5)]
    [InlineData(99999, "99999", 7.5)]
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
        double box = Math.Max(CardBox.Size, (text.Length * 0.565 * size) + 4);
        Assert.True(CardBox.Inset + box <= CardBox.Room, $"A box of {box:0.#} reaches over its card.");

        // The small digits would stand a pixel low without a little room below them.
        Assert.Equal(number < 100 ? 0 : 2, CardBox.RoomBelow(number));
    }
}
