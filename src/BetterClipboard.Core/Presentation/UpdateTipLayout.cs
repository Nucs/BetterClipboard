namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Where the panel's update tip opens around the button it points at, mirroring WinUI's <c>TeachingTipPlacementMode</c>
/// members the tip uses (the app maps each one to the framework's value).
/// </summary>
public enum UpdateTipSide
{
    /// <summary>Above the button, centered on it.</summary>
    Top,

    /// <summary>Above the button, extending to its left: the tail sits near the tip's right end.</summary>
    TopLeft,

    /// <summary>Above the button, extending to its right: the tail sits near the tip's left end.</summary>
    TopRight,

    /// <summary>Left of the button, extending downward: the tail sits near the tip's top, on its right side.</summary>
    LeftBottom,

    /// <summary>
    /// Right of the button, extending downward: the tail sits near the tip's top, on its left side. For a panel with no
    /// room above it and too little left of the button (the panel in the top-left corner of the screen): the tip then
    /// reaches over the header's last buttons and past the panel, and leaves the search box and the list in sight.
    /// </summary>
    RightBottom,

    /// <summary>Below the button, centered on it.</summary>
    Bottom,

    /// <summary>Below the button, extending to its left.</summary>
    BottomLeft,

    /// <summary>Below the button, extending to its right.</summary>
    BottomRight,
}

/// <summary>
/// The room around the button the update tip points at, in DIPs, measured to the edges of the monitor's work area.
/// </summary>
/// <param name="AboveDip">From the top of the work area to the button's top edge.</param>
/// <param name="BelowDip">From the button's bottom edge to the bottom of the work area.</param>
/// <param name="LeftDip">From the left edge of the work area to the button's left edge.</param>
/// <param name="RightDip">From the button's right edge to the right edge of the work area.</param>
/// <param name="TargetWidthDip">The button's width.</param>
/// <param name="TargetHeightDip">The button's height.</param>
/// <param name="PanelCenterIsLeft">
/// <see langword="true"/> when the panel's horizontal center lies left of the button's center (or at it): the tip then
/// prefers to extend leftward, over the panel, rather than over whatever lies beside the panel.
/// </param>
public readonly record struct UpdateTipRoom(
    double AboveDip,
    double BelowDip,
    double LeftDip,
    double RightDip,
    double TargetWidthDip,
    double TargetHeightDip,
    bool PanelCenterIsLeft);

/// <summary>
/// The update tip's side, and how tall its release-notes box is when "What is new" unfolds it.
/// </summary>
/// <param name="Side">Where the tip opens around its button.</param>
/// <param name="NotesHeightDip">The height of the notes box, in DIPs, between <see cref="UpdateTipLayout.NotesMinDip"/> and <see cref="UpdateTipLayout.NotesMaxDip"/>.</param>
public readonly record struct UpdateTipPlacement(UpdateTipSide Side, double NotesHeightDip)
{
    /// <summary>
    /// Whether the tip hangs below its tail (beside the button or below it): its notes box then unfolds downward, below
    /// the buttons, so the buttons stay where they were. Above the button the box unfolds upward, above the buttons.
    /// </summary>
    public bool OpensDownward => Side is UpdateTipSide.LeftBottom or UpdateTipSide.RightBottom or UpdateTipSide.Bottom or UpdateTipSide.BottomLeft or UpdateTipSide.BottomRight;
}

/// <summary>
/// Decides where the panel's update tip opens and how tall its notes box may grow, from the room around its button and
/// the height of the tip with its notes folded.
/// </summary>
/// <remarks>
/// <para>
/// <b>The owner's rules</b> (2026-12-10, CLAUDE.md §2.30): the tip opens above the panel, its tail on the update button
/// (or on the gear while the update button is hidden); with no room above it opens left of the button, over the
/// panel's title, and its notes unfold downward over the list. "What is new" unfolds a box of release notes that
/// scrolls, about 260 DIPs tall, and the tip grows away from its tail, so its three buttons stay under the mouse.
/// </para>
/// <para>
/// <b>With no room left of the button either</b> (a panel in the top-left corner of the screen) it opens right of the
/// button, hanging down the same way, and only then below the button. Decided by Claude after the live check of
/// 2026-12-10: below the button the tip covered the search box, the tabs and the first card, while right of the button
/// it covers the header's last buttons and whatever lies beside the panel, and the search box stays in sight (the
/// weekly tooltip before it never opened under the button for the same reason).
/// </para>
/// <para>
/// <b>The side is chosen as if the notes were unfolded at their least height</b> (<see cref="NotesMinDip"/>), so that
/// unfolding them never moves the tip to another side: a tip that jumped from above the panel to its left at a click
/// would put another button under the mouse. The notes then take whatever room that side has, up to
/// <see cref="NotesMaxDip"/>.
/// </para>
/// <para>
/// <b>Why the app decides instead of the framework.</b> The tip lives in a window of its own
/// (<c>ShouldConstrainToRootBounds</c> off), and WinUI then takes <c>PreferredPlacement</c> as given, checking no room
/// (microsoft-ui-xaml's <c>TeachingTip.cpp</c>, <c>DetermineEffectivePlacement</c>); the pin's tip learned the same
/// (CLAUDE.md §2.55).
/// </para>
/// <para>
/// <b>Geometry</b>, from WinUI 2.3.9's TeachingTip template and <c>TeachingTip.cpp</c>: the tip's outer grid is
/// <see cref="TipWidthDip"/> wide (the app overrides <c>TeachingTipMinWidth</c> and <c>TeachingTipMaxWidth</c>), with
/// a transparent band of <see cref="EdgeDip"/> on every side that holds the tail; the visible body inside it is
/// <see cref="BodyWidthDip"/> wide. The tail's center lies <see cref="TailInsetDip"/> from the outer grid's edge
/// (<c>MinimumTipEdgeToTailCenter</c>: 8 + 10 + a 16-DIP tail's half). Every check here measures the visible body,
/// so the transparent band may reach past the work area's edge while the body keeps <see cref="MarginDip"/> from it.
/// </para>
/// <para>Pure arithmetic in DIPs, unit-tested in <c>UpdateTipTests.cs</c>; the app measures the room and applies the answer.</para>
/// </remarks>
public static class UpdateTipLayout
{
    /// <summary>The tip's outer width: the body plus the transparent band that holds the tail on either side.</summary>
    public const double TipWidthDip = 416;

