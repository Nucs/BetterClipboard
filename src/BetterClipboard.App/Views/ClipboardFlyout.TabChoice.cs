using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace BetterClipboard.App.Views;

/// <summary>
/// The panel stays in the tab the user is in: a change of the selected tab that neither the panel, a click nor UI
/// Automation made is undone (the owner's report, 2026-11-27: "Unpinning while at All causes you to jump to another tab";
/// CLAUDE.md §2.72; the rule itself is <see cref="TabChange"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the strip can change by itself.</b> The tab strip is WinUI's <see cref="SelectorBar"/>, whose inner
/// <see cref="ItemsView"/> lets its selection follow the keyboard focus from one tab to another, and selects its
/// keyboard-current tab when the bar receives the focus while its selected tab cannot take it (microsoft-ui-xaml,
/// <c>ItemsView::OnItemsViewElementGettingFocus</c>, <c>SelectorBar::OnGotFocus</c>). Since 2026-11-21 no tab may take the
/// keyboard while the panel shows (ClipboardFlyout.SearchFocus.cs), but that guard hears the static
/// <c>FocusManager.GettingFocus</c>, which WinUI raises after the element-level event the <see cref="ItemsView"/> acts on
/// (<c>CFocusManager::RaiseChangingFocusEvent</c>): the guard refuses the focus move after the tab already changed. Which
/// focus move did it on the owner's PC is not known (it was not reproduced in a test desktop); this file closes every way
/// at once, and its log line says what happened when it acts.
/// </para>
/// <para>
/// <b>What counts as the user's.</b> Every change reaches <see cref="Filters_SelectionChanged"/>, which asks
/// <see cref="TabChange.Classify"/> with what the panel knows at that moment: whether it is selecting the tab itself
/// (<see cref="selectingFilterFromCode"/>); whether a press that can select is under way on that tab
/// (<see cref="pressedTab"/>, set by the strip's press handler, which runs before the release selects); and whether the
/// tab's own flag was set already — UI Automation's select sets the flag first and the strip follows it, while a selection
/// that starts in the <see cref="ItemsView"/> (a click, a focus move) sets the flags only after the bar reported the change.
/// </para>
/// <para>
/// <b>Undoing.</b> The list is left as it is (the view model's filter is not touched) and the strip goes back to the tab
/// shown, queued at High priority: the change is reported from inside WinUI's own selection and focus processing, where
/// selecting again could re-enter it. The restore is marked (<see cref="restoringShownTab"/>), so it is no change of tab
/// either.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>At most this many of the log lines below per session: a stuck focus could otherwise repeat them.</summary>
    private const int MaxTabChangeLogLines = 20;

    /// <summary>
    /// The tab a press that can select (the mouse's left button, a touch, a pen) began on, while that press is under way;
    /// <see langword="null"/> once it ended (<see cref="Root_PointerEndedForTabChoice"/>) or a summon started
    /// (<see cref="ForgetSelectingPress"/>).
    /// </summary>
    /// <remarks>
    /// WinUI selects a clicked tab inside the tab's own handling of the release, which runs before the release bubbles to
    /// the strip and the root: while the strip reports the change, the press is still recorded, and only then cleared. A
    /// press that ends outside the panel's window leaves it set until the next press or summon; at worst that lets one
    /// stray selection of that very tab stand.
    /// </remarks>
    private SelectorBarItem? pressedTab;

    /// <summary>
    /// Set while <see cref="RestoreShownTab"/> puts the strip back on the tab shown: the selection that causes is no change
    /// of tab (<see cref="Filters_SelectionChanged"/> ignores it).
    /// </summary>
    private bool restoringShownTab;

    /// <summary>How many of this file's log lines this session wrote (capped at <see cref="MaxTabChangeLogLines"/>).</summary>
    private int tabChangeLogLines;

    /// <summary>
    /// Hooks the ends of presses: a release, a cancel or a lost capture anywhere in the panel ends the selecting press
    /// recorded (<see cref="pressedTab"/>). With <c>handledEventsToo</c>, on the root, so they run after the tab's own
    /// handling of the release (where a click selects) and whatever marked the event handled on the way.
    /// </summary>
    private void InitializeTabChoice()
    {
        var ended = new PointerEventHandler(Root_PointerEndedForTabChoice);
        Root.AddHandler(UIElement.PointerReleasedEvent, ended, handledEventsToo: true);
        Root.AddHandler(UIElement.PointerCanceledEvent, ended, handledEventsToo: true);
        Root.AddHandler(UIElement.PointerCaptureLostEvent, ended, handledEventsToo: true);
    }

    /// <summary>
    /// A press on the tab strip (its press handler, ClipboardFlyout.TabStrip.cs): a press that can select a tab — the
    /// mouse's left button, a touch, a pen — is recorded with the tab it began on, or with none for the strip's empty space.
    /// The right and middle buttons select nothing (a tab acts on its left button's release only), so they leave the record
    /// as it is.
    /// </summary>
    /// <param name="e">The press.</param>
    private void NoteSelectingPress(PointerRoutedEventArgs e)
    {
        bool selects = e.Pointer.PointerDeviceType != PointerDeviceType.Mouse
            || e.GetCurrentPoint(TabsScroller).Properties.IsLeftButtonPressed;
        if (selects)
        {
            pressedTab = FindTab(e.OriginalSource as DependencyObject);
        }
    }

    /// <summary>A press ended anywhere in the panel (after the tab's own handling of it): the selecting press is over.</summary>
    /// <param name="sender">The root grid.</param>
    /// <param name="e">Unused.</param>
    private void Root_PointerEndedForTabChoice(object sender, PointerRoutedEventArgs e) => pressedTab = null;

    /// <summary>A summon starts clean: a press recorded during the last use is no press on this one's tabs.</summary>
    private void ForgetSelectingPress() => pressedTab = null;

    /// <summary>Tells why the strip selected a tab (<see cref="TabChange.Classify"/>), from what the panel knows now.</summary>
    /// <param name="selected">The tab the strip selected.</param>
    /// <returns>The cause.</returns>
    private TabChangeCause ClassifyTabChange(SelectorBarItem selected) =>
        TabChange.Classify(IsOpen, selectingFilterFromCode, ReferenceEquals(pressedTab, selected), selected.IsSelected);

    /// <summary>
    /// A selection UI Automation made (a screen reader's select, a test script's) stands; it is noted in the log, so that
    /// a tab change the user did not ask for and that took this way would be visible there too.
    /// </summary>
    /// <param name="selected">The tab selected.</param>
    private void NoteAutomationTabChange(SelectorBarItem selected)
    {
        if (tabChangeLogLines < MaxTabChangeLogLines)
        {
            tabChangeLogLines++;
            AppLog.Info($"Tab {TabName(selected)} selected through UI Automation (a screen reader's or a script's select).");
        }
    }

    /// <summary>
    /// A selection nobody asked for: the list stays as it is, the strip goes back to the tab shown (queued: the change is
    /// reported from inside WinUI's own selection processing), and the log says what had the keyboard focus, which tells
    /// the WinUI path that made it (class remarks). Content-free: tab names and element types only.
    /// </summary>
    /// <param name="stray">The tab the strip selected.</param>
    private void UndoTabChange(SelectorBarItem stray)
    {
        if (tabChangeLogLines < MaxTabChangeLogLines)
        {
            tabChangeLogLines++;
            AppLog.Info($"The tab strip selected {TabName(stray)} by itself (the keyboard focus was on {DescribeFocusForTabLog()}); the panel stays in {ViewModel.Filter}.");
        }

        if (!DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.High, () => RestoreShownTab(stray)))
        {
            AppLog.Warn("Could not queue the tab strip's way back to the tab shown.");
        }
    }

    /// <summary>
    /// Puts the strip back on the tab the panel shows, unless something else was selected meanwhile — a click, or the
    /// panel's own selection — or the panel went away (its next summon selects its tab anyway). Brings that tab back into
    /// view when the stray selection scrolled the strip away from it.
    /// </summary>
    /// <param name="stray">The tab the strip selected by itself; <see langword="null"/> when it was left with none (a Ctrl+click on the shown one).</param>
    private void RestoreShownTab(SelectorBarItem? stray)
    {
        try
        {
            if (!IsOpen || !ReferenceEquals(Filters.SelectedItem, stray) || TabOf(ViewModel.Filter) is not { } shown
                || ReferenceEquals(shown, stray))
            {
                return;
            }

            restoringShownTab = true;
            try
            {
                Filters.SelectedItem = shown;
            }
            finally
            {
                restoringShownTab = false;
            }

            // Only when the tab is not wholly in view: a strip left where it was keeps following its selected tab.
            RevealClickedTab();
        }
        catch (Exception ex)
        {
            // Queued work must not let anything escape into the dispatcher.
            AppLog.Warn($"Putting the tab strip back on the tab shown failed: {ex.Message}");
        }
    }

    /// <summary>
    /// What has WinUI's keyboard focus in the panel's window, for the log: a tab by its name, anything else by its type
    /// (never its text).
    /// </summary>
    /// <returns>For example "the Files tab", "TextBox", "nothing".</returns>
    private string DescribeFocusForTabLog()
    {
        try
        {
            object? focused = Root.XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) : null;
            return focused switch
            {
                null => "nothing",
                SelectorBarItem tab => $"the {TabName(tab)} tab",
                _ => FindTab(focused as DependencyObject) is { } owner ? $"a {focused.GetType().Name} in the {TabName(owner)} tab" : focused.GetType().Name,
            };
        }
        catch (Exception ex)
        {
            return $"unknown ({ex.GetType().Name})";
        }
    }
}
