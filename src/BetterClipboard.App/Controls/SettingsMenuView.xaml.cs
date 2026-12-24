using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using VirtualKey = Windows.System.VirtualKey;

namespace BetterClipboard.App.Controls;

/// <summary>How <see cref="SettingsMenuView"/> stands in its window.</summary>
public enum SettingsMenuLook
{
    /// <summary>Beside the page, with titles.</summary>
    Beside,

    /// <summary>A strip of icons beside the page.</summary>
    Strip,

    /// <summary>Over the page, with titles, until something is picked.</summary>
    Over,
}

/// <summary>
/// Settings' side menu (CLAUDE.md §2.93): the page's sections and the settings of the one in view, and at its foot whether copies
/// are recorded. It draws the rows the window gives it and says what the user picked; where the page is and what is open are the
/// window's (<c>SettingsWindow.Menu.cs</c>, by Core's <see cref="SettingsMenu"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Keys.</b> Tab enters the list at the title in view and leaves it with the next press. Up and Down go through the rows, Home
/// and End to its ends, Right lists a section's settings and then steps into them, Left steps back out and folds them: a tree's
/// keys. Enter or Space goes to the place. The digit keys work in the whole window, so the window has them.
/// </para>
/// <para>
/// Made with the window and gone with it: nothing outside its own tree holds it. UI thread only.
/// </para>
/// </remarks>
public sealed partial class SettingsMenuView : UserControl
{
    /// <summary>Identifies <see cref="IsCapturePaused"/>.</summary>
    public static readonly DependencyProperty IsCapturePausedProperty =
        DependencyProperty.Register(nameof(IsCapturePaused), typeof(bool), typeof(SettingsMenuView), new PropertyMetadata(false));

    /// <summary>Identifies <see cref="HistoryText"/>.</summary>
    public static readonly DependencyProperty HistoryTextProperty =
        DependencyProperty.Register(nameof(HistoryText), typeof(string), typeof(SettingsMenuView), new PropertyMetadata(string.Empty));

    /// <summary>The sections shown, as given to <see cref="Show"/>.</summary>
    private IReadOnlyList<SettingsMenuSectionViewModel> sections = [];

    /// <summary>Whether <see cref="RevealCurrent"/> already waits for the next layout: a page that scrolls asks many times a second.</summary>
    private bool revealQueued;

    /// <summary>Creates an empty menu; the window fills it once it has read its page.</summary>
    public SettingsMenuView() => InitializeComponent();

    /// <summary>The user picked a section or a setting: the page goes there.</summary>
    public event EventHandler<SettingsPlace>? Picked;

    /// <summary>The user pressed the button at the foot: pause recording, or resume it.</summary>
    public event EventHandler? PauseRequested;

    /// <summary>Whether recording is paused: the dot, the word and the button at the foot.</summary>
    public bool IsCapturePaused
    {
        get => (bool)GetValue(IsCapturePausedProperty);
        set => SetValue(IsCapturePausedProperty, value);
    }

    /// <summary>What the history holds, in a few words ("2,188 items · 1.2 GB"), under the state; cut with … when it does not fit.</summary>
    public string HistoryText
    {
        get => (string)GetValue(HistoryTextProperty);
        set => SetValue(HistoryTextProperty, value);
    }

    /// <summary>Shows the page's sections. Called once, when the window has read them.</summary>
    /// <param name="rows">The sections, in page order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
    public void Show(IReadOnlyList<SettingsMenuSectionViewModel> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        sections = rows;
        Rows.ItemsSource = rows;
    }

    /// <summary>Draws the menu for its place in the window: titles or only icons, on the window's ground or on its own.</summary>
    /// <param name="look">How it stands.</param>
    public void SetLook(SettingsMenuLook look)
    {
        foreach (var section in sections)
        {
            section.IsCompact = look == SettingsMenuLook.Strip;
        }

        VisualStateManager.GoToState(this, look.ToString(), useTransitions: false);
    }