    /// <summary>The transparent band around the visible body (<c>TeachingTipTailShortSideLength</c>): the tail's depth.</summary>
    public const double EdgeDip = 8;

    /// <summary>The visible body's width.</summary>
    public const double BodyWidthDip = TipWidthDip - (2 * EdgeDip);

    /// <summary>From the outer grid's edge to the tail's center (<c>MinimumTipEdgeToTailCenter</c>).</summary>
    public const double TailInsetDip = 26;

    /// <summary>The width of the tip's content: the body less its 1-DIP border and the template's 12-DIP padding.</summary>
    public const double ContentWidthDip = BodyWidthDip - (2 * 1) - (2 * 12);

    /// <summary>The width of the title and the line under it: the content less the room the X button keeps (<c>TeachingTipTitleStackPanelMarginWithHeaderCloseButton</c>).</summary>
    public const double TitleWidthDip = ContentWidthDip - 28;

    /// <summary>The air kept between the visible body and the work area's edge.</summary>
    public const double MarginDip = 4;

    /// <summary>The notes box's height when the room allows (the owner's pick: "about 260 px tall").</summary>
    public const double NotesMaxDip = 260;

    /// <summary>The least height the notes box is given; the side is chosen so that at least this much fits.</summary>
    public const double NotesMinDip = 120;

    /// <summary>
    /// What the unfolded notes add besides their own box: the divider line (1), the padding under it (10) and the gap
    /// between the box and the buttons (12).
    /// </summary>
    public const double NotesChromeDip = 23;

    /// <summary>From the tail's center to the nearer edge of the visible body, along the side the tail is on.</summary>
    private const double TailToBodyEdgeDip = TailInsetDip - EdgeDip;

    /// <summary>
    /// Picks the side and the notes box's height.
    /// </summary>
    /// <param name="room">The room around the button.</param>
    /// <param name="collapsedBodyDip">
    /// The visible body's height with the notes folded: its border and padding, the title, the line under it, the gap
    /// before the content and the buttons.
    /// </param>
    /// <returns>
    /// Above the button when the body with the least notes box fits there, extending toward the panel when that side has
    /// the width; otherwise left of the button, hanging down; otherwise right of it, hanging down; otherwise below it;
    /// and when nothing fits, above or below, whichever has more room. The notes box takes the room on that side, within <see cref="NotesMinDip"/> and
    /// <see cref="NotesMaxDip"/>. Values that are not numbers count as no room.
    /// </returns>
    public static UpdateTipPlacement Choose(UpdateTipRoom room, double collapsedBodyDip)
    {
        double body = double.IsFinite(collapsedBodyDip) ? Math.Max(0, collapsedBodyDip) : 0;
        double above = Finite(room.AboveDip);
        double below = Finite(room.BelowDip);
        double left = Finite(room.LeftDip);
        double right = Finite(room.RightDip);
        double halfWidth = Finite(room.TargetWidthDip) / 2;
        double halfHeight = Finite(room.TargetHeightDip) / 2;

        // The body with its notes unfolded at their least height: what each side must hold, so unfolding never moves the tip.
        double leastUnfolded = body + NotesChromeDip + NotesMinDip;

        // Above or below the button the body keeps the tail's depth from the button and the margin from the screen's edge.
        double roomAbove = above - EdgeDip - MarginDip;
        if (roomAbove >= leastUnfolded)
        {
            return new UpdateTipPlacement(Horizontal(above: true, left + halfWidth, right + halfWidth, room.PanelCenterIsLeft), NotesFor(roomAbove, body));
        }

        // Beside the button the body's top lies a little above the button's center (the tail's inset less the band), and
        // it hangs down from there; its width needs the room on that side of the button. Left first: over the panel's
        // own title. Right only when the left lacks the width (a panel at the screen's left edge), before the tip would
        // go under the button and cover the search box.
        double roomDownFromTail = below + halfHeight + TailToBodyEdgeDip - MarginDip;
        if (roomDownFromTail >= leastUnfolded)
        {
            if (left - EdgeDip - MarginDip >= BodyWidthDip)
            {
                return new UpdateTipPlacement(UpdateTipSide.LeftBottom, NotesFor(roomDownFromTail, body));
            }

            if (right - EdgeDip - MarginDip >= BodyWidthDip)
            {
                return new UpdateTipPlacement(UpdateTipSide.RightBottom, NotesFor(roomDownFromTail, body));
            }
        }

        double roomBelow = below - EdgeDip - MarginDip;
        if (roomBelow >= leastUnfolded)
        {
            return new UpdateTipPlacement(Horizontal(above: false, left + halfWidth, right + halfWidth, room.PanelCenterIsLeft), NotesFor(roomBelow, body));
        }

        // Nothing holds the least notes box: the side with more room, where the notes box keeps its least height (the
        // framework does not move the tip, so part of it may then reach past the screen's edge, as WinUI's own fallback does).
        bool openAbove = roomAbove >= roomBelow;
        return new UpdateTipPlacement(Horizontal(openAbove, left + halfWidth, right + halfWidth, room.PanelCenterIsLeft), NotesMinDip);
    }

