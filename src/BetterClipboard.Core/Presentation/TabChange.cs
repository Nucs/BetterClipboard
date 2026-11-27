namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Why the panel's tab strip came to select another tab, as <see cref="TabChange.Classify"/> tells the causes apart. Only
/// <see cref="Unexplained"/> is refused (<see cref="TabChange.IsKept"/>): the strip goes back to the tab the panel shows.
/// </summary>
public enum TabChangeCause
{
    /// <summary>
    /// The panel is not on screen: the strip's own selection while it loads, or the resets that prepare the hidden panel for
    /// its next summon. Kept, and harmless whatever its source: every summon selects its tab again before the panel shows.
    /// </summary>
    WhileHidden,

    /// <summary>
    /// The panel selected the tab itself: a summon's reset, the Left and Right keys, the fallback to All when the selected
    /// tab disappears, a hidden tab's replacement.
    /// </summary>
    Code,

    /// <summary>
    /// A press of the mouse's left button, a touch or a pen began on that very tab and has not ended elsewhere: WinUI selects
    /// a tab when such a press is released over it.
    /// </summary>
    Click,

    /// <summary>
    /// The tab's own <c>IsSelected</c> flag was set before the strip followed it: UI Automation's select (a screen reader, a
    /// test script), which sets the flag and lets the strip pick the tab up from it.
    /// </summary>
    Automation,

    /// <summary>
    /// None of the above: WinUI moved the selection by itself. Its tab strip lets the selection follow the keyboard focus
    /// from one tab to another, and selects a tab when the strip receives the focus while its selected tab cannot take it;
    /// both run before the panel's focus guard can refuse the focus move (CLAUDE.md §2.72).
    /// </summary>
    Unexplained,
}

/// <summary>
/// The rule behind "the panel stays in the tab the user is in": a change of the selected tab that nobody asked for is
/// undone (the owner's report, 2026-11-27: "Unpinning while at All causes you to jump to another tab").
/// </summary>
/// <remarks>
/// <para>
/// The panel's tab strip is WinUI's <c>SelectorBar</c>, whose inner <c>ItemsView</c> changes its selection on its own in
/// ways no user action of the panel's asks for. Its handler of the tabs' <c>GettingFocus</c> event selects the tab a
/// keyboard focus move lands on when the focus comes from another tab (<c>ItemsView::OnItemsViewElementGettingFocus</c> →
/// <c>SingleSelector::OnFocusedAction</c>), and WinUI raises that element-level event before the static
/// <c>FocusManager.GettingFocus</c> the panel's focus guard listens to (<c>CFocusManager::RaiseChangingFocusEvent</c>): the
/// guard refuses the focus move after the tab changed. The bar also selects its keyboard-current tab when it receives the
/// focus while its selected tab cannot take it (<c>SelectorBar::OnGotFocus</c>).
/// </para>
/// <para>
/// What the user asks for leaves a trace the panel can see when the strip reports the change: a click is a press that began
/// on the tab (the strip's press handler sees it before the release selects); UI Automation's select sets the tab's flag
/// first (<c>ItemContainerAutomationPeer::UpdateSelection</c>), while a selection that starts in the <c>ItemsView</c> —
/// a click, or a focus move — sets the flags only after the bar reported it (<c>ItemsView::ApplySelectionModelSelectionChange</c>
/// updates <c>SelectedItem</c>, through which the bar raises its event, before the tabs' flags); the panel's own selections
/// are marked. Anything else is undone. Pure, so the rule is unit-tested; <c>ClipboardFlyout.TabChoice.cs</c> gathers the
/// facts and carries the answer out.
/// </para>
/// </remarks>
public static class TabChange
{
    /// <summary>Tells why the strip selected a tab, from what the panel knows when the strip reports it.</summary>
    /// <param name="panelShown">Whether the panel is on screen.</param>
    /// <param name="fromCode">Whether the panel itself is selecting the tab right now (it marks its own selections).</param>
    /// <param name="pressedOnThatTab">
    /// Whether a press that can select (the mouse's left button, a touch, a pen) began on that very tab and is still under
    /// way: the release of such a press selects the tab while the press is being finished.
    /// </param>
    /// <param name="flaggedFirst">
    /// Whether the tab's own <c>IsSelected</c> flag was already set when the strip reported the selection: the flag led the
    /// change, as UI Automation's select does.
    /// </param>
    /// <returns>
    /// The first cause that applies, in this order: <see cref="TabChangeCause.WhileHidden"/>,
    /// <see cref="TabChangeCause.Code"/>, <see cref="TabChangeCause.Click"/>, <see cref="TabChangeCause.Automation"/>;
    /// <see cref="TabChangeCause.Unexplained"/> when none does.
    /// </returns>
    public static TabChangeCause Classify(bool panelShown, bool fromCode, bool pressedOnThatTab, bool flaggedFirst)
    {
        if (!panelShown)
        {
            return TabChangeCause.WhileHidden;
        }

        if (fromCode)
        {
            return TabChangeCause.Code;
        }

        if (pressedOnThatTab)
        {
            return TabChangeCause.Click;
        }

        return flaggedFirst ? TabChangeCause.Automation : TabChangeCause.Unexplained;
    }

    /// <summary>Whether a change with this cause stands; the other is undone (the strip goes back to the tab shown).</summary>
    /// <param name="cause">The change's cause (<see cref="Classify"/>).</param>
    /// <returns><see langword="false"/> only for <see cref="TabChangeCause.Unexplained"/>.</returns>
    public static bool IsKept(TabChangeCause cause) => cause != TabChangeCause.Unexplained;
}
