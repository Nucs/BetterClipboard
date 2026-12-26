using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// One card drawn in Settings as the panel draws it (CLAUDE.md §2.87): in the examples beside the choices, and in the small panels
/// of the search box and the bottom bar.
/// </summary>
/// <remarks>Only a picture: whoever shows it keeps the mouse away and names it for screen readers. UI thread only.</remarks>
public sealed partial class SampleCard : UserControl
{
    /// <summary>Identifies <see cref="Card"/>.</summary>
    public static readonly DependencyProperty CardProperty =
        DependencyProperty.Register(nameof(Card), typeof(ClipItemViewModel), typeof(SampleCard), new PropertyMetadata(null));

    /// <summary>Identifies <see cref="UnderMouse"/>.</summary>
    public static readonly DependencyProperty UnderMouseProperty =
        DependencyProperty.Register(nameof(UnderMouse), typeof(bool), typeof(SampleCard), new PropertyMetadata(false, OnUnderMouseChanged));

    /// <summary>Identifies <see cref="MouseVisibility"/>.</summary>
    private static readonly DependencyProperty MouseVisibilityProperty =
        DependencyProperty.Register(nameof(MouseVisibility), typeof(Visibility), typeof(SampleCard), new PropertyMetadata(Visibility.Collapsed));

    /// <summary>Creates the view, empty until <see cref="Card"/> is set.</summary>
    public SampleCard() => InitializeComponent();

    /// <summary>The card. Its own changes (another arrangement, another font) show by themselves.</summary>
    public ClipItemViewModel? Card
    {
        get => GetValue(CardProperty) as ClipItemViewModel;
        set => SetValue(CardProperty, value);
    }

    /// <summary>
    /// Whether the mouse is drawn on the card, and its box as under the mouse. What the card itself shows then is the card's
    /// (<see cref="ClipItemViewModel.SetHeld"/>).
    /// </summary>
    public bool UnderMouse
    {
        get => (bool)GetValue(UnderMouseProperty);
        set => SetValue(UnderMouseProperty, value);
    }

    /// <summary><see cref="UnderMouse"/> for the arrow and the box's layer.</summary>
    public Visibility MouseVisibility
    {
        get => (Visibility)GetValue(MouseVisibilityProperty);
        private set => SetValue(MouseVisibilityProperty, value);
    }

    /// <summary>The mouse is drawn from now on, or no more.</summary>
    /// <param name="d">The card.</param>
    /// <param name="e">The change.</param>
    private static void OnUnderMouseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SampleCard)d).MouseVisibility = e.NewValue is true ? Visibility.Visible : Visibility.Collapsed;
}
