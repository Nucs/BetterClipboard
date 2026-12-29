using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// A title in Settings' side menu, a section's or a setting's (CLAUDE.md §2.93), or in the What's new window's list, a version's or
/// a feature's (§2.96): a button that goes there, and that shows whether the page is there now (<see cref="IsCurrent"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not a list's item.</b> A list selects the item the arrow keys are on, and here the mark follows the page while it
/// scrolls: two owners of one selection. A button with a state of its own has neither problem, and its template draws the state
/// with theme resources (<c>App.xaml</c>'s <c>MenuRowStyle</c> and <c>MenuSubRowStyle</c>: the visual states <c>Current</c> and <c>NotCurrent</c>).
/// </para>
/// <para>
/// A screen reader hears the state as "selected" (<see cref="SettingsMenuRowAutomationPeer"/>), in its own language: no string of
/// the catalogs is needed for it.
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class SettingsMenuRow : Button
{
    /// <summary>Identifies <see cref="IsCurrent"/>.</summary>
    public static readonly DependencyProperty IsCurrentProperty =
        DependencyProperty.Register(nameof(IsCurrent), typeof(bool), typeof(SettingsMenuRow), new PropertyMetadata(false, OnIsCurrentChanged));

    /// <summary>
    /// Whether the page shows this section or setting now. Set by the menu, never by the click itself: the page decides where it
    /// is, also when it cannot scroll all the way there.
    /// </summary>
    public bool IsCurrent
    {
        get => (bool)GetValue(IsCurrentProperty);
        set => SetValue(IsCurrentProperty, value);
    }

    /// <summary>The template came (again, after a theme change): it starts in no state of ours, so the state is shown now.</summary>
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        VisualStateManager.GoToState(this, StateName(IsCurrent), useTransitions: false);
    }

    /// <summary>Gives UI Automation a peer that says whether the page is here.</summary>
    /// <returns>A new <see cref="SettingsMenuRowAutomationPeer"/> for this title.</returns>
    protected override AutomationPeer OnCreateAutomationPeer() => new SettingsMenuRowAutomationPeer(this);

    /// <summary>The visual state for a value of <see cref="IsCurrent"/>.</summary>
    /// <param name="current">The value.</param>
    /// <returns>The state's name in the templates.</returns>
    private static string StateName(bool current) => current ? "Current" : "NotCurrent";

    /// <summary>The page came here or left: draw it, and tell a screen reader that has asked about this title before.</summary>
    /// <param name="d">The title.</param>
    /// <param name="e">The change; its values are booleans.</param>
    private static void OnIsCurrentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SettingsMenuRow)d;
        bool current = e.NewValue is true;
        VisualStateManager.GoToState(row, StateName(current), useTransitions: true);
        if (FrameworkElementAutomationPeer.FromElement(row) is SettingsMenuRowAutomationPeer peer)
        {
            peer.RaiseSelectedChanged(!current, current);
        }
    }
}

/// <summary>
/// UI Automation's view of a <see cref="SettingsMenuRow"/>: a button (its Invoke goes to the place) that is also one of a set of
/// which one is selected, the place the page shows.
/// </summary>
/// <remarks>
/// <b>Partial on purpose.</b> C#/WinRT makes the interface tables of a class that implements a WinRT interface
/// (<see cref="ISelectionItemProvider"/>) at build time only for a partial class; without that, the provider would depend on
/// runtime code generation. UI thread only: UI Automation calls a WinUI peer there.
/// </remarks>
internal sealed partial class SettingsMenuRowAutomationPeer : ButtonAutomationPeer, ISelectionItemProvider
{
    /// <summary>The title this peer describes.</summary>
    private readonly SettingsMenuRow owner;

    /// <summary>Creates the peer of a title.</summary>
    /// <param name="owner">The title.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is <see langword="null"/>.</exception>
    public SettingsMenuRowAutomationPeer(SettingsMenuRow owner)
        : base(owner ?? throw new ArgumentNullException(nameof(owner)))
    {
        this.owner = owner;
    }

    /// <summary>Whether the page shows this place now.</summary>
    public bool IsSelected => owner.IsCurrent;

    /// <summary>
    /// None: the pattern allows an item outside a selection container, and the menu as a whole is not one a client could change
    /// the selection of.
    /// </summary>
    public IRawElementProviderSimple SelectionContainer => null!;

    /// <summary>Goes to the place, as a click does: the one selected is always the one the page shows.</summary>
    public void Select()
    {
        // A disabled control takes no input from anyone; a click would not reach it either.
        if (owner.IsEnabled)
        {
            Invoke();
        }
    }

    /// <summary>Goes to the place, as <see cref="Select"/> does: only one place can be shown.</summary>
    public void AddToSelection() => Select();

    /// <summary>Does nothing: the page is always somewhere.</summary>
    public void RemoveFromSelection()
    {
    }

    /// <summary>Tells UI Automation clients that the page came to this place or left it.</summary>
    /// <param name="was">Whether it was here before.</param>
    /// <param name="now">Whether it is here now.</param>
    internal void RaiseSelectedChanged(bool was, bool now)
    {
        RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, was, now);
        if (now)
        {
            RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }

    /// <summary>Answers the SelectionItem pattern with this peer; every other pattern as a button does (Invoke).</summary>
    /// <param name="patternInterface">The pattern asked for.</param>
    /// <returns>This peer for SelectionItem; otherwise the button peer's answer.</returns>
    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);
}
