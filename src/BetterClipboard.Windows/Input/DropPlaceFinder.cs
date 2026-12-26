using System.Diagnostics;
using BetterClipboard.Core.Presentation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>A place on the screen that takes cards by a paste, because its program takes no drop there (CLAUDE.md §2.95).</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Window">The top-level window it lies in, which the paste goes to; a dialog itself, not the window it belongs to.</param>
/// <param name="Control">The window that is the place, or the one that draws it.</param>
/// <param name="Area">Where it is, in pixels of the screen, as far as the windows around it leave it in sight.</param>
public sealed record DropPlace(DropPlaceKind Kind, nint Window, nint Control, ScreenRect Area)
{
    /// <summary>The narrowest part between two buttons that a click is trusted to hit, in pixels.</summary>
    private const int Room = 12;

    /// <summary>How far a click stays away from a button beside it, in pixels.</summary>
    private const int Rim = 4;

    /// <summary>
    /// What lies on the place and takes a click for itself (<see cref="DrawnField.Buttons"/>). Cards let go on one are meant for the place all the same.
    /// </summary>
    public IReadOnlyList<ScreenRect> Buttons { get; init; } = [];

    /// <summary>
    /// Whether the window draws it, and accessibility told of it (<see cref="DrawnFields"/>). Such a field hears of a click later than its window does, and has to be waited for before
    /// anything is typed into it (<see cref="FieldKeyboard"/>).
    /// </summary>
    public bool IsDrawn { get; init; }

    /// <summary>Whether nothing but the pointer's shape told that text goes there (<see cref="DropPlaceFinder.ByPointerShape"/>); for the log.</summary>
    public bool IsToldByPointer { get; init; }

    /// <summary>
    /// Where the click has to go for cards let go at a point: there, unless one of the <see cref="Buttons"/> would take it. Then to the nearest point of the widest
    /// part of that row without one: in File Explorer's address bar that opens the path for typing, wherever on it the cards were let go.
    /// </summary>
    /// <param name="at">Where the cards are.</param>
    /// <returns>The point; <see langword="null"/> when buttons leave no room for a click.</returns>
    public ScreenPoint? Aim(ScreenPoint at)
    {
        if (!Buttons.Any(button => button.Contains(at)))
        {
            return at;
        }

        int from = Area.Left;
        var widest = default((int Left, int Right));
        foreach (var (left, right) in Buttons.Where(button => button.Top <= at.Y && at.Y < button.Bottom).OrderBy(button => button.Left).Select(button => (button.Left, button.Right))
            .Append((Area.Right, Area.Right)))
        {
            if (left - from > widest.Right - widest.Left)
            {
                widest = (from, left);
            }

            from = Math.Max(from, right);
        }

        return widest.Right - widest.Left < Room ? null : new ScreenPoint(Math.Clamp(at.X, widest.Left + Rim, widest.Right - 1 - Rim), at.Y);
    }
}

/// <summary>
/// Looks for places that take a paste but no drop under the cards in the user's hand (CLAUDE.md §2.95), a few dozen times a second for as
/// long as the drag lasts.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing is guessed from what the drag does.</b> Windows tells nobody but the program under the pointer whether a drop would be taken; the
/// pointer keeps its arrow, and the "no" beside the cards is part of a picture. So the window itself is asked what it is, by its class, its answer
/// to a dialog's question, and whether it is registered for drops (<see cref="TraitsOf(nint)"/>). Those were read from real programs with
/// <c>tools/probes/drop_paste_lab</c>.
/// </para>
/// <para>
/// <b>Not where the paste could not go</b>: windows of BetterClipboard's own, those of programs that run as administrator while BetterClipboard
/// does not, from which Windows keeps drops and keys alike, and those that wait behind a dialog of their own.
/// </para>
/// <para>
/// <b>A window is asked once a drag.</b> A look costs a few calls into Windows then. One that does not answer, for its program is busy or hangs, holds the panel's
/// thread for <see cref="AnswerTime"/> and is asked again at the next looks, but only so often (<see cref="Questions"/>).
/// </para>
/// <para>One object belongs to one drag; the panel's thread only.</para>
/// </remarks>
public sealed class DropPlaceFinder
{
    /// <summary>How long a window may take to say what it is, in milliseconds; one that is asked answers in a tenth of one.</summary>
    private const uint AnswerTime = 50;

