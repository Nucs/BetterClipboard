namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What a Left or Right arrow key does in the panel (<see cref="PanelNavigation.HorizontalArrow"/>).
/// </summary>
public enum HorizontalArrowAction
{
    /// <summary>
    /// Not the panel's key: it goes on to the control that has the keyboard — the search box moves its caret, changes its
    /// selection or jumps a word.
    /// </summary>
    NotHandled = 0,

    /// <summary>Show the tab before the selected one (from the first tab: the last one, see <see cref="PanelNavigation.CycleTab"/>).</summary>
    PreviousTab = 1,

    /// <summary>Show the tab after the selected one (from the last tab: the first one).</summary>
    NextTab = 2,

    /// <summary>Right, while the arrow keys walk the groups column: back to the list.</summary>
    LeaveGroups = 3,

    /// <summary>
    /// Left, while the arrow keys walk the groups column: nothing lies further left. The key is taken anyway, so that it
    /// does not move the search box's caret behind the user's back.
    /// </summary>
    Swallow = 4,
}

/// <summary>
/// Where an Up, Down, Page Up or Page Down key takes the selection of the panel's list
/// (<see cref="PanelNavigation.MoveInList"/>).
/// </summary>
/// <param name="Index">The row to select, or -1 for none: the list is empty, or the key leaves the list.</param>
/// <param name="EntersGroups">
/// Whether the key walks from the top of the list into the groups column instead of selecting a row
/// (<paramref name="Index"/> is then -1).
/// </param>
public readonly record struct ListMove(int Index, bool EntersGroups);

/// <summary>
/// How the arrow keys treat the groups column during one walk through it. Decided once, when the keys walk in
/// (<see cref="PanelNavigation.EnterGroups"/>), from how many groups the list shows at that moment, and kept until the
/// walk ends — so the keys never change their meaning in the middle of a walk.
/// </summary>
public enum GroupWalkMode
{
    /// <summary>
    /// The view follows the keys: every step shows the group it lands on, alone — or the whole history on the clipboard
    /// icon. The walk while no group or one group is shown: there is no merged view a step could throw away. Because the
    /// group the keys are on is always the one shown, Space or Enter has nothing to add here: it keeps that group and ends
    /// the walk (<see cref="PanelNavigation.PickKey"/>), and so does Down on the lowest group
    /// (<see cref="PanelNavigation.StepInGroups"/>).
    /// </summary>
    Show = 0,

    /// <summary>
    /// The keys only move: the groups shown stay as they are, and Space or Enter adds the group the keys are on to them,
    /// or takes it out (<see cref="PanelNavigation.PickKey"/>). The walk while several groups are merged into the list:
    /// a step that showed its group alone would throw away a view that took deliberate clicks to put together.
    /// </summary>
    Pick = 1,
}

/// <summary>
/// Where the arrow keys land when they walk into the groups column, and how they treat it from there
/// (<see cref="PanelNavigation.EnterGroups"/>).
/// </summary>
/// <param name="Position">
/// The position the keys land on, as <see cref="PanelNavigation"/> counts them: 0 is the clipboard icon, 1 and up are the
/// groups in column order.
/// </param>
/// <param name="Mode">Whether the steps of this walk show the groups they land on, or only move so that Space and Enter can pick.</param>
public readonly record struct GroupsEntry(int Position, GroupWalkMode Mode);

/// <summary>
/// Where an Up, Down, Page Up or Page Down key takes the arrow keys while they walk the groups column
/// (<see cref="PanelNavigation.StepInGroups"/>).
/// </summary>
/// <param name="Position">
/// The position to stand on, as <see cref="PanelNavigation"/> counts them; the position the keys are on already when the
/// key meets an end of the column or leaves it.
/// </param>
/// <param name="LeavesGroups">
/// Whether the key ends the walk instead of moving: the keys go back to the tabs and the rows, and the groups shown stay
/// shown.
/// </param>
public readonly record struct GroupsMove(int Position, bool LeavesGroups);

/// <summary>
/// What a Space or Enter key does with the group the arrow keys are on (<see cref="PanelNavigation.PickKey"/>).
/// </summary>
public enum GroupPickAction
{
    /// <summary>
    /// Not the groups' key: it keeps its meaning in the panel — Space is typed into the search box, Enter pastes the
    /// selected card (Shift+Enter as plain text, Ctrl+Enter runs a command).
    /// </summary>
    NotHandled = 0,

