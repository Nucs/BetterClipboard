namespace BetterClipboard.Core.Content;

/// <summary>Who read a payload that BetterClipboard only promised the clipboard, as far as Windows can tell.</summary>
public enum PayloadReader
{
    /// <summary>The program the paste goes into.</summary>
    Target,

    /// <summary>
    /// A program that opened the clipboard without a window, so Windows names nobody. It may well be the target (some
    /// terminals do that), so it counts as one, with a longer rest after it.
    /// </summary>
    Unknown,

    /// <summary>
    /// Another program: a clipboard manager that pays no attention to the privacy markers, a remote desktop session, the tools
    /// of a virtual machine. What it asked for is on the clipboard from then on, so the target's own reading of it no longer
    /// shows.
    /// </summary>
    Other,
}

/// <summary>One reading of a promised payload.</summary>
/// <param name="At">When, counted from the Ctrl+V; negative for a reading that came before it.</param>
/// <param name="Reader">Who read it.</param>
public readonly record struct PayloadRead(TimeSpan At, PayloadReader Reader);

/// <summary>
/// When the target of a paste has taken what it wants from the clipboard, so that the next payload of the same paste may take
/// its place (CLAUDE.md §2.94).
/// </summary>
/// <remarks>
/// <para>
/// Nothing tells a program that another one has finished pasting. A payload that is only promised (delayed rendering) comes
/// close: Windows asks for it when somebody reads it. A program that wants several formats asks for one after the other, and a
/// browser drops all of it when the clipboard changes in between, so every reading starts a rest.
/// </para>
/// <para>
/// Too short a wait gives the target the next payload in place of this one: a card is lost and another comes twice. Too long
/// a one only costs time, and only with a target that has no use for the payload. The limits lean to the first.
/// </para>
/// </remarks>
public static class PasteTakeRule
{
    /// <summary>The rest after a reading by the target: longer than a browser takes from one format to the next.</summary>
    public static readonly TimeSpan RestAfterTarget = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// The rest after a reading by a program Windows cannot name: if it was not the target, the target's own comes about now.
    /// </summary>
    public static readonly TimeSpan RestAfterUnknown = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The wait for a target whose reading cannot show any more, because somebody had read the payload before it: nearly every
    /// program reads while it handles the Ctrl+V, a browser a little later.
    /// </summary>
    public static readonly TimeSpan BlindWait = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// The wait for a target that asks for nothing: it has no use for such content (a text editor offered a picture), or a
    /// busy page has not come to the Ctrl+V yet, and nobody can tell which.
    /// </summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(800);

    /// <summary>The same for content of a class the target let pass before in this paste: it will do so again.</summary>
    public static readonly TimeSpan LimitAfterIgnored = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// When the wait ends, as things stand: to be asked again after every reading, which can only move it on.
    /// </summary>
    /// <param name="reads">The readings so far, in any order.</param>
    /// <param name="anythingUnread">Whether some of the payload is still only promised, so that a reading of it would show.</param>
    /// <param name="ignoredBefore">Whether the target let content of this class pass before in this paste.</param>
    /// <param name="takenAfter">
    /// How long after the Ctrl+V the target's thread had taken it: a target that was frozen until then is not counted as one
    /// that asks for nothing.
    /// </param>
    /// <returns>The end, counted from the Ctrl+V; it may have passed already.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reads"/> is <see langword="null"/>.</exception>
    public static TimeSpan EndOf(IReadOnlyList<PayloadRead> reads, bool anythingUnread, bool ignoredBefore, TimeSpan takenAfter)
    {
        ArgumentNullException.ThrowIfNull(reads);
        TimeSpan? rested = null;
        foreach (var read in reads)
        {
            // A reading before the Ctrl+V is no pasting (a program that looks at every copy), and another program's never is.
            if (read.At < TimeSpan.Zero || read.Reader == PayloadReader.Other)
            {
                continue;
            }

            var end = read.At + (read.Reader == PayloadReader.Target ? RestAfterTarget : RestAfterUnknown);
            if (rested is null || end > rested)
            {
                rested = end;
            }
        }

        return rested
            ?? takenAfter + (WasRead(reads, anythingUnread) ? BlindWait : ignoredBefore ? LimitAfterIgnored : Limit);
    }

    /// <summary>
    /// Whether the payload may count as taken once the wait has ended: <see langword="false"/> only when nobody asked for any
    /// of it, which is the one case in which the target surely did not paste it.
    /// </summary>
    /// <param name="reads">The readings.</param>
    /// <param name="anythingUnread">Whether some of the payload is still only promised.</param>
    /// <returns>Whether somebody read it, or could have done so unseen.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reads"/> is <see langword="null"/>.</exception>
    public static bool WasRead(IReadOnlyList<PayloadRead> reads, bool anythingUnread)
    {
        ArgumentNullException.ThrowIfNull(reads);
        return reads.Count > 0 || !anythingUnread;
    }
}