    /// <summary>
    /// How often a window is asked that does not answer in time. A program may be busy just when cards come over it, with those very cards; taken at its silence once, its
    /// field would be none for the whole drag.
    /// </summary>
    private const int Questions = 3;

    /// <summary>
    /// How long after a real move of the mouse the pointer's shape is believed. Without one it may be anything: the Settings app showed the text pointer of its search box at its
    /// bare edge, 42 ms after a drag, and Notepad the drag's own over its search box, both until the mouse moved; a move put them right within a few milliseconds.
    /// </summary>
    private static readonly TimeSpan ShapeTime = TimeSpan.FromMilliseconds(35);

    /// <summary>
    /// How long a place is still looked for once the cards are let go: a program shows its own pointer again as soon as it hears of the mouse, a few milliseconds after the drag,
    /// and the pointer has to prove itself then (<see cref="ByPointerShape"/>).
    /// </summary>
    private static readonly TimeSpan PlacePatience = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The same while a window still owes the answer where its fields are, because a quick hand has only just come over it. File Explorer owes it for a few hundredths of a second,
    /// and for more than half a second while it searches. The panel comes back only then when there was no field; a window that has answered is not waited for.
    /// </summary>
    private static readonly TimeSpan AnswerPatience = TimeSpan.FromSeconds(1);

    /// <summary>From one of these looks to the next.</summary>
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(10);

    /// <summary>How far the pointer may slip after the cards were let go, in pixels, and its shape still speaks for the spot.</summary>
    private const int PointerSlip = 6;

    /// <summary>
    /// What each innermost window was found to be. Where XAML draws, that is a field for text in any case, and the window that draws it
    /// is noted: whether there is one at the pointer is asked at every look.
    /// </summary>
    private readonly Dictionary<nint, (DropPlaceKind Kind, nint DrawnBy)> kinds = [];

    /// <summary>How often each window was asked that has not answered yet.</summary>
    private readonly Dictionary<nint, int> silences = [];

    /// <summary>Whether a paste may go to each top-level window.</summary>
    private readonly Dictionary<nint, bool> open = [];

    /// <summary>Whether a kind of place is of use for the cards of this drag.</summary>
    private readonly Func<DropPlaceKind, bool> takes;

    /// <summary>Tells whether a paste may go to a top-level window; asked once a drag for each.</summary>
    private readonly Func<nint, bool> mayPaste;

    /// <summary>The fields of windows that draw them.</summary>
    private readonly DrawnFields fields;

    /// <summary>Whether the pointer has the shape it has over text.</summary>
    private readonly Func<bool> showsText;

    /// <summary>Makes the program under the pointer show the shape that belongs to the place (<see cref="PointerClick.Nudge"/>).</summary>
    private readonly Action nudge;

    /// <summary>
    /// The windows over the place that do not count: those that lay there when it was found, for Windows' answer had passed them over, and the
    /// sign itself.
    /// </summary>
    private HashSet<nint> letThrough = [];

    /// <summary>
    /// Whether the window under the pointer draws its fields, so that <see cref="Place"/> is one of those: they can move without any window moving.
    /// </summary>
    private bool isDrawn;

    /// <summary>The window that draws them.</summary>
    private nint drawing;

    /// <summary>When the mouse was moved to see which pointer belongs to the spot, a <see cref="Stopwatch.GetTimestamp"/> value; 0 while there was no reason to.</summary>
    private long nudgedAt;

