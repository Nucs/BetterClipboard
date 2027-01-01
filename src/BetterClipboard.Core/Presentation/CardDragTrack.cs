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
    /// <summary>
    /// The longest gap between two looks that still sees every way of the hand: more than the panel's own rhythm (15 ms) by enough
    /// for a busy moment. After a longer one the end of the press was not seen.
    /// </summary>
    private static readonly TimeSpan BlindGap = TimeSpan.FromMilliseconds(50);

    /// <summary>When the press was made.</summary>
    private readonly TimeSpan start;

    /// <summary>When the last look with the button down was; the press itself at first.</summary>
    private TimeSpan seen;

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
    /// <param name="at">The moment, on any clock that only goes forward; the looks tell theirs on the same one.</param>
    public CardDragTrack(int x, int y, double scale, TimeSpan at)
    {
        start = seen = at;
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
    /// How long the button was down, up to the last look: once it came up, to the look that found it so, so rather too long than
    /// too short.
    /// </summary>
    public TimeSpan Lasted { get; private set; }

    /// <summary>
    /// The farthest the mouse was from the press on either axis while the button was down, in device-independent pixels
    /// (<see cref="CardDrag.EndOf"/>).
    /// </summary>
    /// <remarks>
    /// When nobody looked while the button came up, also as far as the mouse is then: the first drag after a start keeps the panel's
    /// thread busy for half a second, and of a flick over 30 pixels only the beginning was seen, so that its card was pasted (found
    /// in the QA of 2026-12-25).
    /// </remarks>
    public double Farthest { get; private set; }

    /// <summary>
    /// Whether nobody looked while the button came up, for the panel's thread was busy: then the place at which the mouse was found with the button up is the
    /// nearest to where the cards were let go that anybody knows (CLAUDE.md §2.95).
    /// </summary>
    public bool EndedUnseen { get; private set; }

    /// <summary>How long ago the button was found up.</summary>
    /// <param name="now">The present moment, on the clock of the press.</param>
    /// <returns>The time; zero while it is down.</returns>
    public TimeSpan SinceUp(TimeSpan now) => IsHeld ? TimeSpan.Zero : now - start - Lasted;

    /// <summary>Takes a look at the mouse.</summary>
    /// <param name="x">Its place on the screen, in pixels.</param>
    /// <param name="y">Its place on the screen, in pixels.</param>
    /// <param name="buttonDown">Whether the button of the press is down.</param>
    /// <param name="at">The moment, on the clock of the press.</param>
    /// <returns><see langword="true"/> for the one look at which the press becomes a drag.</returns>
    public bool Look(int x, int y, bool buttonDown, TimeSpan at)
    {
        double right = (x - startX) / scale;
        double down = (y - startY) / scale;
        bool wasHeld = IsHeld;
        IsHeld &= buttonDown;
        if (wasHeld)
        {
            Lasted = at - start;
        }

        // A place seen with the button up is not part of the drag: the mouse has gone on since. Unless the looks before it stayed
        // away: then it is the nearest to the end of the press that anybody knows.
        if (IsHeld || (wasHeld && at - seen > BlindGap))
        {
            EndedUnseen = !IsHeld;
            Farthest = Math.Max(Farthest, Math.Max(Math.Abs(right), Math.Abs(down)));
        }

        if (!IsHeld)
        {
            return false;
        }

        seen = at;
        if (IsDrag || !CardDrag.Starts(right, down))
        {
            return false;
        }

        IsDrag = true;
        return true;
    }
}
