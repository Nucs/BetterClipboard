namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One press of the mouse on a card, followed until the drag it may become is over (CLAUDE.md §2.94): when it became a drag,
/// how far it went, and whether the user still holds the cards.
/// </summary>
/// <remarks>
/// <para>
/// <b>Fed with looks at the mouse</b>, a few dozen a second, not with the list's own pointer events: those end at the edge of
/// the panel's window, so a press near that edge, or a quick hand, would leave the panel without ever becoming a drag.
/// </para>
/// <para>One thread; the panel's.</para>
/// </remarks>
public sealed class CardDragTrack
{
    /// <summary>Where the mouse was at the press, in pixels of the screen.</summary>
    private readonly int startX;

    /// <summary>Where the mouse was at the press, in pixels of the screen.</summary>
    private readonly int startY;

    /// <summary>Pixels of the screen per device-independent pixel.</summary>
    private readonly double scale;

    /// <summary>Begins with the press.</summary>
    /// <param name="x">The mouse's place on the screen, in pixels.</param>
    /// <param name="y">The mouse's place on the screen, in pixels.</param>
    /// <param name="scale">
    /// The scale of the panel's monitor (1.5 at 150 %), so that the hand may slip by the same way on every screen; anything
    /// that is not above 0 counts as 100 %.
    /// </param>
    public CardDragTrack(int x, int y, double scale)
    {
        startX = x;
        startY = y;
        this.scale = scale > 0 ? scale : 1;
    }

    /// <summary>Whether the press has become a drag; it stays one, also when the mouse comes back to where it began.</summary>
    public bool IsDrag { get; private set; }

    /// <summary>
    /// Whether the button of the press was still down at the last look. Once it came up it stays so: a later press, while the
    /// program the cards were dropped on still works, is another one.
    /// </summary>
    public bool IsHeld { get; private set; } = true;

    /// <summary>
    /// The farthest the mouse was from the press on either axis while the button was down, in device-independent pixels
    /// (<see cref="CardDrag.EndOf"/>).
    /// </summary>
    public double Farthest { get; private set; }

    /// <summary>Takes a look at the mouse.</summary>
    /// <param name="x">Its place on the screen, in pixels.</param>
    /// <param name="y">Its place on the screen, in pixels.</param>
    /// <param name="buttonDown">Whether the button of the press is down.</param>
    /// <returns><see langword="true"/> for the one look at which the press becomes a drag.</returns>
    public bool Look(int x, int y, bool buttonDown)
    {
        // A place seen with the button up is not part of the drag: the mouse has gone on since.
        IsHeld &= buttonDown;
        if (!IsHeld)
        {
            return false;
        }

        double right = (x - startX) / scale;
        double down = (y - startY) / scale;
        Farthest = Math.Max(Farthest, Math.Max(Math.Abs(right), Math.Abs(down)));
        if (IsDrag || !CardDrag.Starts(right, down))
        {
            return false;
        }

        IsDrag = true;
        return true;
    }
}
