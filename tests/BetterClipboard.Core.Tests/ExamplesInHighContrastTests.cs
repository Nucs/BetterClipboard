using System.Xml.Linq;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the markup of what Settings draws of the panel, the example cards and the small panels (CLAUDE.md §2.87, §2.92): what
/// they show with a color alone must be there in a high-contrast theme as well. Neither would fail without it, only lose a line or a
/// box for the people who need it most (seen on a test desktop, 2026-12-24).
/// </summary>
public sealed class ExamplesInHighContrastTests
{
    /// <summary>WinUI's own elements.</summary>
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>
    /// The line under the shown tab and under the search box is not WinUI's accent fill: that is the window's own color in high
    /// contrast. The app's <c>PlaceMarkBrush</c> is the same accent everywhere else and the selection's color there.
    /// </summary>
    /// <param name="file">A control that draws a part of the panel.</param>
    [Theory]
    [InlineData("SampleCard.xaml")]
    [InlineData("CardExamples.xaml")]
    [InlineData("PanelPreviews.xaml")]
    public void NothingIsDrawnInTheAccentFill(string file)
    {
        var filled = Markup(file).Descendants()
            .SelectMany(element => element.Attributes())
            .Where(attribute => attribute.Value.Contains("AccentFillColor", StringComparison.Ordinal))
            .Select(attribute => $"{attribute.Parent!.Name.LocalName}.{attribute.Name.LocalName}");
        Assert.Empty(filled);
    }

    /// <summary>
    /// The example with the mouse on it keeps an edge. Its ground lies over the card's box and is transparent in light and dark, but
    /// solid in high contrast, where it covered the box's edge: the card stood there without one, unlike all the others.
    /// </summary>
    [Fact]
    public void TheExampleUnderTheMouse_KeepsItsEdge()
    {
        var ground = Assert.Single(Markup("SampleCard.xaml").Descendants(Xaml + "Border"), border =>
            ((string?)border.Attribute("Visibility"))?.Contains("MouseVisibility", StringComparison.Ordinal) == true);
        Assert.Equal("{ThemeResource MenuRowHoverEdgeBrush}", (string?)ground.Attribute("BorderBrush"));
        Assert.Equal("1", (string?)ground.Attribute("BorderThickness"));
    }

    /// <summary>Loads a control's markup.</summary>
    /// <param name="file">Its file name in the app's <c>Controls</c> folder.</param>
    /// <returns>The markup.</returns>
    private static XDocument Markup(string file) => XDocument.Load(Path.Combine(RepoRoot(), "src", "BetterClipboard.App", "Controls", file));

    /// <summary>
    /// The repository root: the nearest folder above the test binaries that holds <c>BetterClipboard.sln</c> (as in
    /// <c>ThirdPartyCatalogTests</c>).
    /// </summary>
    /// <returns>The root folder.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
