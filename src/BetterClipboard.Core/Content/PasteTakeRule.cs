namespace BetterClipboard.Core.Content;

/// <summary>Who read a payload that BetterClipboard only promised the clipboard, as far as Windows can tell.</summary>
public enum PayloadReader
{
    /// <summary>The program the paste goes into.</summary>
    Target,

    /// <summary>
    /// A program that opened the clipboard without a window, so Windows names nobody: Edge and Chrome do, every program built
    /// on them, and PowerShell in a console. It counts as the target, with a longer rest after it.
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
/// <param name="IsPlainText">Whether plain text was read.</param>
public readonly record struct PayloadRead(TimeSpan At, PayloadReader Reader, bool IsPlainText = false)
{
    /// <summary>
    /// Whether it may be the paste: not a reading before the Ctrl+V (a program that looks at every copy), and never another
    /// program's.
    /// </summary>
    public bool IsPaste => At >= TimeSpan.Zero && Reader != PayloadReader.Other;

    /// <summary>
    /// Whether it may be no more than a browser's own look: Edge reads plain text right when it gets the Ctrl+V, before its page
    /// has the key, and the page's own reading of the text no longer shows after that. Files, pictures and HTML only the page
    /// asks for.
    /// </summary>
    public bool MayBeALook => IsPaste && Reader == PayloadReader.Unknown && IsPlainText;
}

/// <summary>How long a paste of several cards waits for the target to take one payload (<see cref="TargetHabits.PatienceFor"/>).</summary>
/// <param name="Limit">The wait for a target that asks for nothing.</param>
/// <param name="AfterALook">The rest after a reading that may be no more than a look (<see cref="PayloadRead.MayBeALook"/>).</param>
/// <param name="Blind">
/// The wait when the target's reading cannot show any more (<see cref="PayloadReadings.WasTaken"/> says nothing). As long as the
/// rest after a look where a look may be what hides it: Edge's comes before the Ctrl+V at times.
/// </param>
public readonly record struct PastePatience(TimeSpan Limit, TimeSpan AfterALook, TimeSpan Blind);

/// <summary>What was read of one promised payload.</summary>
/// <param name="Reads">The readings so far, in any order.</param>
/// <param name="AnythingUnread">Whether some of the payload is still only promised, so that a reading of it would show.</param>
public sealed record PayloadReadings(IReadOnlyList<PayloadRead> Reads, bool AnythingUnread)
{
    /// <summary>
    /// Whether the target took it: <see langword="false"/> only when nobody asked for any of it, <see langword="null"/> when
    /// somebody else's reading may hide the target's own.
    /// </summary>
    public bool? WasTaken => Reads.Any(read => read.IsPaste) ? true : Reads.Count == 0 && AnythingUnread ? false : null;
}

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
/// <para>
/// Measured on a virtual machine whose host was overloaded (2026-12-25): Notepad, Paint, Explorer, Edge, a rich edit box and
/// OLE's own reader ask for their first format 30 to 70 ms after the Ctrl+V, Edge for the second one 60 to 80 ms later. A page
/// of Edge's that is busy for a second asks a second later, but Edge itself still looks at the text at once.
/// </para>
/// </remarks>
public static class PasteTakeRule
{
    /// <summary>The rest after a reading by the target: such programs read all they want in one go.</summary>
    public static readonly TimeSpan RestAfterTarget = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// The rest after a reading by a program Windows cannot name: longer than a browser takes from one format to the next. If it
    /// was not the target, the target's own comes about now.
    /// </summary>
    public static readonly TimeSpan RestAfterUnknown = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The rest after a browser's look at a text (<see cref="PayloadRead.MayBeALook"/>): its page may be at work, on the files or
    /// pictures it got before or on a long chat, and pastes the text when it is done, unseen. The text is lost without a word when
    /// the next payload comes first, for a browser gives its page nothing of a clipboard that has changed since the key. Only a
    /// text with something behind it costs this time.
    /// </summary>
    public static readonly TimeSpan RestOfAPageAtWork = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// The wait for a target whose reading cannot show any more, because somebody had read the payload before it, or because the
    /// payload is an ordinary copy: nearly every program reads while it handles the Ctrl+V, a browser a little later. Not for a text
    /// in a browser, whose page may be at work (<see cref="RestOfAPageAtWork"/>).
    /// </summary>
    public static readonly TimeSpan BlindWait = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// The wait for a target that asks for nothing and of which nothing is known yet: it has no use for such content (a text
    /// editor offered a picture), or it is busy, and nobody can tell which.
    /// </summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(800);

    /// <summary>
    /// The wait for a target that will take the content, only later (<see cref="TargetHabits"/>): a chat draws the previews of
    /// the pictures it got a moment ago.
    /// </summary>
    public static readonly TimeSpan LimitWhenBusy = TimeSpan.FromSeconds(3);

    /// <summary>The wait for content of a class the target let pass before in this paste: it will do so again.</summary>
    public static readonly TimeSpan LimitAfterIgnored = TimeSpan.FromMilliseconds(250);

    /// <summary>The time in which a program takes a V when it and the PC have time for it: 5 to 60 ms were measured.</summary>
    private static readonly TimeSpan QuickTake = TimeSpan.FromMilliseconds(50);

    /// <summary>How many times as long the waits become at most.</summary>
    private const double SlowestPace = 5;

    /// <summary>What a wait does not grow beyond; one that is longer by itself stays as it is.</summary>
    private static readonly TimeSpan LongestPaced = TimeSpan.FromSeconds(4);

