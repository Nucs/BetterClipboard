using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Views;

/// <summary>
/// Where the panel's search box is, and whether the panel ends with its bar of key hints (Settings › Panel › Search box and Bottom
/// bar, CLAUDE.md §2.92; asked for in issue #20). By default the box is behind a magnifying glass and opens in the header, so the
/// cards have its room.
/// </summary>
/// <remarks>
/// <para>
/// <b>What opens it:</b> a click on the glass, Ctrl+F, the first letter typed (whoever has the keyboard, also an input method's
/// first composition), and the keys of the search's toggles, whose state nobody would see otherwise. <b>What closes it:</b> Esc
/// and the ×, which end the search with it in one press, the glass again, and every summon. The next Esc closes the panel.
/// </para>
/// <para>
/// <b>Closed is invisible, never collapsed.</b> The box holds WinUI's focus for as long as the panel lives
/// (ClipboardFlyout.SearchFocus.cs), typing reaches it, and every key of the panel comes through it: collapsed, it would lose all
/// of that, and the first letter with it. So it waits in the header's row, over the name and the buttons, drawn at no opacity
/// and passing every click through.
/// </para>
/// <para>
/// <b>Open in the header</b> it stands in place of the name and the buttons, which stay where they are, invisible: the row keeps
/// its height, no card moves, and the tips that point at a button keep their place. <b>Open under the header</b> it takes the row
/// it always had, and the cards make room.
/// </para>
/// <para>
/// <b>Empty rows take no gap.</b> The panel's grid puts <see cref="RowGap"/> between all of its rows, an empty one's too: the row
/// after it is pulled up by as much.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>The gap between the panel's rows, in DIPs (<c>Root</c>'s row spacing in XAML).</summary>
    private const double RowGap = 8;

    /// <summary>The gap between the logo and what stands beside it, in DIPs (the header's column spacing in XAML).</summary>
    private const double HeaderGap = 8;

    /// <summary>Where the box goes, as last applied; <see langword="null"/> before the first time.</summary>
    private SearchBoxPlace? searchPlace;

    /// <summary>Whether the user opened the box behind the glass; means nothing while it is always there.</summary>
    private bool searchOpen;

    /// <summary>
    /// The message the bottom bar carries right now (<see cref="ShowInBar"/>), or <see langword="null"/>: the bar shows for it even
    /// when Settings hides it.
    /// </summary>
    private string? barMessage;

    /// <summary>Whether the user can see the search box.</summary>
    private bool SearchBoxShows => searchOpen || searchPlace == SearchBoxPlace.Always;

    /// <summary>
    /// Puts the box and the bar where Settings says, and wires what opens the box and what ends a message in the bar
    /// (constructor, once; before the header's buttons are applied, which count the glass).
    /// </summary>
    private void InitializeSearchPlace()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(FlyoutViewModel.SearchText) when !string.IsNullOrEmpty(ViewModel.SearchText):
                    OpenSearchBox();
                    break;

                // Only while the panel shows: a summon sets the toggles as they were left, and that is nobody's key.
                case nameof(FlyoutViewModel.MatchCase) or nameof(FlyoutViewModel.WholeWord) or nameof(FlyoutViewModel.UseRegex) or nameof(FlyoutViewModel.FuzzyState) when presented:
                    OpenSearchBox();
                    break;

                case nameof(FlyoutViewModel.StatusText) when barMessage is not null && ViewModel.StatusText != barMessage:
                    barMessage = null;
                    ApplyBottomBar();
                    break;
            }
        };

        // An input method composes in the box before any text of it counts as typed: its first letters would be drawn into an
        // invisible box. The text box is a part of the box's template, which is there once the box is loaded.
        SearchBox.Loaded += (_, _) =>
        {
            if (SearchFocusTarget() is TextBox box)
            {
                box.TextCompositionStarted -= SearchTextBox_CompositionStarted;
                box.TextCompositionStarted += SearchTextBox_CompositionStarted;
            }
        };

        ApplySearchBoxPlace();
        ApplyBottomBar();
    }

    /// <summary>
    /// Puts the search box where Settings › Panel › Search box says, behind the glass or not. Called by the controller after
    /// every settings change; nothing happens while the place is the same. A box the user has open stays open.
    /// </summary>
    public void ApplySearchBoxPlace()
    {
        var wanted = controller.Settings.Current.SearchBoxPlaceValue;
        if (wanted == searchPlace)
        {
            return;
        }

        searchPlace = wanted;
        bool hasGlass = SearchBoxPlaces.HasGlass(wanted);
        SearchGlass.Visibility = SearchCloseButton.Visibility = hasGlass ? Visibility.Visible : Visibility.Collapsed;
        FitSearchClearButton();
        ViewModel.UseSearchPlace(wanted);

        // Always there with a search in it, and now behind a glass: it stays in sight.
        searchOpen = hasGlass && !string.IsNullOrEmpty(ViewModel.SearchText);
        LayOutSearchBox();
    }

    /// <summary>
    /// Shows or hides the bar at the panel's end as Settings › Panel › Bottom bar says; hidden, the cards take its room. A message
    /// in it (<see cref="ShowInBar"/>) shows it either way, and so do selected cards, whose bar stands in its place
    /// (ClipboardFlyout.SelectionBar.cs). Called by the controller after every settings change.
    /// </summary>
    public void ApplyBottomBar()
    {
        bool shows = controller.Settings.Current.ShowBottomBar || barMessage is not null || !cardSelection.IsEmpty;
        PutSelectionInBar();
        var visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        if (BottomBar.Visibility != visibility)
        {
            BottomBar.Visibility = visibility;
            var margin = ItemsList.Margin;
            ItemsList.Margin = new Thickness(margin.Left, margin.Top, margin.Right, shows ? 0 : -RowGap);
            if (shows)
            {
                KeepBarOutOfClick();
            }
            else
            {
                LetBarTakeClicks(anyway: true);
            }
        }
    }

    /// <summary>
    /// Says something in the bottom bar that nothing else in the panel says: a command that did not run, a file that is gone. It
    /// stays until the bar has something else to say, and a bar hidden in Settings shows as long.
    /// </summary>
    /// <param name="message">The words, in the interface language.</param>
    private void ShowInBar(string message)
    {
        barMessage = message;
        ViewModel.StatusText = message;
        ApplyBottomBar();
    }

    /// <summary>Shows the search box, if it is behind the glass and not open yet. The keyboard is where it was: typing searches either way.</summary>
    private void OpenSearchBox()
    {
        if (!SearchBoxShows)
        {
            searchOpen = true;
            LayOutSearchBox();
        }
    }

    /// <summary>Puts the box back behind the glass; no-op where it is always there. The search in it is the caller's business.</summary>
    private void CloseSearchBox()
    {
        if (searchOpen)
        {
            searchOpen = false;
            LayOutSearchBox();
        }
    }

    /// <summary>
    /// Ends the search: the box empties, the whole list comes back at once, and the box goes behind its glass again. What Esc, the
    /// × and the glass do.
    /// </summary>
    /// <returns>Whether there was anything to end; Esc closes the panel otherwise.</returns>
    private bool EndSearch()
    {
        bool searched = !string.IsNullOrEmpty(ViewModel.SearchText);
        if (!searched && !searchOpen)
        {
            return false;
        }

        if (searched)
        {
            // At once, not 0.4 s later: ending the search is no typing (ClipboardFlyout.SearchDelay.cs).
            ViewModel.ClearSearch();
        }

        CloseSearchBox();
        return true;
    }

    /// <summary>
    /// Puts the box, what it covers and the row below it where the state of the moment says (see the class remarks). Idempotent,
    /// and called again when the groups column opens or closes, since the header's logo is wider then.
    /// </summary>
    private void LayOutSearchBox()
    {
        bool shows = SearchBoxShows;
        bool ownRow = shows && searchPlace != SearchBoxPlace.InHeader;
        bool coversHeader = shows && !ownRow;

        Grid.SetRow(SearchBox, ownRow ? 1 : 0);

        // In the header beside the logo, which stands in the groups column while that is open.
        SearchBox.Margin = new Thickness(ownRow || groupsPaneOpen ? 0 : LogoClosedDip + HeaderGap, 0, 0, 0);
        SearchBox.Opacity = shows ? 1 : 0;
        SearchBox.IsHitTestVisible = shows;
        foreach (var covered in new FrameworkElement[] { TitlePanel, HeaderButtons })
        {
            covered.Opacity = coversHeader ? 0 : 1;
            covered.IsHitTestVisible = !coversHeader;
        }

        var strip = TabStrip.Margin;
        TabStrip.Margin = new Thickness(strip.Left, ownRow ? 0 : -RowGap, strip.Right, strip.Bottom);
        SearchGlass.Style = (Style)Application.Current.Resources[searchOpen ? "IconButtonActiveStyle" : "IconButtonStyle"];

        // The caret the panel draws for a search it has no keyboard for goes and comes with the box (ClipboardFlyout.SearchCaret.cs).
        QueueSearchCaretUpdate(restartBlink: true);
    }

    /// <summary>
    /// With the glass the box has a × of its own, at its end and always there, which also closes it: the one of WinUI's template,
    /// which shows beside the toggles while the box has the keyboard and a text, gives way.
    /// </summary>
    /// <remarks>
    /// Squeezed to no width, not collapsed: the template's own states set its visibility. Also called when the button is found
    /// (<see cref="HookSearchClearButton"/>), once the box is loaded.
    /// </remarks>
    private void FitSearchClearButton()
    {
        if (searchClearButton is { } button)
        {
            button.MaxWidth = searchPlace == SearchBoxPlace.Always ? double.PositiveInfinity : 0;
        }
    }

    /// <summary>
    /// The magnifying glass: opens the search box, or ends the search and closes it. In a pinned panel that has left its keys to the
    /// app, the words typed next are for the box all the same (<see cref="TakeKeysAgain"/>), until it closes.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void SearchGlass_Click(object sender, RoutedEventArgs e)
    {
        if (EndSearch())
        {
            LeaveKeysAgain();
        }
        else
        {
            OpenSearchBox();
            TakeKeysAgain();
        }
    }

    /// <summary>The × at the end of a search box behind a glass.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void SearchCloseButton_Click(object sender, RoutedEventArgs e)
    {
        EndSearch();
        LeaveKeysAgain();
    }

    /// <summary>An input method started composing in the search box: it must be seen.</summary>
    /// <param name="sender">The search box's text box.</param>
    /// <param name="args">Unused.</param>
    private void SearchTextBox_CompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) => OpenSearchBox();
}