    /// <summary>
    /// In a walk that picks: add the group the keys are on to the groups shown, or take it out when it is one of them —
    /// what a Ctrl+click on its icon does. On the clipboard icon: back to the whole history, like a click on it. The walk
    /// goes on.
    /// </summary>
    Pick = 1,

    /// <summary>
    /// A repeat of a Space or Enter that is held down, when its first press was the groups' or the keys are in the column.
    /// The key is taken — nothing is typed and nothing is pasted — and nothing is done again. A pick that repeated would
    /// add the group and take it out again, reloading the list each time; an Enter that ended the walk and then repeated
    /// would paste the selected card.
    /// </summary>
    Swallow = 2,

    /// <summary>
    /// In a walk that shows: keep the group the keys are on and end the walk, so that the keys are back on the tabs and
    /// the rows. Nothing that is shown changes — every step of such a walk showed the group it landed on, so the group
    /// under the keys is the one shown already (on the clipboard icon: the whole history).
    /// </summary>
    SelectAndLeave = 3,
}

/// <summary>
/// The rules of the panel's arrow keys: Up and Down move through the rows, Left and Right through the tabs in a circle, and
/// Up from the top row walks into the groups column, where Up and Down then move through the groups until Right goes back
/// to the list. Also where the keys start: the row a load selects (<see cref="ArmedRow{T}"/>), and the tab the panel
/// remembers once it closed (<see cref="TabAfterClose"/>).
/// </summary>
/// <remarks>
/// <para>
/// Pure and free of UI types, so the rules are unit-tested; the panel reads its own state (which row is selected, how
/// many tabs show, whether the key repeats), asks here, and acts on the answer.
/// </para>
/// <para>
/// <b>Where the keys start.</b> Every load of the list (a summon, a search, another tab or group) selects the newest copy:
/// the top row, or — when the list puts its pinned rows first — the first row below them (<see cref="ArmedRow{T}"/>). Up from
/// there reaches the pins, the lowest one first; only Up on the very top row walks into the groups column. While the list
/// shows the plain history, those pins are out of view when it loads, scrolled above the newest copy
/// (<see cref="PinsOutOfView"/>, <see cref="RoomBelowRows"/>).
/// </para>
/// <para>
/// <b>Held keys stop at an edge, a new press crosses it.</b> A key that repeats because it is held down never wraps from
/// the last tab to the first (<see cref="CycleTab"/>) and never walks from the top row into the groups column
/// (<see cref="MoveInList"/>): holding Up to get back to the top of a long list would otherwise run on through every
/// group, and holding Right would spin through the tabs for as long as it is held. Pressing the key again crosses.
/// </para>
/// <para>
/// <b>Positions in the groups column</b> count from its top: 0 is the clipboard icon that stands for the regular view (the
/// whole history), 1 to <c>groupCount</c> are the groups in column order. The column's "+" button is not a position: it
/// creates a group, it does not show one.
/// </para>
/// <para>
/// <b>Two ways to walk the groups column</b> (<see cref="GroupWalkMode"/>, decided by <see cref="EnterGroups"/>). While no
/// group or one group is shown, the view follows the keys: every step shows the group it lands on. While several groups
/// are merged into the list, the keys only move, and Space or Enter adds the group they are on to the merged view or takes
/// it out (<see cref="PickKey"/>) — a step that showed its group alone would throw the merged view away.
/// </para>
/// <para>
/// <b>The ways out of the column.</b> Right ends either walk (<see cref="HorizontalArrow"/>). A walk that shows has two
/// more, because in it the keys have nothing left to decide once they stand on the wanted group: Space or Enter keeps
/// that group and goes back (<see cref="PickKey"/>), and so does a new press of Down on the lowest group
/// (<see cref="StepInGroups"/>) — the column is walked downwards, and its end is the way back to the list. A walk that
/// picks keeps both keys for its own work: Space and Enter pick, and Down stops on the lowest group.
/// </para>
/// </remarks>
public static class PanelNavigation
{
    /// <summary>
    /// Rows (or groups) a Page Up or Page Down key moves: about what the panel shows at its default size, so a page key
    /// brings a new screenful into view.
    /// </summary>
    public const int PageStep = 5;

