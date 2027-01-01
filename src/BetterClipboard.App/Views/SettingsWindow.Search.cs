using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings' search box (CLAUDE.md §2.43; the owner's request, 2026-11-09: "search to settings which fuzzly match to
/// anything of that setting", and the choice "Filter the page"): while there is text, the page keeps only the settings that
/// match, in their usual order under their section titles, with the matched letters highlighted wherever the page shows them,
/// and a count next to the box. The side menu keeps the same settings (<c>SettingsWindow.Menu.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>What a setting is searched by:</b> its title, description, section and translator-written keywords, and everything
/// else on its card — button and option texts, status lines, list rows (<see cref="ISearchableItem"/>), accessible names
/// and placeholders — plus the English those were translated from (<see cref="UiText.EnglishOf"/>). Switches' On/Off are
/// left out: "on" would find every card. The matching itself is Core's <see cref="SettingsSearch"/>.
/// </para>
/// <para>
/// <b>What is marked:</b> every text the page shows (the owner, 2026-12-24: "we highlight matches in settings page everywhere";
/// until then only titles and descriptions). A setting found by a text it does not show (a keyword, an option of a closed list,
/// a tooltip) says so in a line of its own (<see cref="SettingsCard.ShowFoundAs"/>): each word of the query is either marked on
/// the card or named there.
/// </para>
/// <para>
/// <b>When the page follows the box:</b> 0.4 s after the text's last typed change, every change starting the wait again
/// (<see cref="SearchDelay.AfterTyping"/>, the panel's own wait; the owner's request, 2026-12-04: "wait 0.4s with no input to
/// activate", asked for the panel and Settings both; CLAUDE.md §2.76), so the page stays as it is while the user types.
/// Esc, the box's × and a notification's way to a card end the search at once (<see cref="ClearSearchNow"/>): they do not
/// type, and a caller may scroll right after (<see cref="ShowHistoryBudget"/>).
/// </para>
/// <para>
/// <b>Why the box's text property and not its <c>TextChanged</c>:</b> WinUI's <see cref="AutoSuggestBox"/> raises
/// <c>TextChanged</c> from a timer of its own, 150 ms after the inner text box's last change, so keys typed less than
/// 150 ms apart come as one event; its <see cref="AutoSuggestBox.Text"/> follows every change at once (microsoft-ui-xaml,
/// <c>AutoSuggestBox_Partial.cpp</c>: <c>s_textChangedEventTimerDuration</c>, <c>OnTextBoxTextChanged</c>). Measured
/// 2026-12-04 in the test desktop with a first version that waited from <c>TextChanged</c>: keys 150 ms apart made the
/// events 300 to 450 ms apart, the wait ran out between two of them, and the page followed the box 160 ms after the last
/// key (2 runs of 3). A callback on the text property (<see cref="SearchBox_TextPropertyChanged"/>) restarts the wait at
/// every change instead.
/// </para>
/// <para>
/// <b>When the texts are read:</b> once, then again after a status, a list or a setting changed (the view model's change
/// events mark the documents stale). While a search shows, a change searches again after a quarter second, keeping the
/// scroll position — for the query the page shows, never for one still being typed; a new query scrolls to the top.
/// </para>
/// <para>
/// <b>The page's structure is the index:</b> in the page's panel, section titles are the only <see cref="TextBlock"/>
/// children and settings are the <see cref="SettingsCard"/> children, each belonging to the title before it. A new
/// section or card needs nothing else to be searchable.
/// </para>
/// </remarks>
public sealed partial class SettingsWindow
{
    /// <summary>One setting of the page: its card, its section's title and its folded texts.</summary>
    /// <param name="Card">The card.</param>
    /// <param name="Section">The title of its section, or <see langword="null"/> above the first one.</param>
    /// <param name="Document">Its searchable texts (title at index 0, description at 1: what gets highlighted).</param>
    private sealed record SearchEntry(SettingsCard Card, TextBlock? Section, SearchDocument Document);

    /// <summary>The page's settings with their texts, or <see langword="null"/> when they must be read again.</summary>
    private List<SearchEntry>? searchIndex;

