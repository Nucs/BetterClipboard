using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>That the tint of a selected card ends where its card does, at every scaling of Windows (CLAUDE.md §2.94).</summary>
public sealed class CardTintReachTests
{
    /// <summary>
    /// Rows of the real panel, as its own layout tells them (2026-12-26): the card WinUI has filled, and the panel with its content in it. Each
    /// is put on whole pixels by itself, so it is not 9 DIPs from the one to the other but as many pixels as there are: at 125 % for
    /// example 11, and not 11.25.
    /// </summary>
    /// <param name="scale">Windows' scaling as a factor.</param>
    /// <param name="fillY">Where the card begins in its row.</param>
    /// <param name="fillHeight">How high it is.</param>
    /// <param name="panelY">Where the panel begins in its row.</param>
    /// <param name="panelHeight">How high it is.</param>
    /// <param name="pixels">How many pixels the tint has to reach past the panel, above and below.</param>
    [Theory]
    [InlineData(1, 2, 78, 11, 60, 9)]
    [InlineData(1.25, 2.4, 80, 11.199999809265137, 62.400001525878906, 11)]
    [InlineData(1.25, 2.4, 72, 11.199999809265137, 54.400001525878906, 11)]
    [InlineData(1.75, 2.2857144, 79.42857360839844, 11.428571701049805, 61.14285659790039, 16)]
    [InlineData(2.25, 2.2222223, 79.55555725097656, 11.11111068725586, 61.77777862548828, 20)]
    public void Tint_EndsWhereTheCardDoes(double scale, double fillY, double fillHeight, double panelY, double panelHeight, int pixels)
    {
        var reach = CardTintReach.Of((4, fillY, 368, fillHeight), (4 + (pixels / scale), panelY, 368 - (2 * pixels / scale), panelHeight), scale);
        Assert.All([reach.Left, reach.Top, reach.Right, reach.Bottom], side => Assert.Equal(pixels, side * scale, 9));
    }

    /// <summary>
    /// The sides are told apart: a panel whose own height was rounded the other way (the scaling has changed since it was measured) stands
    /// a pixel closer to one of them.
    /// </summary>
    [Fact]
    public void EverySide_ReachesByItself()
    {
        var reach = CardTintReach.Of((5, 3, 100, 80), (15, 13, 81, 61), 1);
        Assert.Equal(new CardTintReach(10, 10, 9, 9), reach);
    }

    /// <summary>
    /// A card and a panel that do not belong together, as in the moment a row changes to a card of another height, and a scaling that is
    /// none, give the usual reach: a tint a pixel off is better than one across the list.
    /// </summary>
    /// <param name="fillHeight">The card's height.</param>
    /// <param name="panelHeight">The panel's.</param>
    /// <param name="scale">The scaling as a factor.</param>
    [Theory]
    [InlineData(96, 40, 1.5)]
    [InlineData(36, 78, 1.5)]
    [InlineData(0, 0, 1.25)]
    [InlineData(96, 78, 0)]
    [InlineData(96, 78, double.NaN)]
    public void Otherwise_ItIsTheUsualOne(double fillHeight, double panelHeight, double scale) =>
        Assert.Equal(CardTintReach.Usual, CardTintReach.Of((4, 2, 392, fillHeight), (13, 11, 374, panelHeight), scale));
}