    /// <summary>
    /// The tab a Left or Right key selects: the neighbor of the selected tab among the tabs that show, wrapping around at
    /// both ends — Left on the first tab selects the last one, Right on the last tab the first.
    /// </summary>
    /// <param name="current">
    /// The selected tab's position among the visible tabs, 0-based; any value outside <c>0..count-1</c> means none of them
    /// is selected (the selected tab was just hidden).
    /// </param>
    /// <param name="count">How many tabs show.</param>
    /// <param name="forward"><see langword="true"/> for Right (towards the last tab), <see langword="false"/> for Left.</param>
    /// <param name="isRepeat">
    /// Whether the key repeats because it is held down: a repeat stops at the first or last tab instead of wrapping (see
    /// the class remarks).
    /// </param>
    /// <returns>
    /// The position to select; <paramref name="current"/> itself when nothing changes (one tab only, or a held key at an
    /// end); -1 when no tab shows. With no tab selected, Right starts at the first tab and Left at the last.
    /// </returns>
    public static int CycleTab(int current, int count, bool forward, bool isRepeat)
    {
        if (count <= 0)
        {
            return -1;
        }

        int last = count - 1;
        if (current < 0 || current > last)
        {
            return forward ? 0 : last;
        }

        if (forward)
        {
            return current < last ? current + 1 : isRepeat ? current : 0;
        }

        return current > 0 ? current - 1 : isRepeat ? current : last;
    }

    /// <summary>
    /// The tab the panel remembers once it closed — where the next summon, and the hidden panel prepared for it, starts:
    /// All while <see cref="Settings.AppSettings.AlwaysOpenInAll"/> is on, the tab it remembered otherwise (the one the user
    /// last chose, <see cref="Settings.AppSettings.LastTab"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked whenever the panel closes, whatever closed it — a paste, a copy, a command run, Esc, the shortcut again, a click
    /// on another window (the owner's "anything that closes the panel", 2026-11-27) — and when the panel is built, since the
    /// app may have exited while a tab showed. Never while the panel shows: a pinned panel stays open after a paste and keeps
    /// its tab until it closes, so items can be pasted from one tab one after another.
    /// </para>
    /// <para>
    /// All is never hidden and always shows (<see cref="TabArrangement"/>), so the answer is always a tab the next summon can
    /// open in.
    /// </para>
    /// </remarks>
    /// <param name="remembered">The tab the panel remembers now.</param>
    /// <param name="alwaysOpenInAll">The setting <see cref="Settings.AppSettings.AlwaysOpenInAll"/>.</param>
    /// <returns>The tab to remember from now on.</returns>
    public static Storage.ClipFilter TabAfterClose(Storage.ClipFilter remembered, bool alwaysOpenInAll) =>
        alwaysOpenInAll ? Storage.ClipFilter.All : remembered;

    /// <summary>
    /// Decides what a Left or Right arrow key does: switch tabs, leave the groups column, or nothing because the search
    /// box needs the key to edit its text.
    /// </summary>
    /// <remarks>
    /// The search box keeps the keyboard focus the whole time, so the same key must serve two masters. The rule: Left and
    /// Right belong to the text while it is being edited — the box holds text and the last key went into it — and to the
    /// tabs otherwise: with an empty box (there is no caret to move), or once an arrow key steered the panel
    /// (<paramref name="isNavigating"/>), which is what "using the arrow keys" means. Typing or clicking into the box
    /// hands them back to the text.
    /// </remarks>
    /// <param name="right"><see langword="true"/> for the Right key, <see langword="false"/> for Left.</param>
    /// <param name="hasModifier">
    /// Whether Ctrl, Shift, Alt or the Windows key is held: such chords are text-editing keys (word jumps, selections) or
    /// someone else's shortcuts, never tab switches.
    /// </param>
    /// <param name="inGroups">Whether the arrow keys walk the groups column right now.</param>
    /// <param name="inTextBox">Whether the key was typed into a text box (the search box), as opposed to a tab or a button that has the focus.</param>
    /// <param name="hasSearchText">Whether the search box holds any text.</param>
    /// <param name="isNavigating">
    /// Whether the last key the panel acted on was an arrow key (Up, Down, Left, Right, Page Up, Page Down) and nothing was
    /// typed or clicked into the search box since.
    /// </param>
    /// <returns>The action; <see cref="HorizontalArrowAction.NotHandled"/> leaves the key to the focused control.</returns>
    public static HorizontalArrowAction HorizontalArrow(bool right, bool hasModifier, bool inGroups, bool inTextBox, bool hasSearchText, bool isNavigating)
    {
        if (hasModifier)
        {
            return HorizontalArrowAction.NotHandled;
        }

        if (inGroups)
        {
            return right ? HorizontalArrowAction.LeaveGroups : HorizontalArrowAction.Swallow;
        }

        if (inTextBox && hasSearchText && !isNavigating)
        {
            return HorizontalArrowAction.NotHandled;
        }

        return right ? HorizontalArrowAction.NextTab : HorizontalArrowAction.PreviousTab;
    }