    /// <summary>Where the page was scrolled when the search started, to go back there when it ends.</summary>
    private double? offsetBeforeSearch;

    /// <summary>Searches again a quarter second after the last change of a status or setting while a search shows.</summary>
    private DispatcherQueueTimer? searchRefresh;

    /// <summary>
    /// Filters the page by the box's text once it stayed unchanged for <see cref="SearchDelay.AfterTyping"/> after a typed
    /// change; every typed change starts it again (CLAUDE.md §2.76).
    /// </summary>
    private DispatcherQueueTimer? searchTyping;

    /// <summary>
    /// The text the page is filtered by: the box's text once its wait ended, or empty at once when the search was ended
    /// (<see cref="ClearSearchNow"/>). Empty: the whole page. While the user types, it is the query before, which a status
    /// refresh keeps applying.
    /// </summary>
    private string appliedSearchText = string.Empty;

    /// <summary>
    /// The token of <see cref="SearchBox_TextPropertyChanged"/> on the box's <see cref="AutoSuggestBox.TextProperty"/>, to
    /// take the callback off when the window closes (<see cref="CloseSearch"/>).
    /// </summary>
    private long searchTextCallback;

    /// <summary>
    /// The × button of the box's text box (<c>DeleteButton</c> in its template) once found and hooked
    /// (<see cref="HookSearchClearButton"/>); <see langword="null"/> before the template is applied.
    /// </summary>
    private Button? searchClearButton;

    /// <summary>
    /// Set when the window closes (<see cref="CloseSearch"/>): from then on every handler of the search returns at once, and
    /// the timers are gone.
    /// </summary>
    /// <remarks>
    /// Found 2026-12-04 in the test desktop: the × was clicked and the window closed right after it. The box's own text
    /// change (then still its <c>TextChanged</c>, raised 150 ms late) arrived after <see cref="OnClosed"/>, and <c>Stop</c> on
    /// the typing timer threw <see cref="ObjectDisposedException"/> ("Unhandled UI exception" in the log): the timer's WinRT
    /// reference had already been released. Most likely the closed window's managed objects were finalized while the box still
    /// had its change queued, since the window can be collected once it closes (CLAUDE.md §2.45) <b>[inferred]</b>. So
    /// <see cref="CloseSearch"/> also takes the box's text callback off, and this flag covers anything raised anyway.
    /// </remarks>
    private bool searchClosed;

    /// <summary>The highlight's background (the accent, translucent), made once.</summary>
    private Brush? highlightBrush;

    /// <summary>
    /// The text blocks that carry marks now, beyond the ones a card marks itself: what to clear before the next marks. A text
    /// block of a list that was built again meanwhile is no longer on the page; clearing it does no harm.
    /// </summary>
    private readonly List<TextBlock> markedTexts = [];

    /// <summary>
    /// Wires the search to the view model (created in the constructor): any change of a property or a list marks the
    /// settings' texts stale.
    /// </summary>
    private void InitializeSearch()
    {
        searchRefresh = DispatcherQueue.CreateTimer();
        searchRefresh.Interval = TimeSpan.FromMilliseconds(250);
        searchRefresh.IsRepeating = false;
        searchRefresh.Tick += SearchRefresh_Tick;
        searchTyping = DispatcherQueue.CreateTimer();
        searchTyping.Interval = SearchDelay.AfterTyping;
        searchTyping.IsRepeating = false;
        searchTyping.Tick += SearchTyping_Tick;

        // Every change of the box's text, as it happens: the box's own TextChanged comes 150 ms late and folds quick keys into
        // one event (see the class remarks).
        searchTextCallback = SearchBox.RegisterPropertyChangedCallback(AutoSuggestBox.TextProperty, SearchBox_TextPropertyChanged);

        // The × belongs to the text box's template: looked for when the box loads (SearchBox_Loaded) and, should the template
        // come later, when it first takes the keyboard (the only time the × shows).
        SearchBox.GotFocus += SearchBox_GotFocus;
        ViewModel.PropertyChanged += OnViewModelChangedForSearch;
        ViewModel.Hotkeys.CollectionChanged += OnListChangedForSearch;
        ViewModel.Forgotten.CollectionChanged += OnListChangedForSearch;
    }

