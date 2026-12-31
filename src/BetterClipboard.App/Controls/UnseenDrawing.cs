using BetterClipboard.App.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace BetterClipboard.App.Controls;

/// <summary>
/// Has WinUI draw something before anybody sees it (CLAUDE.md §2.96): what takes another one's place in the What's new window, a page or
/// a picture, first stands in the window as good as invisible, until its pictures are on the screen.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why in the window.</b> WinUI brings a picture onto the screen only once it is in one, some frames later, also a picture that is
/// decoded already. What is shown at once has empty places meanwhile: in the What's new window its bare violet ground stood there for a
/// tenth to a quarter of a second, whenever a picture or a version was shown for the first time (filmed on 2026-12-31).
/// </para>
/// <para>
/// What is drawn stays drawn when it is moved to another place of the same window within one turn of the dispatcher. UI thread only.
/// </para>
/// </remarks>
internal static class UnseenDrawing
{
    /// <summary>The opacity of what is to be drawn but not seen: at none at all WinUI would leave the drawing for later.</summary>
    private const float AsGoodAsInvisible = 0.004f;

    /// <summary>
    /// What WinUI gets to bring pictures onto the screen once they are decoded, beside three frames: a screen with 240 frames a second has
    /// three of them before anything is copied. Two frames were enough on a slow test desktop; what is seen meanwhile is the predecessor.
    /// </summary>
    private static readonly TimeSpan DrawTime = TimeSpan.FromMilliseconds(80);

    /// <summary>Hides an element so that it is drawn all the same. Ends a fade it may be in.</summary>
    /// <param name="element">The element, on its way into the window or in it.</param>
    public static void Hide(UIElement element) => SetOpacity(element, AsGoodAsInvisible);

    /// <summary>Shows it at once. A fade that begins at nothing does the same more softly, and needs no call of this.</summary>
    /// <param name="element">The element.</param>
    public static void Show(UIElement element) => SetOpacity(element, 1);

    /// <summary>Waits until an element in the window is drawn, its pictures included.</summary>
    /// <param name="pictures">Completes once its pictures are decoded and given to it.</param>
    /// <param name="patience">
    /// The longest to wait for them, and again for the frames: a slow disk must not keep back the rest for good, and a minimized window has no
    /// frames.
    /// </param>
    /// <returns>A task that completes then, or when the patience is over. Never faults, as long as <paramref name="pictures"/> does not.</returns>
    public static async Task DrawnAsync(Task pictures, TimeSpan patience)
    {
        await Task.WhenAny(pictures, Task.Delay(patience)).ConfigureAwait(true);
        await Task.WhenAll(ClipboardFlyout.RenderedFramesAsync(3, patience), Task.Delay(DrawTime)).ConfigureAwait(true);
    }

    /// <summary>Sets how much of an element is seen, whatever fade it may be in.</summary>
    /// <param name="element">The element.</param>
    /// <param name="opacity">0 to 1.</param>
    private static void SetOpacity(UIElement element, float opacity)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = opacity;
    }
}