    /// <summary>The window asked last whether the pointer's shape counts over it, and the answer. Kept, for one that hangs would hold up every look.</summary>
    private (nint Window, bool Counts) shapeOver;

    /// <summary>For one drag.</summary>
    /// <param name="takes">Whether a kind of place is of use for its cards (<c>DropPlaces.Takes</c>).</param>
    public DropPlaceFinder(Func<DropPlaceKind, bool> takes)
        : this(takes, MayPasteInto, new DrawnFields())
    {
    }

    /// <summary>
    /// With the rule for other programs' windows, the fields they draw and the pointer handed in, for tests: their windows are their own, and the mouse is the user's.
    /// </summary>
    /// <param name="takes">Whether a kind of place is of use for the cards.</param>
    /// <param name="mayPaste">Whether a paste may go to a top-level window.</param>
    /// <param name="fields">Knows the fields of windows that draw them.</param>
    /// <param name="showsText">Whether the pointer has the shape it has over text; the real one by default.</param>
    /// <param name="nudge">Moves the mouse by a pixel and back; the real one by default.</param>
    internal DropPlaceFinder(Func<DropPlaceKind, bool> takes, Func<nint, bool> mayPaste, DrawnFields fields, Func<bool>? showsText = null, Action? nudge = null)
    {
        this.takes = takes;
        this.mayPaste = mayPaste;
        this.fields = fields;
        this.showsText = showsText ?? IsTextPointer;
        this.nudge = nudge ?? PointerClick.Nudge;
    }

    /// <summary>The place under the pointer at the last look, or <see langword="null"/>.</summary>
    public DropPlace? Place { get; private set; }

    /// <summary>The top-level window under the pointer at the last look, seen through the sign; 0 for none.</summary>
    public nint Under { get; private set; }

    /// <summary>
    /// Whether another look a moment later may find a place: the window under the pointer draws its fields and has not said yet where they are, or the text pointer has
    /// yet to prove itself (<see cref="ByPointerShape"/>).
    /// </summary>
    public bool AwaitsAnswer => (isDrawn && Place is null && !fields.HasAnswered(drawing)) || (nudgedAt != 0 && Stopwatch.GetElapsedTime(nudgedAt) < 2 * ShapeTime);

    /// <summary>Takes a look at the pointer. The sign comes off the screen as soon as the pointer has left its place.</summary>
    /// <param name="at">The pointer, in pixels of the screen.</param>
    /// <param name="sign">The sign, which may stand over the place found last; <see langword="null"/> when there is none.</param>
    /// <returns>The place under the pointer; <see langword="null"/> where Windows' own drag goes its way. The same object as long as nothing has changed.</returns>
    public DropPlace? Look(ScreenPoint at, DropSign? sign)
    {
        if (Place is { } place && place.Area.Contains(at) && IsStillThere(place, at, sign?.Handle ?? 0))
        {
            return place;
        }

        // Out of the way first, or Windows would answer with the sign.
        sign?.Hide();
        Place = Find(at);
        return Place;
    }

    /// <summary>
    /// Whether a place is what lies at a point right now, asked of Windows once the sign is gone: before cards are pasted there, and
    /// before the click. Something may have come up over it in the last moment.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="at">The point.</param>
    /// <returns><see langword="true"/> when a click there reaches it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="place"/> is <see langword="null"/>.</exception>
    public static bool IsAt(DropPlace place, ScreenPoint at)
    {
        ArgumentNullException.ThrowIfNull(place);
        nint hit = WindowFromPoint(new POINT { X = at.X, Y = at.Y });
        return hit != 0 && (hit == place.Control || DrawingWindowOf(hit) == place.Control);
    }

