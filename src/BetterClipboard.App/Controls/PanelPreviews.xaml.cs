using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The small panels beside Settings › Panel › Search box and Bottom bar (CLAUDE.md §2.92), drawn anew when what they show changes.
/// </summary>
/// <remarks>UI thread only. It holds no handler and no timer, so nothing keeps a closed Settings window alive.</remarks>
public sealed partial class PanelPreviews : UserControl
{
    /// <summary>Identifies <see cref="Previews"/>.</summary>
    public static readonly DependencyProperty PreviewsProperty =
        DependencyProperty.Register(nameof(Previews), typeof(object), typeof(PanelPreviews), new PropertyMetadata(null));

    /// <summary>Creates the view, empty until <see cref="Previews"/> is set.</summary>
    public PanelPreviews() => InitializeComponent();

    /// <summary>The small panels, from top to bottom; another list replaces them all.</summary>
    public IReadOnlyList<PanelPreviewViewModel>? Previews
    {
        get => GetValue(PreviewsProperty) as IReadOnlyList<PanelPreviewViewModel>;
        set => SetValue(PreviewsProperty, value);
    }

    /// <summary>Gives screen readers one element for all of them (<see cref="PicturePeer"/>).</summary>
    /// <returns>The peer.</returns>
    protected override AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this);
}
