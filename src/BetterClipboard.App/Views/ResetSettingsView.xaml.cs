using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BetterClipboard.App.Views;

/// <summary>
/// The content of the dialog of <em>Reset all settings</em> (CLAUDE.md §2.97): the settings with their old and new values, and the box for
/// the ones whose defaults can delete something. The window owns the dialog and its buttons; this view only shows the model.
/// </summary>
public sealed partial class ResetSettingsView : UserControl
{
    /// <summary>Creates the view over a model.</summary>
    /// <param name="viewModel">The dialog's model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="viewModel"/> is <see langword="null"/>.</exception>
    public ResetSettingsView(ResetSettingsViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
    }

    /// <summary>The model x:Bind reads.</summary>
    public ResetSettingsViewModel ViewModel { get; }

    /// <summary>x:Bind helper: visible when the text is non-empty.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The visibility.</returns>
    public Visibility HasText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>x:Bind helper: visible when <paramref name="value"/> is true.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The visibility.</returns>
    public Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Has a screen reader say the note under the box, or the error, after it changed: both change away from the keyboard, and one of
    /// them says what is about to be deleted.
    /// </summary>
    /// <param name="error">Whether the error changed; otherwise the note.</param>
    public void Announce(bool error)
    {
        var line = error ? ErrorText : NoteText;
        if (line.Text.Length > 0 && (FrameworkElementAutomationPeer.FromElement(line) ?? FrameworkElementAutomationPeer.CreatePeerForElement(line)) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>
    /// Brings what the ticked box deletes into view. In a very low window it stands out of sight, below the settings that wait for the
    /// box, and nobody may agree to it unread. Call it once the note has its new words.
    /// </summary>
    public void ShowNote()
    {
        // The words may have made the note taller: its new place counts, not the last one.
        UpdateLayout();
        NoteText.StartBringIntoView();
    }

    /// <summary>Hands the height the dialog has on to the lines, which cannot see it from inside their scroller.</summary>
    /// <param name="availableSize">What the dialog has for its content: finite, and what needs more is cut off.</param>
    /// <returns>What the content wants of it.</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        Lines.Room = availableSize.Height;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>
    /// Something in the dialog got another size: whether the list, or all the lines, scroll is known now, and only what scrolls is a
    /// stop for the keyboard.
    /// </summary>
    /// <param name="sender">A scroller or the lines.</param>
    /// <param name="e">Its size.</param>
    private void Lines_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ChangesScroller.IsTabStop = ChangesScroller.ScrollableHeight > 0;
        LinesScroller.IsTabStop = LinesScroller.ScrollableHeight > 0;
    }
}