    /// <summary>
    /// The place of cards that were let go and that no program took: the one of the last look, if it is still there, or one that shows itself only now, by its window's late answer or by
    /// the text pointer.
    /// </summary>
    /// <param name="at">Where they were let go. The sign is gone, and the last look was taken there.</param>
    /// <param name="goesOn">Whether anybody still wants to know; asked before every look.</param>
    /// <param name="cursor">Where the mouse is; the real one by default.</param>
    /// <returns>The place, at once when it was known before; <see langword="null"/> when there is none, after a second at most.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="goesOn"/> is <see langword="null"/>.</exception>
    public async Task<DropPlace?> WaitForPlaceAsync(ScreenPoint at, Func<bool> goesOn, Func<ScreenPoint?>? cursor = null)
    {
        ArgumentNullException.ThrowIfNull(goesOn);
        if (Place is { } place)
        {
            return IsAt(place, at) ? place : null;
        }

        // What shows itself late is a field for text, always.
        long began = Stopwatch.GetTimestamp();
        while (takes(DropPlaceKind.TextBox) && goesOn())
        {
            // Asked before the look. An answer that comes after it is looked at in the next round, whose patience may be over already: it was not looked at any more once, and
            // cards thrown into the search box of a busy File Explorer were given up 8 ms after it had told of the box (live check of 2026-12-26).
            bool awaits = AwaitsAnswer;

            // The pointer's shape speaks for the spot only while the pointer is there. A window that draws its fields tells of them wherever the hand
            // has gone since: one that throws cards seldom stops with them.
            bool stays = (cursor ?? ScreenPointer.Cursor)() is { } now && Math.Abs(now.X - at.X) <= PointerSlip && Math.Abs(now.Y - at.Y) <= PointerSlip;
            if ((Look(at, sign: null) ?? (stays ? ByPointerShape(at) : null)) is { } found)
            {
                return found;
            }

            if (Stopwatch.GetElapsedTime(began) >= (awaits ? AnswerPatience : PlacePatience) || !(stays || awaits))
            {
                break;
            }

            // On the panel's thread again afterwards, to which this object belongs.
            await Task.Delay(LookAgain).ConfigureAwait(true);
        }

        return null;
    }

    /// <summary>
    /// Whether text goes where the pointer is, by its shape, once a drop that no program took is over: Windows' own text pointer. For the
    /// fields of programs that draw everything themselves, of which nothing else can be told from outside.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Believed only after a move</b> (<see cref="ShapeTime"/>): until they hear of the mouse some programs show the shape of their last visit, or the drag's. So the first call
    /// moves the mouse by a pixel and back, whatever the pointer shows, and a later one believes what it shows then.
    /// </para>
    /// <para>
    /// Not in a browser, whose pointer has that shape over every text of a page, and which takes drops wherever text goes; nor over a field that
    /// says it is locked, where the cards would count as used and nothing arrive; nor where the paste could not go (class remarks).
    /// </para>
    /// </remarks>
    /// <param name="at">Where the cards were let go.</param>
    /// <returns>
    /// The place, as a field for plain text at that one point; <see langword="null"/> when the pointer has another shape, and at the first call in any case. Ask again
    /// as long as <see cref="AwaitsAnswer"/>, and for some milliseconds without it: a program shows its own pointer only once it hears of the mouse again.
    /// </returns>
    public DropPlace? ByPointerShape(ScreenPoint at)
    {
        nint hit = WindowFromPoint(new POINT { X = at.X, Y = at.Y });
        nint window = hit == 0 ? 0 : GetAncestor(hit, GA_ROOT);
        if (window == 0 || !IsOpen(window))
        {
            return null;
        }

        if (shapeOver.Window != hit)
        {
            shapeOver = (hit, !PasteHands.IsBrowserClass(MonitorLookup.ClassNameOf(window)) && TraitsOf(hit) is { IsReadOnly: false } traits && !PasteHands.IsBrowserClass(traits.Class));
        }

        if (!shapeOver.Counts)
        {
            return null;
        }

        if (nudgedAt == 0)
        {
            nudgedAt = Stopwatch.GetTimestamp();
            nudge();
        }

        return Stopwatch.GetElapsedTime(nudgedAt) < ShapeTime || !showsText() ? null
            : new DropPlace(DropPlaceKind.TextBox, window, hit, new ScreenRect(at.X, at.Y, at.X + 1, at.Y + 1)) { IsToldByPointer = true };
    }

