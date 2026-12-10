using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace BetterClipboard.App.Controls;

/// <summary>
/// UI Automation's view of an <see cref="ExpandCollapseButton"/>: a button (its Invoke clicks it, as for any button) that
/// also has the ExpandCollapse pattern, so screen readers say "collapsed" or "expanded" and can expand or collapse it
/// without clicking.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a peer of its own.</b> WinUI's <see cref="ButtonAutomationPeer"/> has only Invoke: a screen reader would hear "What
/// is new, button" and never whether the notes are open. The pattern's state words come from the screen reader itself, in
/// the user's language.
/// </para>
/// <para>
/// <b>Partial on purpose.</b> C#/WinRT generates the interface tables of a class that implements a WinRT interface
/// (<see cref="IExpandCollapseProvider"/>) at build time only for a partial class; without that, the provider would depend
/// on runtime code generation.
/// </para>
/// <para>UI thread only: UI Automation calls a WinUI peer on the UI thread.</para>
/// </remarks>
internal sealed partial class ExpandCollapseButtonAutomationPeer : ButtonAutomationPeer, IExpandCollapseProvider
{
    /// <summary>The button this peer describes.</summary>
    private readonly ExpandCollapseButton owner;

    /// <summary>Creates the peer of a button.</summary>
    /// <param name="owner">The button.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is <see langword="null"/>.</exception>
    public ExpandCollapseButtonAutomationPeer(ExpandCollapseButton owner)
        : base(owner ?? throw new ArgumentNullException(nameof(owner)))
    {
        this.owner = owner;
    }

    /// <summary>The button's state as UI Automation names it.</summary>
    public ExpandCollapseState ExpandCollapseState => StateOf(owner.IsExpanded);

    /// <summary>Shows what the button discloses, as a click would when it is collapsed. Does nothing on a disabled button.</summary>
    public void Expand()
    {
        // A disabled control takes no input from anyone; a click would not reach it either.
        if (owner.IsEnabled)
        {
            owner.IsExpanded = true;
        }
    }

    /// <summary>Hides what the button discloses, as a click would when it is expanded. Does nothing on a disabled button.</summary>
    public void Collapse()
    {
        if (owner.IsEnabled)
        {
            owner.IsExpanded = false;
        }
    }

    /// <summary>
    /// Tells UI Automation clients the state changed, so a screen reader that follows the button says the new state.
    /// </summary>
    /// <param name="wasExpanded">The state before.</param>
    /// <param name="isExpanded">The state now.</param>
    internal void RaiseExpandCollapseChanged(bool wasExpanded, bool isExpanded) =>
        RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf(wasExpanded), StateOf(isExpanded));

    /// <summary>Answers the ExpandCollapse pattern with this peer; every other pattern as a button does (Invoke).</summary>
    /// <param name="patternInterface">The pattern asked for.</param>
    /// <returns>This peer for ExpandCollapse; otherwise the button peer's answer.</returns>
    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);

    /// <summary>UI Automation's name for a state.</summary>
    /// <param name="expanded">Whether the button is expanded.</param>
    /// <returns><see cref="ExpandCollapseState.Expanded"/> or <see cref="ExpandCollapseState.Collapsed"/>.</returns>
    private static ExpandCollapseState StateOf(bool expanded) => expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
}
