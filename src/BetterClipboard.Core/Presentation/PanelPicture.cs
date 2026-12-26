namespace BetterClipboard.Core.Presentation;

/// <summary>What a summon waits for before the panel may be seen (<see cref="PanelPicture.WaitBeforeShowing"/>).</summary>
public enum PictureWait
{
    /// <summary>Nothing: the panel's window holds a finished picture at the size it is about to have. Nearly every summon.</summary>
    None,

    /// <summary>
    /// A few rendered frames: the panel was drawn, but has changed since. At another size Windows would show that picture stretched; and with
    /// the cards elsewhere they would be seen to jump.
    /// </summary>
    Frames,

    /// <summary>The panel's content, then a few rendered frames: the window has never been drawn and would show empty.</summary>
    LoadAndFrames,
}

/// <summary>
/// Whether the panel can be shown at once or has to be drawn first (CLAUDE.md §2.27). Its window is kept shown but cloaked
/// between uses, so a summon normally only reveals a finished picture; revealed any sooner it is an empty white panel.
/// </summary>
/// <remarks>
/// Pure, so the rule is unit-tested; <c>ClipboardFlyout.PresentAsync</c> asks it with the window's state and does the waiting,
/// with an upper limit for each step.
/// </remarks>
public static class PanelPicture
{
    /// <summary>Decides what a summon waits for before it reveals the panel's window.</summary>
    /// <param name="isShown">Whether the window is shown already, cloaked or not (it was made so by the warm-up or an earlier summon).</param>
    /// <param name="isDrawn">Whether the window has ever finished drawing its content.</param>
    /// <param name="isOutdated">
    /// Whether what it was drawn with last is not the panel any more: this summon gives it another size, or its cards moved a moment ago.
    /// </param>
    /// <returns>What to wait for.</returns>
    public static PictureWait WaitBeforeShowing(bool isShown, bool isDrawn, bool isOutdated) =>
        // Shown is not drawn: the warm-up shows the cloaked window first and draws into it over the next few hundred milliseconds.
        !isShown || !isDrawn ? PictureWait.LoadAndFrames
        : isOutdated ? PictureWait.Frames
        : PictureWait.None;
}