    /// <summary>
    /// Stops the search's timers and unsubscribes (window closing), the timers' <c>Tick</c> and the box's text callback
    /// included; afterwards the search's handlers do nothing (<see cref="searchClosed"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The <c>Tick</c> must go, not only the timer stop: a <see cref="DispatcherQueueTimer"/> is a plain WinRT object that
    /// WinUI's reference tracking does not see through, so its handler (which holds this window) and this window's
    /// reference to the timer form a cycle across the native boundary that no garbage collection can break. Measured
    /// 2026-11-12: every Settings window ever closed stayed in memory with its whole XAML tree, 17 to 22 MB each
    /// (<see cref="OnClosed"/>).
    /// </para>
    /// <para>
    /// The box's text callback goes too, and the timers are dropped: a text change the box still had queued when the window
    /// closed reached a released timer (<see cref="searchClosed"/>).
    /// </para>
    /// </remarks>
    private void CloseSearch()
    {
        searchClosed = true;
        SearchBox.UnregisterPropertyChangedCallback(AutoSuggestBox.TextProperty, searchTextCallback);
        if (searchRefresh is { } timer)
        {
            timer.Stop();
            timer.Tick -= SearchRefresh_Tick;
            searchRefresh = null;
        }

        if (searchTyping is { } typing)
        {
            typing.Stop();
            typing.Tick -= SearchTyping_Tick;
            searchTyping = null;
        }

        SearchBox.GotFocus -= SearchBox_GotFocus;
        if (searchClearButton is { } clear)
        {
            clear.Click -= SearchClear_Click;
            searchClearButton = null;
        }

        ViewModel.PropertyChanged -= OnViewModelChangedForSearch;
        ViewModel.Hotkeys.CollectionChanged -= OnListChangedForSearch;
        ViewModel.Forgotten.CollectionChanged -= OnListChangedForSearch;
        markedTexts.Clear();
    }

    /// <summary>
    /// The fonts per place were unfolded or folded while a search shows: their texts can be marked now, or no longer explain why
    /// the setting was found. Searches again soon, once the rows are there.
    /// </summary>
    /// <param name="sender">The expander.</param>
    /// <param name="args">Unused.</param>
    private void FontPlaces_Toggled(Expander sender, object args) => MarkSearchStale();