    /// <summary>
    /// Where the current card goes when it leaves the list together with others (several cards deleted at once): the next row that
    /// stays, else the one before, as after deleting a single card.
    /// </summary>
    /// <param name="current">The current row, or -1 for none.</param>
    /// <param name="count">How many rows the list has.</param>
    /// <param name="leaves">Whether a row leaves; asked for the current row and, from it outwards, until one stays.</param>
    /// <returns>The row to go to: <paramref name="current"/> itself when it stays; -1 when there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="leaves"/> is <see langword="null"/>.</exception>
    public static int NearestRowThatStays(int current, int count, Func<int, bool> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        if (current < 0 || current >= count)
        {
            return -1;
        }

        for (int row = current; row < count; row++)
        {
            if (!leaves(row))
            {
                return row;
            }
        }

        for (int row = current - 1; row >= 0; row--)
        {
            if (!leaves(row))
            {
                return row;
            }
        }

        return -1;
    }

    /// <summary>
    /// Where an Up, Down, Page Up or Page Down key takes the list's selection: to another row (clamped to the list), or —
    /// for a new press of Up on the top row — into the groups column.
    /// </summary>
    /// <param name="selected">The selected row, or a negative value when no row is selected.</param>
    /// <param name="count">How many rows the list holds.</param>
    /// <param name="delta">Rows to move: -1 for Up, 1 for Down, ±<see cref="PageStep"/> for the page keys.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (a repeat never enters the groups column).</param>
    /// <param name="groupsReachable">Whether the groups column is open and holds at least one group.</param>
    /// <returns>
    /// The row to select, or the walk into the groups column: only for Up (<paramref name="delta"/> -1, never a page key),
    /// pressed anew, with the column reachable, while the top row is selected or the list is empty. With no row selected,
    /// Up and Down select the first row, as they always did.
    /// </returns>
    public static ListMove MoveInList(int selected, int count, int delta, bool isRepeat, bool groupsReachable)
    {
        if (delta == -1 && !isRepeat && groupsReachable && (count <= 0 || selected == 0))
        {
            return new ListMove(-1, true);
        }

        if (count <= 0)
        {
            return new ListMove(-1, false);
        }

        // No selection counts as "just above the first row", so Down selects it (and Page Down the fifth row).
        long current = selected < 0 ? -1 : Math.Min(selected, count - 1);
        return new ListMove((int)Math.Clamp(current + delta, 0, count - 1), false);
    }

    /// <summary>
    /// The row the panel selects whenever it loads its list — a summon, a search, another tab, another group — which is the
    /// card a plain Enter pastes: the newest copy. That is the top row, except in a list that shows its pinned rows first:
    /// there it is the first row below the pins, so that Up from it reaches the lowest pin.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why not the top row.</b> With pinned items first (the default), the top row is a pin, maybe weeks old, and Win+V
    /// followed by Enter pasted that pin instead of the copy just made — which is what Win+V and Enter mean to anyone coming
    /// from Windows' own panel. User report, 2026-11-08: "the top pinned clipboard row is selected where the unpinned should
    /// be selected, pressing up after open should go to the lowest pinned row".
    /// </para>
    /// <para>
    /// <b>Only for a list that shows its pins first:</b> the setting asks for it (<paramref name="pinnedFirst"/>) and the
    /// pins are the list's leading rows. In recency order (Settings' "Show pinned items first" off) the top row is the newest
    /// item, pinned or not, and stays the one selected — also when it is a pin the user just pasted. The rows are checked
    /// as well because a list keeps the order of the load that made it: one loaded while the setting was off still shows its
    /// pins among the copies right after the setting is turned on, and starts on its top row like any list in recency order
    /// — the selection never lands below pins that are not on top. Seen 2026-11-08 in the QA pass, before the panel reloaded
    /// a list on that setting: the setting alone put the selection on the second row, under a pin of the old order.
    /// </para>
    /// <para>
    /// <b>The same for every load,</b> searches included: a search lists its pinned matches first too, and the selection
    /// stays on the first match that is not pinned while the user types, instead of jumping into the pins with the first
    /// letter. Where the list stands around that row is another rule (<see cref="PinsOutOfView"/>): the plain history
    /// opens with the row at its top and the pins out of view, a search or a group view at its top with the pins in view.
    /// </para>
    /// <para>
    /// <b>A list of nothing but pins</b> (the Pinned tab, a search that only pins match, a group of pins) starts on its top
    /// row, as every list did before. Footgun: the panel loads its list a page at a time, and a first page that holds only
    /// pins — more pins than a page has rows — starts on its top pin as well, since the newest copy is not loaded yet.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">The type of the list's rows (the panel's cards, a store's entries).</typeparam>
    /// <param name="rows">The list, top to bottom.</param>
    /// <param name="isPinned">
    /// Whether a row is pinned; called once for every row while <paramref name="pinnedFirst"/> is set (no pin may follow a
    /// copy), never otherwise.
    /// </param>
    /// <param name="pinnedFirst">
    /// Whether the panel puts pinned rows on top (<see cref="Settings.AppSettings.PinnedOnTop"/>, which orders every list
    /// it loads); <see langword="false"/> for plain recency order.
    /// </param>
    /// <returns>
    /// The row to select: the first row that is not pinned while <paramref name="pinnedFirst"/> is set and every pin of the
    /// list lies above it; otherwise the top row (0), also in a list of nothing but pins; -1 for an empty list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or <paramref name="isPinned"/> is <see langword="null"/>.</exception>
    public static int ArmedRow<T>(IReadOnlyList<T> rows, Func<T, bool> isPinned, bool pinnedFirst)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(isPinned);
        if (rows.Count == 0)
        {
            return -1;
        }