    /// <summary>
    /// Which of a row's three placements fits the room left and right of the button's center: extending toward the panel
    /// first, then centered, then extending the other way.
    /// </summary>
    /// <param name="above">The row: above the button, or below it.</param>
    /// <param name="leftOfCenterDip">The room from the work area's left edge to the button's center.</param>
    /// <param name="rightOfCenterDip">The room from the button's center to the work area's right edge.</param>
    /// <param name="panelCenterIsLeft">Whether the panel's center lies left of the button's center.</param>
    /// <returns>
    /// The first placement whose visible body keeps <see cref="MarginDip"/> from both edges; when none does (a work area
    /// narrower than the body), the one extending toward the side with more room.
    /// </returns>
    private static UpdateTipSide Horizontal(bool above, double leftOfCenterDip, double rightOfCenterDip, bool panelCenterIsLeft)
    {
        // A tip extending leftward reaches the body's width less the tail's inset to the left of the tail, and the inset
        // to the right; centered, half the body each way; extending rightward, the mirror image.
        bool leftwardFits = leftOfCenterDip >= BodyWidthDip - TailToBodyEdgeDip + MarginDip && rightOfCenterDip >= TailToBodyEdgeDip + MarginDip;
        bool centeredFits = leftOfCenterDip >= (BodyWidthDip / 2) + MarginDip && rightOfCenterDip >= (BodyWidthDip / 2) + MarginDip;
        bool rightwardFits = rightOfCenterDip >= BodyWidthDip - TailToBodyEdgeDip + MarginDip && leftOfCenterDip >= TailToBodyEdgeDip + MarginDip;

        UpdateTipSide leftward = above ? UpdateTipSide.TopLeft : UpdateTipSide.BottomLeft;
        UpdateTipSide centered = above ? UpdateTipSide.Top : UpdateTipSide.Bottom;
        UpdateTipSide rightward = above ? UpdateTipSide.TopRight : UpdateTipSide.BottomRight;

        // Toward the panel: over the panel's own header, not over another app's window beside it.
        if (panelCenterIsLeft ? leftwardFits : rightwardFits)
        {
            return panelCenterIsLeft ? leftward : rightward;
        }

        if (centeredFits)
        {
            return centered;
        }

        if (panelCenterIsLeft ? rightwardFits : leftwardFits)
        {
            return panelCenterIsLeft ? rightward : leftward;
        }

        return leftOfCenterDip >= rightOfCenterDip ? leftward : rightward;
    }

    /// <summary>The notes box's height for the room a side offers the body.</summary>
    /// <param name="roomDip">The height the body may take on that side.</param>
    /// <param name="collapsedBodyDip">The body's height with the notes folded.</param>
    /// <returns>The room the body leaves, less the notes' chrome, within <see cref="NotesMinDip"/> and <see cref="NotesMaxDip"/>.</returns>
    private static double NotesFor(double roomDip, double collapsedBodyDip) =>
        Math.Clamp(roomDip - collapsedBodyDip - NotesChromeDip, NotesMinDip, NotesMaxDip);

    /// <summary>A measured distance, or no room when it is not a number.</summary>
    /// <param name="value">The distance in DIPs; may be negative (a button outside the work area).</param>
    /// <returns>The value when finite; 0 otherwise.</returns>
    private static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
