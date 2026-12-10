using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// A button that shows or hides something next to it (a disclosure button): a click, Enter or Space, or a screen
/// reader's Expand and Collapse flips <see cref="IsExpanded"/>, and screen readers hear "collapsed" or "expanded" in their
/// own language. It looks like any other button; its owner shows the state in the content (a chevron that turns).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not a <see cref="Microsoft.UI.Xaml.Controls.Primitives.ToggleButton"/>.</b> The panel's update tip has a
/// <i>What is new</i> button that unfolds the release notes inside the tip (the owner, 2026-12-10: "whats new expands the
/// tooltip"; CLAUDE.md §2.30). A toggle button draws its pressed state with the accent fill, which beside the accent
/// <i>Update and restart</i> reads as a second call to act, and tells screen readers "on" or "off", which says nothing
/// about notes that opened. A disclosure is UI Automation's ExpandCollapse pattern
/// (<see cref="ExpandCollapseButtonAutomationPeer"/>): its state words come from the screen reader, so no string of the
/// app's catalogs is needed for them.
/// </para>
/// <para>
/// <b>One way to change the state.</b> Every route ends in <see cref="IsExpanded"/>: a click (mouse, touch, Enter, Space,
/// and UI Automation's Invoke, which clicks) flips it, Expand and Collapse set it, and the owner may set it (to fold the
/// notes when the tip opens again). <see cref="ExpandedChanged"/> reports every change, whatever made it, so the owner
/// listens to that and never to <see cref="Microsoft.UI.Xaml.Controls.Primitives.ButtonBase.Click"/>.
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class ExpandCollapseButton : Button
{
    /// <summary>Identifies <see cref="IsExpanded"/>.</summary>
    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(ExpandCollapseButton), new PropertyMetadata(false, OnIsExpandedChanged));

    /// <summary>Creates a collapsed button.</summary>
    public ExpandCollapseButton()
    {
        // The click flips the state. A handler on the button's own event, held by the button: no lifetime to manage.
        Click += OnClick;
    }

    /// <summary>
    /// Raised after <see cref="IsExpanded"/> changed, whatever changed it (class remarks); the argument is the new value. Not
    /// raised when a value is set that the property already has.
    /// </summary>
    public event EventHandler<bool>? ExpandedChanged;

    /// <summary>
    /// Whether what the button discloses is shown. <see langword="false"/> (collapsed) by default. Setting it raises
    /// <see cref="ExpandedChanged"/> and tells a screen reader that follows the button the new state.
    /// </summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>Gives UI Automation a peer with the ExpandCollapse pattern next to the button's own Invoke.</summary>
    /// <returns>A new <see cref="ExpandCollapseButtonAutomationPeer"/> for this button.</returns>
    protected override AutomationPeer OnCreateAutomationPeer() => new ExpandCollapseButtonAutomationPeer(this);

    /// <summary>A click flips the state (class remarks).</summary>
    /// <param name="sender">This button.</param>
    /// <param name="e">Nothing used.</param>
    private void OnClick(object sender, RoutedEventArgs e) => IsExpanded = !IsExpanded;

    /// <summary>
    /// The state changed: the peer tells a screen reader (only when one asked for a peer already: creating one for nobody
    /// costs a peer per button), then the owner hears it.
    /// </summary>
    /// <param name="d">The button.</param>
    /// <param name="e">The change; its values are booleans.</param>
    private static void OnIsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (ExpandCollapseButton)d;
        bool wasExpanded = e.OldValue is true;
        bool isExpanded = e.NewValue is true;
        if (FrameworkElementAutomationPeer.FromElement(button) is ExpandCollapseButtonAutomationPeer peer)
        {
            peer.RaiseExpandCollapseChanged(wasExpanded, isExpanded);
        }

        button.ExpandedChanged?.Invoke(button, isExpanded);
    }
}
