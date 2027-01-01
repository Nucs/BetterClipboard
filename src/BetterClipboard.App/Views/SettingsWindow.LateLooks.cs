using BetterClipboard.App.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings › Panel's looks (CLAUDE.md §2.87, §2.73, §2.92) are made after the window shows: their seven areas of circles, examples and
/// small panels are a good part of all that the page draws, and nobody sees them in its first screen.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> On a test desktop without a graphics card, Settings took 1.6 s from the click on the gear to a drawn page with them,
/// 1.2 s with them after it, and 1.2 s before they existed (medians of eight each, 2026-12-24).
/// </para>
/// <para>
/// <b>Until they are all there, the page is shorter</b>, and what stands below them stands higher than it will. So whoever needs a
/// place or a text of the page makes all of them first (<see cref="MakeAllLooks"/>): the way to a setting (<see cref="GoTo"/>), the
/// search (<see cref="BuildSearchIndex"/>), the first scroll (<see cref="Scroller_ViewChanged"/>) and the first key, whatever it does
/// (<see cref="Root_PreviewKeyDown"/>). Forgotten there, the page would stop at the wrong setting, or a search miss one, for
/// whoever is quicker than the window, and for nobody else.
/// </para>
/// <para>
/// One area per frame, not all at once: between two of them the window hears the keyboard and the mouse.
/// </para>
/// </remarks>
public sealed partial class SettingsWindow
{
    /// <summary>The window's own frames before the first area: the one that is being drawn at the first event, and one on screen.</summary>
    private const int FramesBefore = 2;

    /// <summary>The areas' places in page order: every <see cref="LateContent"/> of the page, since one that is not here stays empty.</summary>
    private LateContent[] lateLooks = [];

    /// <summary>How many of <see cref="lateLooks"/> are made.</summary>
    private int looksMade;

    /// <summary>The frames that began since the window's content was there, as far as <see cref="FramesBefore"/> needs them.</summary>
    private int framesSeen;

    /// <summary>Has the areas made once the window has drawn itself (from the constructor).</summary>
    private void InitializeLooks()
    {
        lateLooks = [CopyArea, AddedArea, ContentArea, LinesArea, TitlesArea, SearchBoxArea, BottomBarArea];
        Root.Loaded += Root_LoadedForLooks;
    }

    /// <summary>Stops making them (window closing): the frames' event is static and would keep the closed window in memory.</summary>
    private void CloseLooks()
    {
        Root.Loaded -= Root_LoadedForLooks;
        CompositionTarget.Rendering -= Looks_Rendering;
    }

    /// <summary>The window's content is there and about to be drawn: its frames count from now on.</summary>
    /// <param name="sender">The window's root element.</param>
    /// <param name="e">Nothing.</param>
    private void Root_LoadedForLooks(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= Root_LoadedForLooks;
        CompositionTarget.Rendering += Looks_Rendering;
    }

    /// <summary>
    /// A frame begins: from the third one on it brings one area more. The handler goes once there is none left, since XAML draws
    /// frame after frame for as long as anybody listens.
    /// </summary>
    /// <param name="sender">Nothing.</param>
    /// <param name="e">The frame's time.</param>
    private void Looks_Rendering(object? sender, object e) => UiCallbacks.Run(() =>
    {
        if (framesSeen < FramesBefore)
        {
            framesSeen++;
            return;
        }

        if (closed || !MakeNextLook())
        {
            CompositionTarget.Rendering -= Looks_Rendering;
        }
    });

    /// <summary>Makes the next area; the layout that follows brings it onto the page.</summary>
    /// <returns><see langword="false"/> when all were made already.</returns>
    private bool MakeNextLook()
    {
        if (looksMade == lateLooks.Length)
        {
            return false;
        }

        lateLooks[looksMade++].Make(ViewModel);
        return true;
    }

    /// <summary>
    /// Makes the areas that are not there yet, all at once, and lays the page out: from here on every place on it is where it stays,
    /// and every text of it can be read. Costs nothing once they are there.
    /// </summary>
    private void MakeAllLooks()
    {
        if (!MakeNextLook())
        {
            return;
        }

        CompositionTarget.Rendering -= Looks_Rendering;
        while (MakeNextLook())
        {
        }

        Scroller.UpdateLayout();
    }
}
