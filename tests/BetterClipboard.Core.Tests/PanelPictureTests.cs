using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// <see cref="PanelPicture"/>: a summon reveals the panel at once whenever it holds a finished picture, and waits for one
/// whenever it does not. Found beside the two panels of 2026-12-23: a Win+V a moment after the panel was built, while the
/// warm-up was still drawing it, showed an empty panel for half a second in a test desktop.
/// </summary>
public sealed class PanelPictureTests
{
    /// <summary>The usual summon: shown (cloaked), drawn, the same size. Any wait here would slow every Win+V.</summary>
    [Fact]
    public void ADrawnPanelAtItsSize_ShowsAtOnce() =>
        Assert.Equal(PictureWait.None, PanelPicture.WaitBeforeShowing(isShown: true, isDrawn: true, sizeChanged: false));

    /// <summary>Another size (a screen with another scale, the groups column): only the new layout has to be drawn.</summary>
    [Fact]
    public void ADrawnPanelAtAnotherSize_WaitsForFramesOnly() =>
        Assert.Equal(PictureWait.Frames, PanelPicture.WaitBeforeShowing(isShown: true, isDrawn: true, sizeChanged: true));

    /// <summary>A summon before the warm-up: the window was never shown, so its content has to load first.</summary>
    /// <param name="sizeChanged">Whether the size changes too; it makes no difference.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APanelNeverShown_WaitsForItsContent(bool sizeChanged) =>
        Assert.Equal(PictureWait.LoadAndFrames, PanelPicture.WaitBeforeShowing(isShown: false, isDrawn: false, sizeChanged));

    /// <summary>
    /// A summon while the warm-up still draws: the warm-up has shown the window, cloaked, so "shown" says nothing about a
    /// picture. The old rule looked only at that and revealed the empty window.
    /// </summary>
    /// <param name="sizeChanged">Whether the size changes too; it makes no difference.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APanelTheWarmUpStillDraws_WaitsForItsContent(bool sizeChanged) =>
        Assert.Equal(PictureWait.LoadAndFrames, PanelPicture.WaitBeforeShowing(isShown: true, isDrawn: false, sizeChanged));

    /// <summary>A window that was drawn once and hidden since (it renders nothing while hidden) has to draw again.</summary>
    [Fact]
    public void APanelHiddenSince_WaitsForItsContent() =>
        Assert.Equal(PictureWait.LoadAndFrames, PanelPicture.WaitBeforeShowing(isShown: false, isDrawn: true, sizeChanged: false));
}
