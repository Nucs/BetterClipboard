using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The examples beside an area of Settings › Panel's looks (CLAUDE.md §2.87): made-up cards that change with every click on the
/// choices beside them.
/// </summary>
/// <remarks>UI thread only, like the cards it shows. It holds no handler and no timer, so nothing keeps a closed Settings window alive.</remarks>
public sealed partial class CardExamples : UserControl
{
    /// <summary>Identifies <see cref="Examples"/>.</summary>
    public static readonly DependencyProperty ExamplesProperty =
        DependencyProperty.Register(nameof(Examples), typeof(object), typeof(CardExamples), new PropertyMetadata(null));

    /// <summary>Creates the view, empty until <see cref="Examples"/> is set.</summary>
    public CardExamples() => InitializeComponent();

    /// <summary>
    /// The examples, from top to bottom. Set once by the page: the cards in them change in place afterwards.
    /// </summary>
    public IReadOnlyList<CardExampleViewModel>? Examples
    {
        get => GetValue(ExamplesProperty) as IReadOnlyList<CardExampleViewModel>;
        set => SetValue(ExamplesProperty, value);
    }

    /// <summary>Gives screen readers one element for all examples (<see cref="PicturePeer"/>).</summary>
    /// <returns>The peer.</returns>
    protected override AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this);
}

/// <summary>
/// A view that is only a picture, as UI Automation sees it: one named image without children. The words drawn in it would
/// otherwise be read as clipboard items, or as buttons that do nothing, on the way from a setting's title to its choices.
/// </summary>
/// <param name="owner">The view; its accessible name is the picture's.</param>
internal sealed partial class PicturePeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
{
    /// <summary>A picture, not a list to walk through.</summary>
    /// <returns><see cref="AutomationControlType.Image"/>.</returns>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

    /// <summary>The class name tools show.</summary>
    /// <returns>The view's own.</returns>
    protected override string GetClassNameCore() => Owner.GetType().Name;

    /// <summary>Leaves what is drawn out of the tree.</summary>
    /// <returns>No children.</returns>
    protected override IList<AutomationPeer> GetChildrenCore() => [];
}