    /// <summary>What Windows tells of a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Its class, whether it asked for drops, and whether it says that it is a field, and a locked one. A window that does not answer is none.</returns>
    internal static DropWindowTraits TraitsOf(nint window) => TraitsOf(window, out _);

    /// <summary>What Windows tells of a window, and whether the window itself had a say in it.</summary>
    /// <param name="window">The window.</param>
    /// <param name="answered">
    /// Whether it answered in time; if not, it may be a field all the same. Blocks for <see cref="AnswerTime"/> then.
    /// </param>
    /// <returns>As the other overload.</returns>
    private static DropWindowTraits TraitsOf(nint window, out bool answered)
    {
        answered = SendMessageTimeout(window, WM_GETDLGCODE, 0, 0, SMTO_ABORTIFHUNG, AnswerTime, out nint code) != 0;
        bool isEdit = answered && (code & DLGC_HASSETSEL) != 0;
        return new DropWindowTraits(
            MonitorLookup.ClassNameOf(window),
            IsRegistered: GetProp(window, DropTargetProperty) != 0,
            isEdit,
            IsReadOnly: isEdit && (GetWindowLong(window, GWL_STYLE) & ES_READONLY) != 0);
    }

    /// <summary>The part of a window its program draws into that is in sight: what the windows around it cut off does not count.</summary>
    /// <param name="control">The window.</param>
    /// <param name="window">The top-level window it lies in; may be the same.</param>
    /// <returns>Its place in pixels of the screen; <see langword="null"/> when nothing of it is in sight, or it is gone.</returns>
    internal static ScreenRect? VisibleArea(nint control, nint window)
    {
        ScreenRect? seen = null;
        for (nint next = control; next != 0; next = GetAncestor(next, GA_PARENT))
        {
            if (!GetClientRect(next, out var client))
            {
                return null;
            }

            // Both corners at once: in a window that reads right to left the left edge is the right one.
            _ = MapWindowPoints(next, 0, ref client, 2);
            var area = new ScreenRect(client.Left, client.Top, client.Right, client.Bottom);
            seen = seen is { } so ? so.Intersect(area) : area;
            if (next == window)
            {
                break;
            }
        }

        return seen is { Width: > 0, Height: > 0 } ? seen : null;
    }

    /// <summary>Asks Windows what lies at a point, and that what it is.</summary>
    /// <param name="at">The point; the sign is not there.</param>
    /// <returns>The place, or <see langword="null"/>.</returns>
    private DropPlace? Find(ScreenPoint at)
    {
        nint hit = WindowFromPoint(new POINT { X = at.X, Y = at.Y });
        nint window = hit == 0 ? 0 : GetAncestor(hit, GA_ROOT);
        Under = window == 0 ? hit : window;
        isDrawn = false;
        if (window == 0 || !IsOpen(window))
        {
            return null;
        }

        if (!kinds.TryGetValue(hit, out var known))
        {
            nint around = DrawingWindowOf(hit);
            bool answered = true;
            known = around != 0 ? (DropPlaceKind.TextBox, around) : (DropPlaces.KindOf(TraitsOf(hit, out answered)), 0);
            silences[hit] = silences.GetValueOrDefault(hit) + 1;
            if (answered || silences[hit] >= Questions)
            {
                kinds[hit] = known;
            }
        }

        // Asked before the area: a kind that is of no use for these cards costs no program a question.
        if (!takes(known.Kind))
        {
            return null;
        }

        drawing = known.DrawnBy;
        isDrawn = drawing != 0;
        nint control = isDrawn ? drawing : hit;
        var field = isDrawn ? DrawnFieldAt(control, window, at) : VisibleArea(control, window) is { } seen ? new DrawnField(seen, []) : null;

        // The frame of a window counts as the window, but nothing is typed into it.
        if (field is null || !field.Place.Contains(at))
        {
            return null;
        }

        var place = new DropPlace(known.Kind, window, control, field.Place) { Buttons = field.Buttons, IsDrawn = isDrawn };
        if (place.Aim(at) is null)
        {
            return null;
        }

        letThrough = [.. WindowStack.At(at).TakeWhile(over => over != window)];
        return place;
    }