    /// <summary>
    /// The quarter second after the last change passed while a search shows: search again, keeping the position (nothing once
    /// the window closed).
    /// </summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void SearchRefresh_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (!searchClosed)
        {
            ApplySearch(scrollToTop: false);
        }
    });

    /// <summary>
    /// The box's text stayed unchanged for <see cref="SearchDelay.AfterTyping"/> after the user typed: the page follows it now
    /// (a new query: from the top). Nothing once the window closed.
    /// </summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Nothing.</param>
    private void SearchTyping_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        if (searchClosed)
        {
            return;
        }

        appliedSearchText = SearchBox.Text;
        ApplySearch(scrollToTop: true);
    });

    /// <summary>A status or setting changed: its card's texts may have; search again soon if a search shows.</summary>
    /// <param name="sender">The view model.</param>
    /// <param name="e">Which property.</param>
    private void OnViewModelChangedForSearch(object? sender, PropertyChangedEventArgs e) => MarkSearchStale();

    /// <summary>A shortcut or forgotten row came or went: search again soon if a search shows.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">The change.</param>
    private void OnListChangedForSearch(object? sender, NotifyCollectionChangedEventArgs e) => MarkSearchStale();

    /// <summary>
    /// Drops the read texts and, while a search shows, searches again after a quarter second (changes come in bursts) — for
    /// the query the page shows, not for a text still being typed (<see cref="appliedSearchText"/>).
    /// </summary>
    private void MarkSearchStale()
    {
        searchIndex = null;
        if (!searchClosed && !SettingsSearchQuery.Parse(appliedSearchText).IsEmpty)
        {
            searchRefresh?.Stop();
            searchRefresh?.Start();
        }
    }

    /// <summary>
    /// Turns the spelling checker and text prediction off in the box's inner text box: product names a search is typed for
    /// ("claude", "sharex", "pwsh") were underlined in red as misspelled, which reads as an error in a search box (the test
    /// desktop, 2026-11-09). Done in code, not with a replaced <see cref="AutoSuggestBox.TextBoxStyle"/>: a style built on
    /// WinUI's own key would fail to load the whole window if a later WinUI renamed it, while this only finds nothing.
    /// </summary>
    /// <param name="sender">The search box.</param>
    /// <param name="e">Event data.</param>
    private void SearchBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (FindDescendant<TextBox>(SearchBox) is { } box)
        {
            box.IsSpellCheckEnabled = false;
            box.IsTextPredictionEnabled = false;
        }

        HookSearchClearButton();
    }

    /// <summary>The box took the keyboard: the × shows from now on, so its button exists if it did not at the box's load.</summary>
    /// <param name="sender">The search box.</param>
    /// <param name="e">Unused.</param>
    private void SearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (searchClearButton is null)
        {
            HookSearchClearButton();
        }
    }

    /// <summary>
    /// Finds the box's × button and makes its click clear the search at once (<see cref="SearchClear_Click"/>); a button
    /// found before is let go first. Does nothing while the template is not applied yet, and once the window closed (a late
    /// <c>Loaded</c> must not hook a button <see cref="CloseSearch"/> already let go of).
    /// </summary>
    private void HookSearchClearButton()
    {
        if (searchClosed
            || FindNamedDescendant<Button>(SearchBox, "DeleteButton") is not { } button
            || ReferenceEquals(button, searchClearButton))
        {
            return;
        }

        if (searchClearButton is not null)
        {
            searchClearButton.Click -= SearchClear_Click;
        }

        searchClearButton = button;
        button.Click += SearchClear_Click;
    }

    /// <summary>
    /// The box's ×: the box empties its own text too, a change that would otherwise wait out
    /// <see cref="SearchDelay.AfterTyping"/> like typing. Ending the search is no typing, so the whole page comes back at once
    /// (<see cref="ClearSearchNow"/>); the box's change that follows then finds the page showing its text.
    /// </summary>
    /// <param name="sender">The × button.</param>
    /// <param name="e">Unused.</param>
    private void SearchClear_Click(object sender, RoutedEventArgs e) => ClearSearchNow();

    /// <summary>
    /// Ends the search at once: nothing waits any more, the whole page comes back where it was before the search
    /// (<see cref="EndSearch"/>), and the box empties. Esc, the × and <see cref="ShowHistoryBudget"/> come here; nothing once
    /// the window closed.
    /// </summary>
    /// <remarks>
    /// The page is restored before the box is emptied: the box's change then finds the page showing its (empty) text and
    /// starts no wait (<see cref="SearchBox_TextPropertyChanged"/>). It also ends a search that only waits: text erased by
    /// typing, whose wait has not run out yet, while the page still shows the query before.
    /// </remarks>
    private void ClearSearchNow()
    {
        if (searchClosed)
        {
            return;
        }

        searchTyping?.Stop();
        appliedSearchText = string.Empty;
        ApplySearch(scrollToTop: true);
        if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
        }
    }

    /// <summary>Depth-first search of the visual tree for an element of a type and a name (a template part).</summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="root">Where to start.</param>
    /// <param name="name">The element's <see cref="FrameworkElement.Name"/>.</param>
    /// <returns>The first such descendant, or <see langword="null"/>.</returns>
    private static T? FindNamedDescendant<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            if (FindNamedDescendant<T>(child, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>Depth-first search of the visual tree.</summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="root">Where to start.</param>
    /// <returns>The first descendant of type <typeparamref name="T"/>, or <see langword="null"/>.</returns>
    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// The box's text changed (every change, as it happens): the page follows once the text stayed unchanged for
    /// <see cref="SearchDelay.AfterTyping"/>, every change starting the wait again (CLAUDE.md §2.76); back to the text the page
    /// shows, nothing waits any more.
    /// </summary>
    /// <param name="sender">The search box.</param>
    /// <param name="dp">The box's <see cref="AutoSuggestBox.TextProperty"/>.</param>
    /// <remarks>
    /// <para>
    /// Only typing (and the × the box empties itself with) reaches the wait: code that ends the search restores the page
    /// first (<see cref="ClearSearchNow"/>), so its change finds the page showing the box's text. That matters to
    /// <see cref="ShowHistoryBudget"/>, which scrolls to a card right after: a page restored 0.4 s later would scroll back to
    /// where the search started and undo it.
    /// </para>
    /// <para>
    /// A change that arrives after the window closed is ignored (<see cref="searchClosed"/>).
    /// </para>
    /// </remarks>
    private void SearchBox_TextPropertyChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (searchClosed)
        {
            return;
        }

        if (string.Equals(SearchBox.Text, appliedSearchText, StringComparison.Ordinal))
        {
            // Back to what the page shows (a letter typed and erased within the wait, or a search ended at once): nothing
            // waits any more.
            searchTyping?.Stop();
            return;
        }

        if (searchTyping is { } typing)
        {
            typing.Stop();
            typing.Start();
        }
        else
        {
            // Without its timer (it is made with the window, so never while the window is open) the page must still follow.
            appliedSearchText = SearchBox.Text;
            ApplySearch(scrollToTop: true);
        }
    }

    /// <summary>
    /// Esc in the box ends the search at once (the whole page comes back where it was, <see cref="ClearSearchNow"/>); with
    /// the box already empty it hands the keyboard back to the page. Handled before the box's own Esc, which only closes a
    /// suggestion list it never has.
    /// </summary>
    /// <param name="sender">The search box.</param>
    /// <param name="e">The key.</param>
    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != global::Windows.System.VirtualKey.Escape)
        {
            return;
        }

        e.Handled = true;
        if (!string.IsNullOrEmpty(SearchBox.Text) || !string.IsNullOrEmpty(appliedSearchText))
        {
            ClearSearchNow();
        }
        else
        {
            Scroller.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>Ctrl+F or Ctrl+E anywhere in the window: into the search box.</summary>
    /// <param name="sender">The accelerator.</param>
    /// <param name="args">Marked handled, so a text box under the focus does not also act on it.</param>
    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;

        // In a narrow window the menu may lie over the box.
        CloseMenuOver(FocusState.Programmatic);
        SearchBox.Focus(FocusState.Keyboard);
    }

    /// <summary>
    /// Filters the page to the query it follows (<see cref="appliedSearchText"/>): matching settings stay (highlighted), the
    /// others and empty sections go, the hero hides, and the count shows. An empty query brings everything back.
    /// </summary>
    /// <param name="scrollToTop">Whether the results start at the top (a new query) or keep the position (a refresh).</param>
    private void ApplySearch(bool scrollToTop)
    {
        var query = SettingsSearchQuery.Parse(appliedSearchText);
        if (query.IsEmpty)
        {
            EndSearch();
            return;
        }

        offsetBeforeSearch ??= Scroller.VerticalOffset;
        searchIndex ??= BuildSearchIndex();
        var brush = HighlightBrush();
        int matches = 0;
        var shownSections = new HashSet<TextBlock>();

        // Every setting is matched first: whether a fuzzy match shows depends on whether any setting has the words as
        // written (SettingsSearch.Shown).
        var results = searchIndex.Select(entry => SettingsSearch.Match(query, entry.Document)).ToArray();
        var shown = SettingsSearch.Shown(results);
        var found = new Dictionary<SettingsCard, SettingsSearchMatch>();
        ClearMarks();
        for (int i = 0; i < searchIndex.Count; i++)
        {
            var entry = searchIndex[i];
            var match = shown[i] ? results[i] : null;
            entry.Card.Visibility = match is null ? Visibility.Collapsed : Visibility.Visible;
            entry.Card.ApplySearchHighlights(match?.Spans[0] ?? [], match?.Spans[1] ?? [], match is null ? null : brush);
            if (match is not null)
            {
                matches++;
                found[entry.Card] = match;
                if (entry.Section is { } section)
                {
                    shownSections.Add(section);
                }
            }
        }

        foreach (var child in SettingsPage.Children)
        {
            if (child is TextBlock section)
            {
                section.Visibility = shownSections.Contains(section) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        Hero.Visibility = Visibility.Collapsed;
        NoMatches.Visibility = matches == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoMatchesText.Text = UiText.Format($"No setting matches “{appliedSearchText.Trim()}”.");
        Announce(matches == 0
            ? UiText.Translate("No matches")
            : UiText.Plural(matches, $"{matches:N0} setting matches", $"{matches:N0} settings match"));
        FilterMenu(query, found);
        MarkTexts(query, found, brush);
        if (scrollToTop)
        {
            Scroller.ChangeView(null, 0, null, disableAnimation: true);
        }

        // The page holds other sections now, also when it did not move: nothing else would say which one is in view.
        FollowPage();
    }

    /// <summary>
    /// Marks what was found in every text the page shows of the settings that stay, and has a setting name what it was found by
    /// where it shows nothing of it.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="found">The settings that stay, with how each was found.</param>
    /// <param name="brush">The marks' background.</param>
    private void MarkTexts(SettingsSearchQuery query, IReadOnlyDictionary<SettingsCard, SettingsSearchMatch> found, Brush brush)
    {
        // The cards that just came back have to be laid out: a list makes the texts of its rows only then.
        Scroller.UpdateLayout();
        foreach (var entry in searchIndex ?? [])
        {
            if (!found.TryGetValue(entry.Card, out var match))
            {
                continue;
            }

            var texts = SearchMarks.TextsOf(entry.Card);
            foreach (var text in texts)
            {
                if (!entry.Card.MarksItself(text) && SearchMarks.Paint(text, SettingsSearch.Mark(match, text.Text), brush))
                {
                    markedTexts.Add(text);
                }
            }

            // The section's title stands above the card, so it explains a match as well as the card's own texts do.
            var visible = texts.Select(text => text.Text).ToList();
            if (entry.Section is { } section)
            {
                visible.Add(section.Text);
                if (!markedTexts.Contains(section) && SearchMarks.Paint(section, SettingsSearch.Mark(query, section.Text), brush))
                {
                    markedTexts.Add(section);
                }
            }

            var (line, spans) = FoundAsLine(SettingsSearch.FoundAs(match, entry.Document, visible), match);
            entry.Card.ShowFoundAs(line, spans, brush);
        }
    }

    /// <summary>The line that names what a setting was found by, with that marked in it and not the line's own words.</summary>
    /// <param name="phrases">What it was found by, not shown on it; empty for none.</param>
    /// <param name="match">How it was found.</param>
    /// <returns>The line in the interface language and what to mark in it; an empty line without phrases.</returns>
    private static (string Line, IReadOnlyList<TextSpan> Spans) FoundAsLine(IReadOnlyList<string> phrases, SettingsSearchMatch match)
    {
        if (phrases.Count == 0)
        {
            return (string.Empty, []);
        }

        string names = string.Join(UiText.Translate(", "), phrases);
        string line = UiText.Format($"Also found as: {names}");

        // Where a language puts the names in its sentence is the language's affair; they stand there as they were given.
        int at = line.IndexOf(names, StringComparison.Ordinal);
        return at < 0 ? (line, []) : (line, [.. SettingsSearch.Mark(match, names).Select(span => span with { Start = span.Start + at })]);
    }

    /// <summary>Takes away the marks of the search before, and the lines that said what a setting was found by.</summary>
    private void ClearMarks()
    {
        foreach (var text in markedTexts)
        {
            SearchMarks.Paint(text, null, null);
        }

        markedTexts.Clear();
        foreach (var card in menuPlaces.Keys)
        {
            card.ShowFoundAs(string.Empty, [], null);
        }
    }

    /// <summary>Shows the whole page again, without highlights, scrolled back to where the search started.</summary>
    private void EndSearch()
    {
        searchRefresh?.Stop();
        searchTyping?.Stop();
        ClearMarks();
        foreach (var child in SettingsPage.Children)
        {
            if (child is SettingsCard card)
            {
                card.Visibility = Visibility.Visible;
                card.ApplySearchHighlights([], [], null);
            }
            else if (child is TextBlock section)
            {
                section.Visibility = Visibility.Visible;
            }
        }

        Hero.Visibility = Visibility.Visible;
        NoMatches.Visibility = Visibility.Collapsed;
        Announce(string.Empty);
        if (offsetBeforeSearch is { } offset)
        {
            offsetBeforeSearch = null;

            // The page just grew back: lay it out first, or the scroller clamps the offset to the short results page.
            Scroller.UpdateLayout();
            Scroller.ChangeView(null, offset, null, disableAnimation: true);
        }

        FilterMenu(null, new Dictionary<SettingsCard, SettingsSearchMatch>());

        // Where the page was at its top before and after the search, nothing scrolls and nothing else says what is in view.
        FollowPage();
    }

    /// <summary>
    /// Keeps the page as wide as the window allows, up to its column's <c>MaxWidth</c>, whatever it shows. The scroller
    /// lays its content out at the content's own width and centers it: with every card shown that is the whole column, but
    /// a search that leaves only short texts — or none, with the two "No setting matches" lines — made the page as narrow
    /// as those texts and pushed them to the middle of the window (seen in the test desktop, 2026-11-09).
    /// </summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">Its new size.</param>
    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double width = Math.Min(SettingsPage.MaxWidth, e.NewSize.Width - Scroller.Padding.Left - Scroller.Padding.Right);

        // Width starts as NaN (auto), which no comparison catches; a half-pixel change is not worth another layout pass.
        if (width > 0 && (double.IsNaN(SettingsPage.Width) || Math.Abs(SettingsPage.Width - width) > 0.5))
        {
            // First: the scroller reports what the new width does to its offset before the page even says that it has one.
            BeginNewWidth();
            SettingsPage.Width = width;
        }
    }

    /// <summary>Shows the count next to the box and tells a screen reader (a polite live region).</summary>
    /// <param name="text">"4 settings match", "No matches", or empty.</param>
    private void Announce(string text)
    {
        if (SearchCount.Text == text)
        {
            return;
        }

        SearchCount.Text = text;
        if (text.Length > 0 && (FrameworkElementAutomationPeer.FromElement(SearchCount) ?? FrameworkElementAutomationPeer.CreatePeerForElement(SearchCount)) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>
    /// The highlight's background: the system accent at about a third of its strength, so the matched letters stay legible
    /// in both themes (dark text on a light tint, light text on a dark one) without a per-theme brush.
    /// </summary>
    /// <returns>The brush.</returns>
    private Brush HighlightBrush()
    {
        if (highlightBrush is null)
        {
            var accent = Application.Current.Resources.TryGetValue("SystemAccentColor", out var value) && value is global::Windows.UI.Color color
                ? color
                : global::Windows.UI.Color.FromArgb(0xFF, 0x00, 0x78, 0xD4); // Windows' default blue, should the resource be missing
            highlightBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0x5C, accent.R, accent.G, accent.B));
        }

        return highlightBrush;
    }

    /// <summary>Reads every setting of the page with its section and texts (see the class remarks).</summary>
    /// <returns>The settings in page order.</returns>
    private List<SearchEntry> BuildSearchIndex()
    {
        // A text that is not made yet would not be found, and the texts are read only once.
        MakeAllLooks();
        var entries = new List<SearchEntry>();
        TextBlock? section = null;
        foreach (var child in SettingsPage.Children)
        {
            if (child is TextBlock header)
            {
                section = header;
            }
            else if (child is SettingsCard card)
            {
                entries.Add(new SearchEntry(card, section, DocumentOf(card, section)));
            }
        }

        return entries;
    }

    /// <summary>
    /// A setting's searchable texts: title (index 0) and description (index 1) first — what gets highlighted — then its
    /// section, keywords and everything else on the card, then the English of every translated text (not highlighted).
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="section">Its section's title.</param>
    /// <returns>The document.</returns>
    private static SearchDocument DocumentOf(SettingsCard card, TextBlock? section)
    {
        var fields = new List<SearchField>
        {
            new(SearchFieldKind.Header, card.Header ?? string.Empty),
            new(SearchFieldKind.Description, card.Description ?? string.Empty),
        };
        if (section?.Text is { Length: > 0 } sectionText)
        {
            fields.Add(new SearchField(SearchFieldKind.Section, sectionText));
        }

        if (card.Keywords is { Length: > 0 } keywords)
        {
            fields.Add(new SearchField(SearchFieldKind.Keywords, keywords));
        }

        var others = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { card.Header ?? string.Empty, card.Description ?? string.Empty };
        CollectTexts(card.Content, others, seen, depth: 0);
        CollectTexts(card.Footer, others, seen, depth: 0);
        fields.AddRange(others.Select(text => new SearchField(SearchFieldKind.Other, text)));

        // The English of every translated text, at its text's weight: "shortcut" finds 快捷方式's card.
        foreach (var field in fields.ToArray())
        {
            if (UiText.EnglishOf(field.Text) is { } english)
            {
                fields.Add(field with { Text = english });
            }
        }

        return new SearchDocument(fields);
    }

    /// <summary>
    /// Gathers the texts an element shows or names, recursively: text blocks and boxes, button and option contents,
    /// list rows, tooltips, accessible names. Switches give nothing, and a number box only its label (its accessible name
    /// and its header): their "On", "Off" and digits would find every card.
    /// </summary>
    /// <param name="node">An element, a content object or a string.</param>
    /// <param name="into">Receives each new text once.</param>
    /// <param name="seen">The texts gathered so far (also the card's title and description), to skip repeats.</param>
    /// <param name="depth">How deep the walk is; it stops at 16 levels, far below any card's real depth.</param>
    private static void CollectTexts(object? node, List<string> into, HashSet<string> seen, int depth)
    {
        if (node is null || depth > 16)
        {
            return;
        }

        void Add(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text) && seen.Add(text))
            {
                into.Add(text);
            }
        }

        switch (node)
        {
            case string text:
                Add(text);
                return;
            case ISearchableItem row:
                foreach (var text in row.SearchTexts)
                {
                    Add(text);
                }

                return;
            case NumberBox number:
                // Its label, never its value: its accessible name and its header. Until 2026-11-21 every number box was
                // skipped whole; the integrations' limits (CLAUDE.md §2.62) first carried their label as the box's
                // header, which a search for "unlimited" then missed (found in their live check). Their label now
                // stands above the box as a text block of its own, gathered like any other.
                Add(AutomationProperties.GetName(number));
                CollectTexts(number.Header, into, seen, depth + 1);
                return;
            case ToggleSwitch:
                return;
        }

        if (node is UIElement element)
        {
            Add(AutomationProperties.GetName(element));
            Add(AutomationProperties.GetHelpText(element));
            if (ToolTipService.GetToolTip(element) is string tip)
            {
                Add(tip);
            }
        }

        switch (node)
        {
            case TextBlock block:
                Add(block.Text);
                break;
            case TextBox box:
                Add(box.Text);
                Add(box.PlaceholderText);
                break;
            case RadioButtons choices:
                // No items control, although it takes items like one: its choices are read as a list's options are.
                CollectTexts(choices.Header, into, seen, depth + 1);
                foreach (var choice in choices.Items)
                {
                    CollectTexts(choice is ContentControl option ? option.Content : choice, into, seen, depth + 1);
                }

                break;
            case ItemsControl list:
                // Options and rows from the list's source (a combo box shows only its chosen one; rows scrolled out of a
                // bounded list are not drawn, but belong to the setting all the same).
                foreach (var item in (list.ItemsSource as IEnumerable) ?? list.Items)
                {
                    CollectTexts(item is ContentControl option ? option.Content : item, into, seen, depth + 1);
                }

                break;
            case LateContent late:
                // Its content is the view model; the texts are on what its template made (BuildSearchIndex had it made).
                CollectTexts(late.ContentTemplateRoot, into, seen, depth + 1);
                break;
            case ContentControl control:
                CollectTexts(control.Content, into, seen, depth + 1);
                break;
            case Panel panel:
                foreach (var child in panel.Children)
                {
                    CollectTexts(child, into, seen, depth + 1);
                }

                break;
            case Border border:
                CollectTexts(border.Child, into, seen, depth + 1);
                break;
        }
    }
}