    /// <summary>
    /// Scrolls the menu, when it is longer than its window, so far that the row in view on the page shows. Soon rather than now: a
    /// section that just opened has no rows to scroll to before the next layout.
    /// </summary>
    public void RevealCurrent()
    {
        if (revealQueued)
        {
            return;
        }

        revealQueued = true;
        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () =>
        {
            revealQueued = false;

            // Only as far as needed, and without gliding: the page beside it is moving already.
            CurrentRow()?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        });
    }

    /// <summary>Gives the keyboard to the row the page shows, or to the first one.</summary>
    /// <param name="how">How it was asked for: a key leaves a focus rectangle, a click does not.</param>
    /// <returns><see langword="false"/> when no row could take it (an empty menu).</returns>
    public bool FocusCurrent(FocusState how) => (CurrentRow() ?? FirstRow())?.Focus(how) ?? false;

    /// <summary>x:Bind helper: the green dot shows while copies are recorded.</summary>
    /// <param name="paused">Whether recording is paused.</param>
    /// <returns>The dot's visibility.</returns>
    public Visibility WhenCapturing(bool paused) => paused ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>x:Bind helper: the state in a word, the same as the chip at the top of the page.</summary>
    /// <param name="paused">Whether recording is paused.</param>
    /// <returns>The word.</returns>
    public string StatusText(bool paused) => paused ? UiText.Translate("Paused") : UiText.Translate("Capturing");

    /// <summary>x:Bind helper: what the button would do, for its tooltip and screen readers.</summary>
    /// <param name="paused">Whether recording is paused.</param>
    /// <returns>The text.</returns>
    public string PauseName(bool paused) => paused ? UiText.Translate("Resume capturing") : UiText.Translate("Pause capturing");

    /// <summary>x:Bind helper: the button's icon, a triangle to go on (Play) or two bars to stop (Pause).</summary>
    /// <param name="paused">Whether recording is paused.</param>
    /// <returns>The Segoe Fluent Icons character.</returns>
    public string PauseGlyph(bool paused) => paused ? "\uE768" : "\uE769";

    /// <summary>A row was clicked, or Enter or Space pressed on it.</summary>
    /// <param name="sender">The row; its <c>Tag</c> is what it stands for.</param>
    /// <param name="e">Click data.</param>
    private void Row_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } entry)
        {
            Picked?.Invoke(this, entry.Place);
        }
    }

    /// <summary>The button at the foot was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void Pause_Click(object sender, RoutedEventArgs e) => PauseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// The keyboard comes into the list by Tab: at the row the page shows, not at the first or last one. Within the list, for the
    /// mouse and for a screen reader that asks for a row, focus goes where it was going.
    /// </summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">Where focus comes from and where it goes.</param>
    private void Rows_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        bool byTab = args.Direction is FocusNavigationDirection.Next or FocusNavigationDirection.Previous;
        if (!byTab || IsInRows(args.OldFocusedElement) || CurrentRow() is not { } row || ReferenceEquals(row, args.NewFocusedElement))
        {
            return;
        }

        if (!args.TrySetNewFocusedElement(row))
        {
            // From the window's last control the Tab key comes round as focus handed to the window anew. WinUI refuses to send that
            // elsewhere while it is on its way, so the row takes it as soon as it is here.
            DispatcherQueue.TryEnqueueGuarded(() => row.Focus(FocusState.Keyboard));
        }
    }

    /// <summary>The list's own keys (class remarks); everything else goes on to the window.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">The key.</param>
    private void Rows_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (EntryOf(e.OriginalSource) is not { } entry)
        {
            return;
        }

        SettingsMenuEntryViewModel? next = null;
        switch (e.Key)
        {
            case VirtualKey.Tab when InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down):
                // Backwards out of the list with one press, as forwards. The settings are a list within the list, and from there
                // WinUI stops at their section's title first. Before the first row there is nothing left to stop at: the key goes
                // on from there by itself, hence not handled. In a low window that row scrolls the list to its top.
                FirstRow()?.Focus(FocusState.Keyboard);
                RevealCurrent();
                return;
            case VirtualKey.Down:
                next = Neighbor(entry, 1);
                break;
            case VirtualKey.Up:
                next = Neighbor(entry, -1);
                break;
            case VirtualKey.Home:
                next = ShownEntries().FirstOrDefault();
                break;
            case VirtualKey.End:
                next = ShownEntries().LastOrDefault();
                break;
            case VirtualKey.Right when entry is SettingsMenuSectionViewModel { IsWide: true } section:
                if (section.IsOpen)
                {
                    next = section.Settings.FirstOrDefault(setting => setting.IsShown);
                }
                else
                {
                    section.IsOpen = true;
                }

                break;
            case VirtualKey.Left when entry is SettingsMenuSectionViewModel { IsOpen: true, IsWide: true } section:
                section.IsOpen = false;
                break;
            case VirtualKey.Left when entry is SettingsMenuSettingViewModel:
                next = sections.FirstOrDefault(section => section.Place.Section == entry.Place.Section);
                break;
            default:
                return;
        }

        // Taken also at the ends of the list: an arrow that went on to the page would scroll it.
        e.Handled = true;
        if (next is not null)
        {
            RowOf(next)?.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>The rows that show, from top to bottom: sections, and the settings of those that list them.</summary>
    /// <returns>Their view models.</returns>
    private IEnumerable<SettingsMenuEntryViewModel> ShownEntries()
    {
        foreach (var section in sections.Where(section => section.IsShown))
        {
            yield return section;
            if (section.ListsSettings)
            {
                foreach (var setting in section.Settings.Where(setting => setting.IsShown))
                {
                    yield return setting;
                }
            }
        }
    }

    /// <summary>The row above or below another.</summary>
    /// <param name="entry">The row.</param>
    /// <param name="step">1 for below, -1 for above.</param>
    /// <returns>The neighbor, or <see langword="null"/> at the list's end.</returns>
    private SettingsMenuEntryViewModel? Neighbor(SettingsMenuEntryViewModel entry, int step)
    {
        var shown = ShownEntries().ToList();
        int at = shown.IndexOf(entry) + step;
        return at >= 0 && at < shown.Count ? shown[at] : null;
    }

    /// <summary>The row of the place the page shows: the setting's when it is listed, else its section's.</summary>
    /// <returns>The row, or <see langword="null"/> when the menu does not have it (a search left nothing of it).</returns>
    private SettingsMenuRow? CurrentRow() => ShownEntries().LastOrDefault(entry => entry.IsCurrent) is { } entry ? RowOf(entry) : null;

    /// <summary>The first row there is.</summary>
    /// <returns>The row, or <see langword="null"/> for an empty menu.</returns>
    private SettingsMenuRow? FirstRow() => ShownEntries().FirstOrDefault() is { } entry ? RowOf(entry) : null;

    /// <summary>The element that draws a row.</summary>
    /// <param name="entry">The row's view model.</param>
    /// <returns>The element, or <see langword="null"/> before its first layout.</returns>
    private SettingsMenuRow? RowOf(SettingsMenuEntryViewModel entry)
    {
        var section = sections.FirstOrDefault(section => section.Place.Section == entry.Place.Section);
        return section is not null && Rows.ContainerFromItem(section) is { } container ? FindRow(container, entry) : null;
    }

    /// <summary>Finds the row of an entry below an element.</summary>
    /// <param name="root">Where to look.</param>
    /// <param name="entry">The row's view model.</param>
    /// <returns>The row, or <see langword="null"/>.</returns>
    private static SettingsMenuRow? FindRow(DependencyObject root, SettingsMenuEntryViewModel entry)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is SettingsMenuRow row)
            {
                if (ReferenceEquals(row.Tag, entry))
                {
                    return row;
                }

                continue; // a row holds no other rows
            }

            if (FindRow(child, entry) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>What a row, or something inside one, stands for.</summary>
    /// <param name="source">An event's source.</param>
    /// <returns>The view model, or <see langword="null"/> when it is not in a row (an arrow).</returns>
    private static SettingsMenuEntryViewModel? EntryOf(object? source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is SettingsMenuRow row)
            {
                return row.Tag as SettingsMenuEntryViewModel;
            }
        }

        return null;
    }

    /// <summary>Whether an element is in the list.</summary>
    /// <param name="element">The element, or <see langword="null"/> (focus came from outside the window).</param>
    /// <returns><see langword="true"/> when it is.</returns>
    private bool IsInRows(DependencyObject? element)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, Rows))
            {
                return true;
            }
        }

        return false;
    }
}