    /// <summary>Whether the place found last still lies under the pointer, behind the sign.</summary>
    /// <param name="place">The place; the pointer is inside its area.</param>
    /// <param name="at">The pointer.</param>
    /// <param name="sign">The sign's window, or 0.</param>
    /// <returns><see langword="false"/> when another window has come over it, or a drawn field is no longer where it was.</returns>
    private bool IsStillThere(DropPlace place, ScreenPoint at, nint sign)
    {
        // A drawn field is asked for at every look, which also keeps the window's answer young.
        if (isDrawn && (DrawnFieldAt(place.Control, place.Window, at) is not { } field || field.Place != place.Area || !field.Buttons.SequenceEqual(place.Buttons)))
        {
            return false;
        }

        letThrough.Add(sign);
        return !WindowStack.Hides(WindowStack.At(at), place.Window, letThrough);
    }

    /// <summary>The field a window draws at a place, as far as it is in sight.</summary>
    /// <param name="control">The window that draws it.</param>
    /// <param name="window">The top-level window around that.</param>
    /// <param name="at">The place.</param>
    /// <returns>The field; <see langword="null"/> without one there, or while the window has not answered.</returns>
    private DrawnField? DrawnFieldAt(nint control, nint window, ScreenPoint at) =>
        fields.At(control, at) is { } field && VisibleArea(control, window) is { } drawn ? field with { Place = field.Place.Intersect(drawn) } : null;

    /// <summary>Whether a click and a paste reach a window: its program may get them, and no dialog of its own keeps it from taking them.</summary>
    /// <param name="window">The top-level window.</param>
    /// <returns>Whether they do. What its program may get is remembered for the drag.</returns>
    private bool IsOpen(nint window)
    {
        if (!open.TryGetValue(window, out bool may))
        {
            open[window] = may = mayPaste(window);
        }

        return may && IsWindowEnabled(window);
    }

    /// <summary>
    /// Whether BetterClipboard may paste into a window: not one of its own, and none that runs as administrator while it does not.
    /// </summary>
    /// <param name="window">The top-level window.</param>
    /// <returns>Whether it may.</returns>
    private static bool MayPasteInto(nint window) =>
        GetWindowThreadProcessId(window, out uint process) != 0 && process != (uint)Environment.ProcessId && !ProcessIntegrity.IsAboveCurrent(window);

    /// <summary>The window that draws the fields at another one's place: itself, or one around it that XAML draws into.</summary>
    /// <param name="window">The innermost window at a place; for XAML one that only takes the mouse.</param>
    /// <returns>The window, or 0 when no such window is around it.</returns>
    private static nint DrawingWindowOf(nint window)
    {
        for (nint next = window; next != 0; next = GetAncestor(next, GA_PARENT))
        {
            if (DropPlaces.DrawsItsFields(MonitorLookup.ClassNameOf(next)))
            {
                return next;
            }
        }

        return 0;
    }

    /// <summary>Whether the pointer has the shape it has over text.</summary>
    /// <returns><see langword="true"/> for Windows' own shape; a program's own drawing of one is another.</returns>
    private static unsafe bool IsTextPointer()
    {
        var info = new CURSORINFO { cbSize = (uint)sizeof(CURSORINFO) };
        return GetCursorInfo(ref info) && (info.flags & CURSOR_SHOWING) != 0 && info.hCursor != 0 && info.hCursor == LoadCursor(0, IDC_IBEAM);
    }
}