        if (!pinnedFirst)
        {
            return 0;
        }

        int firstCopy = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            bool pinned = isPinned(rows[i]);
            if (firstCopy < 0)
            {
                if (!pinned)
                {
                    firstCopy = i;
                }
            }
            else if (pinned)
            {
                // A pin below a copy: the list does not show its pins first (see the remarks), so its top row is its newest
                // item, as in any list in recency order.
                return 0;
            }
        }

        // No copy at all — nothing but pins on this page — leaves nothing to skip to.
        return firstCopy < 0 ? 0 : firstCopy;
    }

    /// <summary>
    /// Whether a load of the list stands with its pinned rows out of view — the row it selects (<see cref="ArmedRow{T}"/>,
    /// the newest copy) at the top of the view, the pins above it, where scrolling up or Up reaches them — rather than at
    /// its top with the pins in view. Out of view exactly while the list shows the plain history: no search text and no
    /// group.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The owner's request (2026-11-15):</b> "When Win+V is pressed … the scroll should be at the first item that is not
    /// pinned. If user wants to see the pinned on open, he needs to scroll up with cursor or press up." Asked which other
    /// loads should do the same, they chose Win+V and "if i move to a tab then also hide in the tab. not groups", searches
    /// keeping the pins in view; and for a cleared search or a group view left behind, "below the pins again". So the rule
    /// is the view's, not the way it was reached: a summon, any tab, a search cleared, a group view left, a copy arriving
    /// while the panel shows — whenever the list is the plain history again, it stands as right after Win+V.
    /// </para>
    /// <para>
    /// <b>A search keeps its pinned matches in view:</b> what the user types for may be a pinned item, and hiding it above
    /// the first match that is not pinned would look like no match. <b>A group view too:</b> a group is a set the user
    /// gathered, pins included. Both still select the first row below their pins (<see cref="ArmedRow{T}"/>), so Enter
    /// pastes the same row either way.
    /// </para>
    /// <para>
    /// Nothing to hide in a list that does not start with pins: its armed row is its top row, and the list stands at its
    /// top whatever this says. Callers ask only when the armed row lies below pins.
    /// </para>
    /// </remarks>
    /// <param name="searching">
    /// Whether the search box holds text other than white space (the panel's own test for a search: white space alone
    /// searches nothing).
    /// </param>
    /// <param name="groupsShown">Whether the list shows one or more groups instead of the whole history.</param>
    /// <returns><see langword="true"/> to scroll the pins out of view; <see langword="false"/> to keep the list at its top.</returns>
    public static bool PinsOutOfView(bool searching, bool groupsShown) => !searching && !groupsShown;

    /// <summary>
    /// The empty room a list needs below its last row so that the row whose top lies at <paramref name="rowTop"/> can be
    /// scrolled to the top of the view: none while the rows from there down fill the view, otherwise what they lack —
    /// rounded up to a whole unit, so a list that already has its room keeps it instead of changing it by fractions. A need
    /// within a thousandth of a unit above a whole number counts as that number (the error of the sums, not a need).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why room.</b> A view scrolls at most until its last row meets its bottom edge. With few copies below the pins (a
    /// new history, a small tab) the newest copy could not reach the top, and the lowest pins would stay in view although
    /// <see cref="PinsOutOfView"/> asks for them to be scrolled away; the owner chose to always hide them (2026-11-15). The
    /// room is the difference, added below the last row: it shows only when the list is scrolled to its very end, where a
    /// short list shows empty space anyway.
    /// </para>
    /// <para>
    /// <b>Measured with the room in place.</b> <paramref name="extent"/> includes the room the list has now
    /// (<paramref name="room"/>), so the answer does not depend on it: asking again after applying the answer gives the
    /// same answer, and a list that grew (a copy arrived) gives up room it no longer needs. Unlike a scroll range, an
    /// extent is not clamped at 0, so a list shorter than its view still counts what it lacks.
    /// </para>
    /// </remarks>
    /// <param name="rowTop">The row's top, from the top of the list's content: what a vertical scroll offset counts in.</param>
    /// <param name="extent">The height of the list's content now, its present room included.</param>
    /// <param name="viewport">The height of the view the list scrolls in.</param>
    /// <param name="room">The room the list has now (part of <paramref name="extent"/>); 0 when it has none.</param>
    /// <returns>The room the list should have: 0 or more, never fractional; 0 when an argument is not a finite number.</returns>
    public static double RoomBelowRows(double rowTop, double extent, double viewport, double room)
    {
        // The content must reach a view's height below the row's top: rowTop + viewport. What it lacks of that, plus the
        // room counted in extent, is the room it needs. NaN or infinity (a list not laid out yet) asks for none.
        double needed = room + rowTop + viewport - extent;
        if (!double.IsFinite(needed) || needed <= RoomTolerance)
        {
            return 0;
        }

        // Rounded up past the tolerance: a need of exactly 244 that the sums above put at 244.00000000000003 is 244, not
        // 245 — or asking again with the room in place would not always give the room back.
        return Math.Ceiling(needed - RoomTolerance);
    }

    /// <summary>
    /// Where a row is to begin that should stay where it is, after the view has lost some of its height at its lower edge: there, or as much
    /// higher as the edge has come up over it. For the card the user has just chosen, when that brings a bar over the end of the list.
    /// </summary>
    /// <param name="fromTop">How far below the view's upper edge the row begins; negative when its top is scrolled past.</param>
    /// <param name="rowHeight">The row's height.</param>
    /// <param name="viewBefore">The view's height when <paramref name="fromTop"/> was read.</param>
    /// <param name="viewNow">The view's height now.</param>
    /// <returns>
    /// <paramref name="fromTop"/> as long as the view has not become lower, or the row still ends in it. A row higher than the view keeps
    /// its beginning in view, or the part of it that was at the upper edge.
    /// </returns>
    public static double StaysInView(double fromTop, double rowHeight, double viewBefore, double viewNow) =>
        viewNow < viewBefore && fromTop + rowHeight > viewNow ? Math.Max(Math.Min(fromTop, 0), viewNow - rowHeight) : fromTop;

    /// <summary>
    /// How far a need for room may lie above a whole number and still count as that number (<see cref="RoomBelowRows"/>):
    /// a thousandth of a unit, far above the error of the sums it is computed with, far below anything a screen shows.
    /// </summary>
    private const double RoomTolerance = 0.001;

    /// <summary>
    /// Where the arrow keys land when they walk from the top of the list into the groups column, and how they treat the
    /// column from there. They land on what the column highlights: the first group the list shows — the topmost one of
    /// several — and the clipboard icon when it shows none (the whole history). With several groups shown the walk
    /// only picks (<see cref="GroupWalkMode.Pick"/>); otherwise it shows every group it steps on
    /// (<see cref="GroupWalkMode.Show"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Walking in never changes what is shown.</b> The keys continue from what the list shows: the ring appears on an
    /// icon that is highlighted already, and nothing else on screen changes. Only the next step does something. Until
    /// 2026-10-10 the keys always landed on the lowest group and showed it alone, which replaced whatever was shown —
    /// the whole history, one group or a merged view — with the last group of the column the moment Up was pressed.
    /// </para>
    /// <para>
    /// <b>No group shown means the clipboard icon, not the first group.</b> Footgun for whoever reads "the top of the
    /// column" as its first group, as the first version of this rule did: the icon on top of the column is the clipboard
    /// icon, which stands for the whole history, and that is what the list shows then. The first group is one step down.
    /// </para>
    /// <para>
    /// <b>The mode holds for the whole walk.</b> It is decided here and not asked again at every key: a walk that picks
    /// goes on picking after Space took a group out and one group or none is left, so the next group can be added. The
    /// next walk decides anew.
    /// </para>
    /// <para>
    /// The groups shown are counted against <paramref name="column"/>, not by the length of <paramref name="shown"/>: an
    /// id that is no longer in the column has no icon to land on and no cards in the list, so it neither is "the first
    /// one" nor makes the view a merged one. Ids are unique within the column (they are the groups' keys).
    /// </para>
    /// </remarks>
    /// <param name="column">The ids of the groups column, top to bottom.</param>
    /// <param name="shown">The ids of the groups the list shows, in any order; empty for the whole history.</param>
    /// <returns>
    /// The position to land on and the mode of the walk: the clipboard icon (0), showing, when the list shows no group
    /// of the column; otherwise the position of the topmost shown group (1 and up), showing for one group and picking
    /// for several.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> or <paramref name="shown"/> is <see langword="null"/>.</exception>
    public static GroupsEntry EnterGroups(IReadOnlyList<long> column, IReadOnlyList<long> shown)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(shown);

        int first = 0;
        int count = 0;
        for (int i = 0; i < column.Count; i++)
        {
            if (!Contains(shown, column[i]))
            {
                continue;
            }

            count++;
            if (first == 0)
            {
                first = i + 1;
            }
        }

        if (count == 0)
        {
            // Nothing shown that the column still has: the list shows the whole history, which is the clipboard icon's.
            return new GroupsEntry(0, GroupWalkMode.Show);
        }

        return new GroupsEntry(first, count > 1 ? GroupWalkMode.Pick : GroupWalkMode.Show);
    }

    /// <summary>
    /// Decides whether a Space or Enter key acts on the group the arrow keys are on instead of keeping its meaning in the
    /// panel. It does while the keys walk the groups column: in a walk that picks it adds that group to the groups shown
    /// or takes it out (<see cref="GroupPickAction.Pick"/>), and in a walk that shows it keeps that group and ends the
    /// walk (<see cref="GroupPickAction.SelectAndLeave"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Enter acts only when pressed alone.</b> With Ctrl or Shift it is the panel's "run" and "paste as plain text";
    /// those keep working on the selected card during the walk, as Ctrl+P and Del do. Footgun: a plain Enter does not
    /// paste while the keys are in the column, in either kind of walk — it goes back to the list first (or picks), and
    /// the next Enter pastes.
    /// </para>
    /// <para>
    /// <b>Space acts with or without Ctrl and Shift</b> (Ctrl+Space is Explorer's key for a pick, and neither chord
    /// means anything else in the search box). Footgun: this takes Space away from the search box for the length of the
    /// walk — a second search word needs a letter first (typing ends the walk) or Right.
    /// </para>
    /// <para>
    /// With Alt or the Windows key, both keys are Windows' or another program's shortcut (the window menu, the input
    /// language, a launcher), and AltGr arrives as Ctrl+Alt: never the groups' key.
    /// </para>
    /// <para>
    /// <b>A held key acts once.</b> The repeats of a press that the groups took are swallowed wherever the keys are by
    /// then (<paramref name="repeatsGroupKey"/>): the press may have ended the walk, and a repeat that fell through
    /// would paste the selected card (Enter) or type spaces (Space). A repeat that arrives during a walk is swallowed as
    /// well, whoever took its first press: nobody pressed it for the groups.
    /// </para>
    /// </remarks>
    /// <param name="enter"><see langword="true"/> for Enter, <see langword="false"/> for Space.</param>
    /// <param name="inGroups">Whether the arrow keys walk the groups column right now.</param>
    /// <param name="mode">How this walk treats the column; ignored while <paramref name="inGroups"/> is <see langword="false"/>.</param>
    /// <param name="ctrl">Whether Ctrl is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="altOrWin">Whether Alt or the Windows key is held.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (a repeat never acts).</param>
    /// <param name="repeatsGroupKey">
    /// Whether this key-down repeats a press of the same key that this method answered with
    /// <see cref="GroupPickAction.Pick"/> or <see cref="GroupPickAction.SelectAndLeave"/> (the caller remembers that
    /// press); only looked at for a repeat.
    /// </param>
    /// <returns>What the key does; <see cref="GroupPickAction.NotHandled"/> leaves it its usual meaning.</returns>
    public static GroupPickAction PickKey(
        bool enter, bool inGroups, GroupWalkMode mode, bool ctrl, bool shift, bool altOrWin, bool isRepeat, bool repeatsGroupKey)
    {
        // First, and whatever else is true by now: the walk may be over, and modifiers may have been pressed since.
        if (isRepeat && repeatsGroupKey)
        {
            return GroupPickAction.Swallow;
        }

        if (!inGroups || altOrWin || (enter && (ctrl || shift)))
        {
            return GroupPickAction.NotHandled;
        }

        if (isRepeat)
        {
            return GroupPickAction.Swallow;
        }

        return mode == GroupWalkMode.Pick ? GroupPickAction.Pick : GroupPickAction.SelectAndLeave;
    }

    /// <summary>
    /// Where an Up, Down, Page Up or Page Down key takes the arrow keys in the groups column: to another position, or —
    /// for a new press of Down on the lowest group, in a walk that shows — out of the column, back to the tabs and the
    /// rows.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why Down on the lowest group leaves.</b> The column is walked downwards from the clipboard icon, and until
    /// 2026-10-10 its lower end was a dead end: only Right led back. In a walk that shows, the group the keys are on is
    /// shown already, so there is nothing left to do at the end but go back with it.
    /// </para>
    /// <para>
    /// <b>Only a new press, only Down, only a walk that shows.</b> A held Down stops on the lowest group, like every held
    /// key at an edge (see the class remarks): holding it to reach the last group must not run on into the list. A page
    /// key never leaves, as Page Up never enters. A walk that picks keeps Down inside the column: there the keys are
    /// busy choosing groups, and the way out is Right.
    /// </para>
    /// </remarks>
    /// <param name="position">The position now (see the class remarks); values outside the column are clamped first.</param>
    /// <param name="groupCount">How many groups the column holds.</param>
    /// <param name="delta">Positions to move: -1 for Up, 1 for Down, ±<see cref="PageStep"/> for the page keys.</param>
    /// <param name="mode">How this walk treats the column.</param>
    /// <param name="isRepeat">Whether the key repeats because it is held down (a repeat never leaves the column).</param>
    /// <returns>
    /// The position to stand on (<see cref="MoveInGroups"/>), or the way out. A column without groups has no lowest
    /// group to leave from: the keys stay on the clipboard icon.
    /// </returns>
    public static GroupsMove StepInGroups(int position, int groupCount, int delta, GroupWalkMode mode, bool isRepeat)
    {
        int last = Math.Max(0, groupCount);
        int current = Math.Clamp(position, 0, last);
        if (mode == GroupWalkMode.Show && delta == 1 && !isRepeat && last > 0 && current == last)
        {
            return new GroupsMove(current, true);
        }

        return new GroupsMove(MoveInGroups(position, groupCount, delta), false);
    }

    /// <summary>
    /// Where an Up, Down, Page Up or Page Down key takes the position in the groups column: the arithmetic of a move,
    /// which stops at both ends — at the clipboard icon on top and at the lowest group. Whether a key leaves the column
    /// at its lower end instead of stopping there is <see cref="StepInGroups"/>'s to say; the panel asks that method.
    /// </summary>
    /// <param name="position">The position now (see the class remarks); values outside the column are clamped first.</param>
    /// <param name="groupCount">How many groups the column holds.</param>
    /// <param name="delta">Positions to move: negative towards the top.</param>
    /// <returns>The new position, between 0 and <paramref name="groupCount"/>.</returns>
    public static int MoveInGroups(int position, int groupCount, int delta)
    {
        int last = Math.Max(0, groupCount);
        long current = Math.Clamp(position, 0, last);
        return (int)Math.Clamp(current + delta, 0, last);
    }

    /// <summary>Whether a list of ids holds an id (a plain scan: a groups column is a handful of icons).</summary>
    /// <param name="ids">The ids to look through.</param>
    /// <param name="id">The id to find.</param>
    /// <returns><see langword="true"/> when <paramref name="id"/> is among <paramref name="ids"/>.</returns>
    private static bool Contains(IReadOnlyList<long> ids, long id)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return true;
            }
        }

        return false;
    }
}