    /// <summary>
    /// A wait at the pace of the target. How long it took to take the V tells how busy it, or the whole PC, is right now, and
    /// what comes after the V takes as many times longer: on an overloaded PC a window that took its V after 242 ms, and one
    /// that took it after 766, asked for their first payload only when the next was there already, and that card was lost.
    /// </summary>
    /// <param name="wait">The wait on a PC that has time.</param>
    /// <param name="takenAfter">How long after the Ctrl+V the target's thread had taken it.</param>
    /// <returns>The wait, up to five times as long, but not made longer than four seconds.</returns>
    public static TimeSpan AtThePace(TimeSpan wait, TimeSpan takenAfter)
    {
        var paced = wait * Math.Clamp(takenAfter / QuickTake, 1, SlowestPace);
        return paced <= LongestPaced ? paced : wait > LongestPaced ? wait : LongestPaced;
    }

    /// <summary>
    /// When the wait ends, as things stand: to be asked again after every reading, which can only move it on.
    /// </summary>
    /// <param name="readings">The readings so far.</param>
    /// <param name="patience">How patient the wait is (<see cref="TargetHabits.PatienceFor"/>).</param>
    /// <param name="takenAfter">
    /// How long after the Ctrl+V the target's thread had taken it: a target that was frozen until then is not counted as one
    /// that asks for nothing, and one that took long gets more time (<see cref="AtThePace"/>).
    /// </param>
    /// <returns>The end, counted from the Ctrl+V; it may have passed already.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="readings"/> is <see langword="null"/>.</exception>
    public static TimeSpan EndOf(PayloadReadings readings, PastePatience patience, TimeSpan takenAfter)
    {
        ArgumentNullException.ThrowIfNull(readings);

        // Once something was read that only the page asks for, a look before it says nothing more.
        bool onlyLooks = !readings.Reads.Any(read => read is { IsPaste: true, MayBeALook: false });
        TimeSpan? rested = null;
        foreach (var read in readings.Reads.Where(read => read.IsPaste))
        {
            var rest = AtThePace(read.Reader == PayloadReader.Target ? RestAfterTarget : onlyLooks ? patience.AfterALook : RestAfterUnknown, takenAfter);
            if (rested is null || read.At + rest > rested)
            {
                rested = read.At + rest;
            }
        }

        return rested ?? takenAfter + AtThePace(readings.WasTaken is null ? patience.Blind : patience.Limit, takenAfter);
    }
}

/// <summary>
/// What a target has shown while the payloads of a paste of several cards came one after the other, and so how patient the next
/// wait for it is (CLAUDE.md §2.94).
/// </summary>
/// <remarks>
/// A target that asks for nothing is not interested or busy. Taken for uninterested while it is busy, it later pastes the next
/// payload in place of this one, and again when that one's own turn comes: a page that was busy for 1.5 s with the pictures it
/// had got lost two of five payloads so, and had another three times. Taken for busy while it is not interested, it only costs
/// the user time. So a target gets patience once it has shown that it takes such content. A browser gets it from the first payload
/// on, for its window has the keys long before its page looks at them, and the page of a long chat needs seconds for every key;
/// only one that has let something pass, and taken nothing, is a field with no use for more. For the same reason every text gets a
/// browser's page more time after the browser's own look at it, for the page's reading of the text does not show; and as much when
/// that look came before the Ctrl+V, or another program reads every copy. Of a terminal there is nothing to learn: it gets nothing but
/// text (<see cref="PasteStep.CommandLine"/>), has a use for all of it, and comes for it at once or not at all; and what it does not come
/// for ends the paste (<see cref="PasteSequence.RunAsync"/>).
/// </remarks>
/// <param name="isBrowser">Whether the paste goes into a browser, or into a program built on one.</param>
/// <param name="isTerminal">Whether it goes into a terminal, as text.</param>
public sealed class TargetHabits(bool isBrowser, bool isTerminal = false)
{
    /// <summary>What became of the last payload of each class that could be told: taken or let pass.</summary>
    private readonly Dictionary<PasteOffer, bool> taken = [];

    /// <summary>Whether a browser's page has taken anything: it is one that handles pastes, only maybe later.</summary>
    private bool pageTakes;

    /// <summary>How patient the wait for the next payload is.</summary>
    /// <param name="offer">The payload's class.</param>
    /// <returns>
    /// The patience. For a terminal never the long one: when it does not come it asks the user something, and the key they answer with is
    /// held back for as long as this waits.
    /// </returns>
    public PastePatience PatienceFor(PasteOffer offer) => new(
        isTerminal ? PasteTakeRule.Limit
            : taken.TryGetValue(offer, out bool before) ? before ? PasteTakeRule.LimitWhenBusy : PasteTakeRule.LimitAfterIgnored
            : pageTakes || (isBrowser && taken.Count == 0) ? PasteTakeRule.LimitWhenBusy : PasteTakeRule.Limit,
        isBrowser ? PasteTakeRule.RestOfAPageAtWork : PasteTakeRule.RestAfterUnknown,
        isBrowser && offer.HasFlag(PasteOffer.Text) ? PasteTakeRule.RestOfAPageAtWork : PasteTakeRule.BlindWait);

    /// <summary>Notes what became of a payload. One whose reading could not be seen changes nothing.</summary>
    /// <param name="offer">The payload's class.</param>
    /// <param name="readings">What was read of it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="readings"/> is <see langword="null"/>.</exception>
    public void Note(PasteOffer offer, PayloadReadings readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        if (readings.WasTaken is { } was)
        {
            taken[offer] = was;
            pageTakes |= isBrowser && was;
        }
    }
}
