using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The sample cards above the boxes of Settings › Panel › What cards show (CLAUDE.md §2.87): one of every kind the panel lists,
/// redrawn at every tick. Only a picture of cards: the mouse passes through, the keyboard skips it, and a screen reader hears one
/// name instead of eight made-up copies.
/// </summary>
/// <remarks>UI thread only, like the cards it shows. It holds no handler and no timer, so nothing keeps a closed Settings window alive.</remarks>
public sealed partial class CardSamplesView : UserControl
{
    /// <summary>The cards shown, or <see langword="null"/> before they are set.</summary>
    private IReadOnlyList<ClipItemViewModel>? cards;

    /// <summary>Creates the view, empty until <see cref="Cards"/> is set.</summary>
    public CardSamplesView() => InitializeComponent();

    /// <summary>
    /// The cards, in the order of the view's places (<see cref="SettingsViewModel.CardSampleCards"/>). A plain property, set once
    /// by the page's x:Bind: the cards change in place afterwards.
    /// </summary>
    /// <remarks>Fewer cards than places leave the last places empty; more are not shown (a unit test counts both).</remarks>
    public IReadOnlyList<ClipItemViewModel>? Cards
    {
        get => cards;
        set
        {
            cards = value;
            for (int place = 0; place < SampleGrid.Children.Count; place++)
            {
                ((ContentControl)SampleGrid.Children[place]).Content = value is not null && place < value.Count ? value[place] : null;
            }
        }
    }

    /// <summary>Gives screen readers one element for the whole view (<see cref="SamplesPeer"/>).</summary>
    /// <returns>The peer.</returns>
    protected override AutomationPeer OnCreateAutomationPeer() => new SamplesPeer(this);

    /// <summary>
    /// The view as UI Automation sees it: a named picture without children. The samples' texts would otherwise be read as
    /// clipboard items on the way from the setting's title to its boxes.
    /// </summary>
    /// <param name="owner">The view.</param>
    private sealed partial class SamplesPeer(CardSamplesView owner) : FrameworkElementAutomationPeer(owner)
    {
        /// <summary>A picture of cards, not a list to walk through.</summary>
        /// <returns><see cref="AutomationControlType.Image"/>.</returns>
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        /// <summary>The class name tools show.</summary>
        /// <returns>The view's name.</returns>
        protected override string GetClassNameCore() => nameof(CardSamplesView);

        /// <summary>Leaves the drawn cards out of the tree.</summary>
        /// <returns>No children.</returns>
        protected override IList<AutomationPeer> GetChildrenCore() => [];
    }
}
