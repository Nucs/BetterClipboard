using BetterClipboard.Core.Localization;
using System.Collections.ObjectModel;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Integrations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// State of the clipboard flyout: the visible page of history, the search text and filter, the empty
/// state and the footer status. UI thread only.
/// </summary>
/// <remarks>
/// Paging: the first <see cref="PageSize"/> matches load on every show/search; more pages load as the
/// user scrolls near the end (<see cref="LoadMoreAsync"/>). Queries are cancelled when superseded
/// (typing fast), and results of stale queries are dropped so the list never shows mixed results.
/// </remarks>
public sealed partial class FlyoutViewModel : ObservableObject
{
    /// <summary>Items per page; one page comfortably overfills the flyout.</summary>
    public const int PageSize = 60;

    /// <summary>Search placeholder of the regular view (a group view names its group instead).</summary>
    public const string DefaultSearchPlaceholder = "Search everything you've copied…";

    /// <summary>
    /// Search placeholder while the box is open in the header (CLAUDE.md §2.92), in every view but a group's: beside the logo it
    /// shows about 195 DIPs of text, and <see cref="DefaultSearchPlaceholder"/> ended as "Search everything you've copi…" there.
    /// What is searched says the tab right below it; a group is no tab, so its name stays.
    /// </summary>
    public const string HeaderSearchPlaceholder = "Search…";

    /// <summary>Search placeholder of the Everything tab, where the words also narrow Everything's run history.</summary>
    public const string EverythingSearchPlaceholder = "Search files you opened in Everything…";

    private readonly AppController controller;
    private CancellationTokenSource? queryCancellation;

    /// <summary>The latest load started by <see cref="ReloadAsync"/> (it never throws), for <see cref="SettleSearchAsync"/> to await.</summary>
    private Task currentReload = Task.CompletedTask;

    /// <summary>
    /// The search text whose results the list shows — or whose search problem it shows (an invalid or too slow regular
    /// expression) — or <see langword="null"/> before the first load: when it differs from <see cref="SearchText"/>, a typed
    /// search is still waiting or loading (<see cref="IsSearchPending"/>). Set by <see cref="RaiseReloaded"/>, right before
    /// the list's subscribers hear of the new list, so they already know what it shows.
    /// </summary>
    private string? loadedSearchText;

    /// <summary>
    /// Whether the latest load still waits out <see cref="SearchDelay.AfterTyping"/> after a typed change (CLAUDE.md §2.76):
    /// set by every load as it starts (to whether it waits), cleared when its wait is over. A load that a newer one cancels
    /// never touches it again.
    /// </summary>
    private bool waitingForTyping;

    /// <summary>
    /// The search text the latest load searches, set once its wait is over (at once for a load that does not wait) and kept
    /// after it finished; <see langword="null"/> while it waits. What a key that needs the results compares with the box, so
    /// it awaits a load already searching that text instead of starting a second one (<see cref="SettleSearchAsync"/>).
    /// </summary>
    private string? searchingText;
    private int loaded;
    private bool hasMore;
    private bool loadingMore;
    private bool suppressReload;

    /// <summary>The picks behind the Everything tab's last load (their source and problem word its empty state and footer).</summary>
    private EverythingPicksResult? lastPicks;

    /// <summary>
    /// Set while the shown list holds only cards found by their title (<see cref="ClipQuery.TitleMatchesOnly"/>, the owner's
    /// rule of 2026-12-07; CLAUDE.md §2.73): how many cards it lists, and whether the history has more pages of them (the
    /// merged tabs hold every row at once). <see langword="null"/> while the list shows the search's matches as usual, or no
    /// search. Written only by a load that shows its list (a superseded one never touches it), and read by the footer
    /// (<see cref="FoundByTitleStatusText"/>), which says it instead of the counts it shows otherwise.
    /// </summary>
    private (int Count, bool More)? titleMatches;

    /// <summary>
    /// The Everything tab's merged rows of its last load, handed out as cards a page at a time as the list scrolls
    /// (<see cref="LoadMoreAsync"/>); empty outside that tab. Every pick and every stored entry since 2026-11-21 (CLAUDE.md
    /// §2.62), where the tab used to merge the 200 newest of each and had no paging.
    /// </summary>
    private RowPages<EverythingTabRow> everythingPages = RowPages<EverythingTabRow>.Empty;

    /// <summary>The next synthetic (negative) id for an Everything pick's card; continues across pages so ids stay unique.</summary>
    private long nextPickCardId = -1;

    /// <summary>
    /// The most entries one store query returns (<see cref="ClipQuery.Limit"/> is clamped to it): the step
    /// <see cref="QueryEveryEntryAsync"/> reads a merged tab's stored entries in.
    /// </summary>
    private const int StoredEntriesPerQuery = 1000;

    /// <summary>
    /// Counts the history changes the view reported (<see cref="MarkHistoryChanged"/>): a load remembers the count it
    /// started at, so a change that arrives while it runs still leaves the list marked stale.
    /// </summary>
    private int historyVersion;

    /// <summary>
    /// What the shown list was loaded for — the view and <see cref="historyVersion"/> at the start of the latest load that
    /// finished — or <see langword="null"/> before the first load. <see cref="IsListCurrent"/> compares it with now.
    /// </summary>
    private (ViewKey View, int HistoryVersion)? loadedState;

    /// <summary>
    /// Creates the view model, with the search toggles as the user last left them and its cards arranged as the settings ask,
    /// with the lines and in the font they ask for.
    /// </summary>
    /// <param name="controller">App controller (history access, settings).</param>
    public FlyoutViewModel(AppController controller)
    {
        this.controller = controller;
        ApplySavedSearchOptions();
        ApplyCardArrangement(controller.Settings.Current.CardArrangement);
        ApplyLinesPerCard(controller.Settings.Current.LinesPerCard);
        ApplyCardTitles(controller.Settings.Current.BoldCardTitles);
        ApplyTextFonts(controller.CopiedTextFonts);
    }

    /// <summary>
    /// Raised after <see cref="ReloadAsync"/> replaced the list (UI thread), so the view can restore a
    /// selection — a reload clears it, and Enter must always have an item to paste. Raised before the load's task completes,
    /// so a key that awaits the load (<see cref="SettleSearchAsync"/>) acts on what the handlers left selected.
    /// </summary>
    public event EventHandler? Reloaded;

    /// <summary>
    /// The search text whose results — or whose search problem — the list shows; <see langword="null"/> before the first
    /// load. Inside a <see cref="Reloaded"/> handler: the text the list just loaded, which the arrow keys pressed while it
    /// waited were pressed for (CLAUDE.md §2.76).
    /// </summary>
    public string? ShownSearchText => loadedSearchText;

    /// <summary>The visible cards.</summary>
    public ObservableCollection<ClipItemViewModel> Items { get; } = [];

    /// <summary>
    /// Arranges every card as asked (Settings › Panel › What cards show and Card titles, CLAUDE.md §2.87): the cards made from now
    /// on (<see cref="ClipItemViewModel.DefaultArrangement"/>) and the ones listed now, in place. UI thread only. Nothing is loaded
    /// again but a picture that shows for the first time.
    /// </summary>
    /// <remarks>
    /// Idempotent, as <see cref="ApplyLinesPerCard"/> is, and with its consequence: cards that grow or shrink move the rows below
    /// them.
    /// </remarks>
    /// <param name="arrangement">The arrangement (<see cref="Core.Settings.AppSettings.CardArrangement"/>).</param>
    public void ApplyCardArrangement(Core.Presentation.CardArrangement arrangement)
    {
        ClipItemViewModel.DefaultArrangement = arrangement;
        foreach (var item in Items)
        {
            item.ApplyArrangement(arrangement);
        }
    }

    /// <summary>
    /// Makes every card show <paramref name="lines"/> lines of its text (Settings › Panel › Lines per card, CLAUDE.md
    /// §2.57): the cards made from now on (<see cref="ClipItemViewModel.DefaultCardLines"/>) and the ones listed now, in
    /// place. UI thread only. Nothing is loaded again: every card holds a preview long enough for the most lines.
    /// </summary>
    /// <remarks>
    /// Idempotent: a card already showing that many lines raises nothing, so the settings change that calls this for an
    /// unrelated setting costs one pass over the listed cards. Taller or shorter cards move the rows below them; the next
    /// summon places the list again (<c>ClipboardFlyout.ScrollPinsOutOfView</c>).
    /// </remarks>
    /// <param name="lines">The lines per card (<see cref="Core.Settings.AppSettings.LinesPerCard"/>); kept within its bounds.</param>
    public void ApplyLinesPerCard(int lines)
    {
        int kept = Math.Clamp(lines, Core.Settings.AppSettings.MinLinesPerCard, Core.Settings.AppSettings.MaxLinesPerCard);
        ClipItemViewModel.DefaultCardLines = kept;
        foreach (var item in Items)
        {
            if (item.CardLines != kept)
            {
                item.ApplyCardLines(kept);
            }
        }
    }

    /// <summary>
    /// Draws every card's title bold or not (Settings › Panel › Card titles, CLAUDE.md §2.73): the cards made from now on
    /// (<see cref="ClipItemViewModel.DefaultTitlesBold"/>) and the ones listed now, in place. UI thread only. Idempotent: a card
    /// already drawn that way raises nothing, so the settings change that calls this for an unrelated setting costs one pass
    /// over the listed cards.
    /// </summary>
    /// <param name="bold">Whether titles are bold (<see cref="Core.Settings.AppSettings.BoldCardTitles"/>).</param>
    public void ApplyCardTitles(bool bold)
    {
        ClipItemViewModel.DefaultTitlesBold = bold;
        foreach (var item in Items)
        {
            item.ApplyTitlesBold(bold);
        }
    }

    /// <summary>
    /// Draws every card's text in the cards' font (Settings › Panel › Text font, CLAUDE.md §2.79): the cards made from now on
    /// (<see cref="ClipItemViewModel.DefaultCardFont"/>) and the ones listed now, in place. UI thread only. Idempotent: fonts
    /// that leave the cards' font as it was raise nothing, so the settings change that calls this for an unrelated setting
    /// costs one pass over the listed cards.
    /// </summary>
    /// <param name="fonts">The fonts in use (<see cref="AppController.CopiedTextFonts"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="fonts"/> is <see langword="null"/>.</exception>
    public void ApplyTextFonts(Core.Presentation.TextFontSet fonts)
    {
        var font = ClipItemViewModel.UseCardFont(fonts);
        foreach (var item in Items)
        {
            item.ApplyCardFont(font);
        }
    }

    /// <summary>
    /// Search box text. A change reloads the list once the text stayed unchanged for <see cref="SearchDelay.AfterTyping"/>
    /// (0.4 s; each change starts the wait again), so the list does not change while the user types (CLAUDE.md §2.76).
    /// Clear it with <see cref="ClearSearch"/> to show the whole list at once.
    /// </summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>
    /// Whether the list does not show the results of <see cref="SearchText"/> yet: a typed change waits out
    /// <see cref="SearchDelay.AfterTyping"/>, or its search is still loading (or failed). Up, Down, Page Up and Page Down wait
    /// for it then (<c>ClipboardFlyout.SearchDelay.cs</c>), and paging stops (<see cref="LoadMoreAsync"/>). Inside a
    /// <see cref="Reloaded"/> handler it tells whether the list just loaded shows the box's text.
    /// </summary>
    public bool IsSearchPending => SearchDelay.IsPending(waitingForTyping, loadedSearchText, SearchText);

    /// <summary>
    /// Whether the latest load still waits out <see cref="SearchDelay.AfterTyping"/> after a typed change (CLAUDE.md §2.76).
    /// A reload for another reason (a history change while the panel shows) waits as well then, so a copy landing mid-word
    /// does not search the half-typed text at once.
    /// </summary>
    public bool IsWaitingForTyping => waitingForTyping;

    /// <summary>
    /// The search box's "Aa" toggle (<see cref="SearchOptions.MatchCase"/>). Changes are remembered in settings and
    /// reload a search in progress (see <see cref="OnSearchOptionChanged"/>).
    /// </summary>
    [ObservableProperty]
    public partial bool MatchCase { get; set; }

    /// <summary>The search box's "W" toggle (<see cref="SearchOptions.WholeWord"/>); remembered like <see cref="MatchCase"/>.</summary>
    [ObservableProperty]
    public partial bool WholeWord { get; set; }

    /// <summary>
    /// The search box's ".*" toggle (<see cref="SearchOptions.Regex"/>); remembered like <see cref="MatchCase"/>. Turning it on
    /// turns FUZZ off (<see cref="FuzzyState"/>): a pattern is no spelling to forgive.
    /// </summary>
    [ObservableProperty]
    public partial bool UseRegex { get; set; }

    /// <summary>
    /// The search box's "FUZZ" toggle, three states (CLAUDE.md §2.78; issue #11; the owner's design, 2026-12-04):
    /// <see langword="false"/> off; <see langword="true"/> FUZZ — words found however they are spelled, best matches first
    /// (<see cref="SearchOptions.Fuzzy"/>); <see langword="null"/> FUZZ with its ↑ — one order from how well each entry matched
    /// and how recently it was used (<see cref="SearchOptions.FuzzyBlend"/>). Remembered like <see cref="MatchCase"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see langword="null"/> for the third state because that is how a three-state <c>ToggleButton</c> reports it
    /// (<c>IsChecked</c> = indeterminate), and its own click cycle is the owner's: off → FUZZ → ↑ → off. Alt+F walks the same
    /// cycle (<see cref="CycleFuzzy"/>).
    /// </para>
    /// <para>
    /// FUZZ and ".*" exclude each other: turning either on turns the other off, in one change (one save, one reload). "Aa" is
    /// kept but means nothing under FUZZ, which folds case (<see cref="MatchCaseEnabled"/> grays it out).
    /// </para>
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Fuzzy), nameof(FuzzyBlend), nameof(MatchCaseEnabled), nameof(FuzzyToolTip), nameof(FuzzyStatus))]
    public partial bool? FuzzyState { get; set; } = false;

    /// <summary>Whether FUZZ is on, in either of its states (<see cref="FuzzyState"/> is not <see langword="false"/>).</summary>
    public bool Fuzzy => FuzzyState != false;

    /// <summary>Whether FUZZ is in its second state, the ↑: one order from match and recency (<see cref="FuzzyState"/> null).</summary>
    public bool FuzzyBlend => FuzzyState is null;

    /// <summary>Whether "Aa" can be used: not under FUZZ, which folds case anyway (the toggle is grayed out, its state kept).</summary>
    public bool MatchCaseEnabled => !Fuzzy;

    /// <summary>
    /// FUZZ's tooltip for its current state: what it does, and what the next click (or Alt+F) does — the toggle has three
    /// states, and only the tooltip says which comes next.
    /// </summary>
    public string FuzzyToolTip => FuzzyState switch
    {
        false => UiText.Translate("Fuzzy search (Alt+F): also finds words with other accents, typos, abbreviations, words that sound alike, and words typed in another keyboard layout."),
        true => UiText.Translate("Fuzzy search: best matches first. Click again (Alt+F) to weigh in how recent each one is (↑)."),
        null => UiText.Translate("Fuzzy search ↑: one order from how well each one matches and how recent it is. Click again (Alt+F) to turn it off."),
    };

    /// <summary>
    /// FUZZ's state in words for screen readers (UI Automation's item status): a toggle's own state reads "on", "off" or
    /// "mixed", and "mixed" would say nothing about the ↑.
    /// </summary>
    public string FuzzyStatus => FuzzyState switch
    {
        false => string.Empty,
        true => UiText.Translate("Best matches first"),
        null => UiText.Translate("Match and recency as one order"),
    };

    /// <summary>
    /// The toggles as the store's <see cref="SearchOptions"/> (what <see cref="CreateQuery"/> sends). Under FUZZ only "W" goes
    /// along ("Aa" and ".*" mean nothing there), so a change of "Aa" while FUZZ is on is no change of the view.
    /// </summary>
    public SearchOptions CurrentSearchOptions => Fuzzy
        ? SearchOptions.Fuzzy
          | (FuzzyBlend ? SearchOptions.FuzzyBlend : SearchOptions.None)
          | (WholeWord ? SearchOptions.WholeWord : SearchOptions.None)
        : (MatchCase ? SearchOptions.MatchCase : SearchOptions.None)
          | (WholeWord ? SearchOptions.WholeWord : SearchOptions.None)
          | (UseRegex ? SearchOptions.Regex : SearchOptions.None);

    /// <summary>
    /// The moment a FUZZ search's ages are measured from (<see cref="ClipQuery.RankedAt"/>): set when a load starts its search,
    /// and kept for its pages (<see cref="LoadMoreAsync"/>), so the second page is ordered with the first one's clock.
    /// </summary>
    private DateTimeOffset rankedAt = DateTimeOffset.UtcNow;

    /// <summary>The search text <see cref="searchAlternates"/> were read for (<see langword="null"/>: none yet).</summary>
    private string? searchAlternatesText;

    /// <summary>The search as typed in the PC's other keyboard layouts, for <see cref="searchAlternatesText"/>.</summary>
    private IReadOnlyList<string> searchAlternates = [];

    /// <summary>
    /// Whether the regular expression in the search box is why the list is empty: it does not parse
    /// (<see cref="SearchPatternException"/>) or ran out of time (<see cref="SearchTooSlowException"/>). The ".*" toggle
    /// shows it with a red outline while it is set.
    /// </summary>
    /// <remarks>
    /// Set by <see cref="ShowSearchProblem"/>; cleared by the next load that succeeds, whatever changed (the pattern,
    /// a toggle, the tab), and by <see cref="ResetForShow"/>. Not cleared at the start of a load: while a still-invalid
    /// pattern is being typed, the outline would flicker back to normal for every keystroke's debounce.
    /// </remarks>
    [ObservableProperty]
    public partial bool HasPatternError { get; set; }

    /// <summary>Selected filter pill; changes reload.</summary>
    [ObservableProperty]
    public partial ClipFilter Filter { get; set; }

    /// <summary>Whether the empty-state panel shows.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Empty-state title.</summary>
    [ObservableProperty]
    public partial string EmptyTitle { get; set; } = string.Empty;

    /// <summary>Empty-state explanation.</summary>
    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = string.Empty;

    /// <summary>Footer text (counts).</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>
    /// The footer's key hints for the current tab (<see cref="DefaultKeyHint"/>, or <see cref="RunKeyHint"/> in the
    /// Run tab, where Ctrl+Enter runs the selected command) — or, while the arrow keys walk the groups column
    /// (<see cref="SetGroupsNavigation"/>), <see cref="GroupsKeyHint"/> or <see cref="GroupsPickKeyHint"/>.
    /// </summary>
    [ObservableProperty]
    public partial string KeyHint { get; set; } = UiText.Translate(DefaultKeyHint);

    /// <summary>The footer's key hints everywhere but the Run tab.</summary>
    public const string DefaultKeyHint = "↵ paste · ⇧↵ plain text · Ctrl+P pin · Del delete";

    /// <summary>
    /// <see cref="DefaultKeyHint"/> while the search box is behind its glass: that typing searches comes first, since no box
    /// says so any more, and Del, the last of the others, gives way (the owner's design of 2026-12-24).
    /// </summary>
    public const string TypeToSearchKeyHint = "type to search · ↵ paste · ⇧↵ plain text · Ctrl+P pin";

    /// <summary>Whether the search box is behind a glass, as <see cref="UseSearchPlace"/> was told last.</summary>
    private bool searchBehindGlass;

    /// <summary>Whether it opens in the header, where only a short placeholder fits.</summary>
    private bool searchInHeader;

    /// <summary>The key hints of the tabs that have none of their own, for a place of the search box; Settings' preview shows them too.</summary>
    /// <param name="place">Where the search box is.</param>
    /// <returns>The hint's English text, the key of its translation.</returns>
    public static string DefaultKeyHintFor(SearchBoxPlace place) => SearchBoxPlaces.HasGlass(place) ? TypeToSearchKeyHint : DefaultKeyHint;

    /// <summary>The search box moved behind a glass, or out from behind it: the footer's hints and the box's placeholder follow.</summary>
    /// <param name="place">Where it is now.</param>
    public void UseSearchPlace(SearchBoxPlace place)
    {
        searchBehindGlass = SearchBoxPlaces.HasGlass(place);
        searchInHeader = place == SearchBoxPlace.InHeader;
        KeyHint = CurrentKeyHint();
        UpdateGroupTexts();
    }

    /// <summary>The Run tab's key hints: Enter still pastes; Ctrl+Enter runs like Win+R, Ctrl+Shift+Enter as administrator.</summary>
    public const string RunKeyHint = "↵ paste · Ctrl+↵ run · Ctrl+⇧↵ run as admin";

    /// <summary>
    /// The key hints while the arrow keys walk the groups column and every step shows the group it lands on
    /// (<see cref="GroupWalkMode.Show"/>; Up from the top row went there): how to move on, and — above all — how to get
    /// back, since Up and Down no longer move through the rows.
    /// </summary>
    /// <remarks>
    /// Enter is named as a way back, not as "paste": since 2026-10-10 a plain Enter in the column keeps the group and
    /// goes back to the list, and only the next Enter pastes. Space does the same, and so does Down on the lowest group;
    /// the hint names the two keys that are easiest to find.
    /// </remarks>
    public const string GroupsKeyHint = "↑ ↓ groups · ↵ or → back to the list";

    /// <summary>
    /// The key hints while the arrow keys walk the groups column and only pick (<see cref="GroupWalkMode.Pick"/>: several
    /// groups were merged when they walked in): here Enter does not paste and Space is not typed, which nothing else on
    /// screen says.
    /// </summary>
    /// <remarks>
    /// Short, and in the order of what the reader needs: what Space and Enter do here, the way back, and last the arrow
    /// keys, which got the reader here. The footer shares its line with the count of the merged view ("3 in Work + Home
    /// + Ideas"), which is long exactly in this mode, and trims the end of a hint that does not fit. At the default
    /// panel width about 41 characters are left next to that count: a first wording, in <see cref="GroupsKeyHint"/>'s
    /// order with "→ back to the list" last, lost the way back ("→ back to t…", seen on screen 2026-10-10).
    /// </remarks>
    public const string GroupsPickKeyHint = "Space/↵ add or remove · → back · ↑ ↓ groups";

    /// <summary>
    /// How the arrow keys walk the groups column right now (set by <see cref="SetGroupsNavigation"/>), or
    /// <see langword="null"/> while they are on the rows: the footer shows <see cref="GroupsKeyHint"/> or
    /// <see cref="GroupsPickKeyHint"/> for a walk, the tab's own hints otherwise.
    /// </summary>
    private GroupWalkMode? groupsWalk;

    /// <summary>Whether capture is paused (header toggle).</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    /// <summary>The groups column, in column order (reloaded by <see cref="LoadGroupsAsync"/>).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ClipGroup> Groups { get; set; } = [];

    /// <summary>
    /// The groups whose items the list shows — one, or several merged into one list (each item once, in the list's usual
    /// order) — or <see cref="GroupSelection.None"/> for the regular view (the clipboard icon). Filter pills, the search
    /// and its toggles apply inside the groups too.
    /// </summary>
    /// <remarks>
    /// Changed through <see cref="ClickGroup"/> (plain, Ctrl and Shift clicks on the icons), <see cref="ToggleGroupInView"/>
    /// (the icon menu, and Space or Enter while the arrow keys pick groups), <see cref="ShowOnlyGroup"/> (the arrow keys
    /// stepping through the column), <see cref="ShowAllHistory"/> and <see cref="RemoveGroupFromView"/>; a reloaded column drops
    /// deleted groups (<see cref="LoadGroupsAsync"/>). A new selection of the same groups (only its Shift anchor moved)
    /// raises <see cref="ObservableObject.PropertyChanged"/> but does not reload
    /// (<see cref="OnGroupSelectionChanged(GroupSelection, GroupSelection)"/>).
    /// </remarks>
    [ObservableProperty]
    public partial GroupSelection GroupSelection { get; set; } = GroupSelection.None;

    /// <summary>
    /// The names of the groups shown, "Work" or "Work + Home", for the header's "Clipboard › Work"; empty exactly in the regular
    /// view, which <see cref="IsPromptView"/> and <see cref="IsShellView"/> read from it (a group always has a name). The arrow
    /// belongs to the header's XAML: in one text with a Hebrew name it would change sides.
    /// </summary>
    [ObservableProperty]
    public partial string GroupTitle { get; set; } = string.Empty;

    /// <summary>Search box placeholder ("Search in Work…" or "Search in Work + Home…" in a group view).</summary>
    [ObservableProperty]
    public partial string SearchPlaceholder { get; set; } = UiText.Translate(DefaultSearchPlaceholder);

    /// <summary>
    /// Whether the empty Everything tab offers "Start Everything": it is not running, nothing could be shown, and
    /// an installed (or earlier seen) Everything can be started.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowStartEverything { get; set; }

    /// <summary>
    /// Whether the list is the Everything tab's merged view: the Everything filter in the regular view (in a group
    /// view the filter only narrows the groups' stored entries — live picks are in no group).
    /// </summary>
    public bool IsEverythingView => Filter == ClipFilter.Everything && GroupSelection.IsEmpty;

    /// <summary>Whether the list shows groups (one or several) rather than the whole history.</summary>
    public bool IsGroupView => !GroupSelection.IsEmpty;

    /// <summary>
    /// Whether the list already shows what a load would show now: it was loaded for the current search, tab, groups,
    /// search toggles and order (Settings' "Show pinned items first"), and no history change was reported since that load
    /// started. A summon then shows the list as it is, without the reload that used to rebuild every card after the panel
    /// appeared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only views of stored history qualify (<see cref="IsStoredHistoryView"/>). The Everything, shell and prompt tabs also
    /// show what other apps keep (picks, shell histories, the prompt archive), which no history event announces, so they
    /// always reload. A summon starts in one of them when it is the tab the user last chose: the panel then shows that
    /// tab's list as it was last loaded, and reloads it right after it appeared.
    /// </para>
    /// <para>
    /// The order counts since 2026-11-08: no event reloads the hidden panel when the setting changes, and its list kept the
    /// old order until the next copy — with the pins among the copies right after the setting was turned on, or on top
    /// after it was turned off. Now the next summon finds the list stale and reloads it.
    /// </para>
    /// </remarks>
    public bool IsListCurrent =>
        IsStoredHistoryView
        && loadedState is { } state && state.View == CurrentViewKey && state.HistoryVersion == historyVersion;

    /// <summary>
    /// Whether the list still shows the cards of another tab, group or search than the one that is chosen by now, because its load is
    /// under way or failed. Unlike <see cref="IsListCurrent"/>, a new copy meanwhile makes no difference, and every tab answers.
    /// </summary>
    public bool ShowsAnotherView => loadedState is { } state && state.View != CurrentViewKey;

    /// <summary>
    /// Whether the list shows stored history only, so the history's change events say everything about its freshness — as
    /// opposed to the Everything, shell and prompt tabs, which also list what other apps keep.
    /// </summary>
    /// <remarks>
    /// The hidden panel refreshes its list after every history change only for such a view. For the other tabs that
    /// refresh would ask Everything, read shell histories (starting helper processes for Command Prompt windows) or query
    /// the prompt archive after every copy, for a list the next summon reloads anyway.
    /// </remarks>
    public bool IsStoredHistoryView => !IsEverythingView && !IsShellView && !IsPromptView;

    /// <summary>
    /// The tabs hidden with their rows (right-click a tab › <i>Hide tab &amp; clipboard rows</i>), in a fixed order: every
    /// list this panel loads leaves their entries out — except entries in a group (<see cref="ClipQuery.HiddenRows"/>) —
    /// and the footer counts them ("· 37 hidden"). Empty while no tab hides its rows. Set by the panel
    /// (<see cref="SetHiddenRows"/>), which owns the tabs' arrangement.
    /// </summary>
    public IReadOnlyList<ClipFilter> HiddenRows { get; private set; } = [];

    /// <summary>
    /// Sets the tabs hidden with their rows. The list shown is stale afterwards (they are part of its
    /// <see cref="ViewKey"/>), so the caller reloads it while the panel shows; a hidden panel reloads at the next summon.
    /// </summary>
    /// <param name="tabs">The tabs; order and repeats do not matter (kept sorted and distinct, so the same set is the same key).</param>
    public void SetHiddenRows(IEnumerable<ClipFilter> tabs) => HiddenRows = tabs.Distinct().Order().ToArray();

    /// <summary>Whether <see cref="LoadGroupsAsync"/> succeeded once (until then the cards show no group badges).</summary>
    public bool GroupsLoaded { get; private set; }

    /// <summary>The view a load is made for (see <see cref="IsListCurrent"/>).</summary>
    private ViewKey CurrentViewKey =>
        new(SearchText, Filter, string.Join(",", GroupSelection.Ids), CurrentSearchOptions, controller.Settings.Current.PinnedOnTop,
            string.Join(",", HiddenRows));

    /// <summary>
    /// Notes that the history changed (an entry added, updated, removed or reordered), whether or not the change was applied
    /// to the shown cards in place: <see cref="IsListCurrent"/> is then false until the next load that starts after it.
    /// </summary>
    public void MarkHistoryChanged() => historyVersion++;

    /// <summary>Raised (UI thread) after <see cref="Groups"/> was reloaded, so the view rebuilds its group icons.</summary>
    public event EventHandler? GroupsReloaded;

    /// <summary>
    /// Snapshots of the groups shown, in column order; empty in the regular view. A group that vanished from
    /// <see cref="Groups"/> before <see cref="LoadGroupsAsync"/> took it out of the selection is skipped.
    /// </summary>
    public IReadOnlyList<ClipGroup> SelectedGroups => [.. GroupSelection.Ids.Select(FindGroup).OfType<ClipGroup>()];

    /// <summary>Finds a group in the current <see cref="Groups"/> list.</summary>
    /// <param name="id">Group id.</param>
    /// <returns>The group, or <see langword="null"/>.</returns>
    public ClipGroup? FindGroup(long id) => Groups.FirstOrDefault(g => g.Id == id);

    /// <summary>
    /// A click on a group icon, with the modifier keys held at that moment: a plain click shows that group alone (or, on
    /// the only group shown, the whole history again), Ctrl adds the group to the groups shown or takes it out, Shift
    /// shows the run of groups from the last clicked one, Ctrl+Shift adds that run (<see cref="GroupSelection.Click"/>).
    /// </summary>
    /// <param name="groupId">The clicked group.</param>
    /// <param name="ctrl">Ctrl was down.</param>
    /// <param name="shift">Shift was down.</param>
    public void ClickGroup(long groupId, bool ctrl, bool shift) => GroupSelection = GroupSelection.Click(GroupColumn(), groupId, ctrl, shift);

    /// <summary>
    /// Adds a group to the groups shown, or takes it out — a Ctrl+click for the icon menu's "Add to view" / "Remove from
    /// view" (touch, pen and screen readers have no Ctrl+click), and for Space or Enter while the arrow keys pick groups
    /// in the column (<see cref="GroupWalkMode.Pick"/>).
    /// </summary>
    /// <param name="groupId">The group.</param>
    public void ToggleGroupInView(long groupId) => GroupSelection = GroupSelection.Toggle(GroupColumn(), groupId);

    /// <summary>Back to the regular view over the whole history (the logo, closing the groups column).</summary>
    public void ShowAllHistory() => GroupSelection = GroupSelection.None;

    /// <summary>
    /// Shows one group alone, whatever was shown before: an arrow key landed on its icon in the groups column
    /// (<see cref="GroupSelection.Only"/>). Unlike <see cref="ClickGroup"/> it never hides a group that is already the
    /// only one shown, so stepping onto the shown group changes nothing.
    /// </summary>
    /// <param name="groupId">The group.</param>
    public void ShowOnlyGroup(long groupId) => GroupSelection = GroupSelection.Only(GroupColumn(), groupId);

    /// <summary>
    /// Tells the footer whether the arrow keys walk the groups column, and how: its key hints then say how to move on,
    /// what Space and Enter do, and how to get back (<see cref="GroupsKeyHint"/> or <see cref="GroupsPickKeyHint"/>), and
    /// return to the tab's own hints afterwards.
    /// </summary>
    /// <param name="walk">
    /// How Up and Down treat the groups column (see <see cref="GroupWalkMode"/>), or <see langword="null"/> when they move
    /// through the rows.
    /// </param>
    public void SetGroupsNavigation(GroupWalkMode? walk)
    {
        groupsWalk = walk;
        KeyHint = CurrentKeyHint();
    }

    /// <summary>
    /// Takes a group out of the view without touching the other groups shown (it is about to be deleted); the regular
    /// view when it was the only one. No-op when it is not shown.
    /// </summary>
    /// <param name="groupId">The group.</param>
    public void RemoveGroupFromView(long groupId) => GroupSelection = GroupSelection.Without(groupId);

    /// <summary>
    /// Reloads the groups column; drops groups that no longer exist from the view (none left: back to the regular
    /// view), refreshes the group badges of the visible cards (names and icons may have changed) and, in a group view,
    /// the footer's count (memberships may have changed).
    /// </summary>
    /// <returns>A task completing when reloaded (failures are logged, never thrown).</returns>
    public async Task LoadGroupsAsync()
    {
        try
        {
            Groups = await controller.History.GetGroupsAsync();
            GroupsLoaded = true;

            // Deleted meanwhile: out of the view; Retain hands back the same instance when nothing vanished, so an
            // unchanged view is not reloaded.
            GroupSelection = GroupSelection.Retain(GroupColumn());

            foreach (var item in Items)
            {
                item.RefreshGroups(FindGroup);
            }

            UpdateGroupTexts();
            GroupsReloaded?.Invoke(this, EventArgs.Empty);

            // A membership change ("Remove from Work", a drop) reaches the list before the groups reload, so the footer
            // it refreshed still counted from the old snapshot (one group's count comes from Groups).
            if (IsGroupView)
            {
                await UpdateStatusAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Loading groups failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Resets the view for a fresh summon without triggering intermediate reloads: an empty search box, the regular view
    /// (no group), and <paramref name="filter"/> as the tab.
    /// </summary>
    /// <param name="filter">
    /// The tab the summon starts in: the one the user last chose, or <see cref="ClipFilter.All"/> while that tab cannot be
    /// shown (the view decides, it knows which tabs are there).
    /// </param>
    public void ResetForShow(ClipFilter filter)
    {
        suppressReload = true;
        SearchText = string.Empty;
        Filter = filter;

        // Unlike the tab, the groups are not remembered: a summon always starts in the regular view, over the whole history.
        GroupSelection = GroupSelection.None;
        suppressReload = false;
        IsPaused = controller.Settings.Current.IsCapturePaused;

        // Unlike the text, the toggles stay as they were left (re-read: settings.json may have been edited meanwhile).
        ApplySavedSearchOptions();

        // The search box starts empty, and an empty search has no pattern to be wrong.
        HasPatternError = false;
    }

    /// <summary>
    /// Loads the first page for the current search/filter, replacing the list.
    /// </summary>
    /// <param name="debounce">
    /// Wait out <see cref="SearchDelay.AfterTyping"/> first (a typed change), so only the last of a burst of keystrokes
    /// queries: every newer load cancels this one, its wait included.
    /// </param>
    /// <returns>A task completing when the list is updated (or the query was superseded); it never throws.</returns>
    public Task ReloadAsync(bool debounce = false) => currentReload = ReloadCoreAsync(debounce);

    /// <summary>
    /// Makes the list match the search box before a key acts on what was typed — Enter before it pastes, and Up, Down, Page
    /// Up and Page Down before they move the selection (CLAUDE.md §2.76): when the text typed last still waits out
    /// <see cref="SearchDelay.AfterTyping"/> (or was never searched), the search runs now; when a load is already running —
    /// one that searches this very text, or any while the list shows it already — it is awaited, never started twice.
    /// </summary>
    /// <remarks>
    /// Found in the QA pass (2026-10-09): "delta" typed and Enter pressed at once pasted the newest item, because the search
    /// ran 120 ms after the last key and Enter pasted whatever was selected before. A failed search (an invalid pattern)
    /// leaves the list empty, so nothing is pasted then. The rule is <see cref="SearchDelay.Settle"/>.
    /// </remarks>
    /// <returns>A task completing when the list shows the current search's results; it never throws.</returns>
    public Task SettleSearchAsync() =>
        SearchDelay.Settle(waitingForTyping, loadedSearchText, searchingText, !currentReload.IsCompleted, SearchText) == SearchSettle.AwaitLatestLoad
            ? currentReload
            : ReloadAsync();

    /// <summary>
    /// Empties the search box and shows the whole list at once: Esc, and the box's × button (CLAUDE.md §2.76). A command that
    /// ends the search is no typing, so it does not wait out <see cref="SearchDelay.AfterTyping"/> — as a search toggle
    /// re-runs the search at once. A typed search still waiting is cancelled by this load.
    /// </summary>
    /// <remarks>
    /// Reloads also when the list shows the whole history already (a text typed and cleared within the wait): one cheap
    /// load, where telling that case apart from a list loaded for another tab meanwhile would need the view's whole state.
    /// </remarks>
    public void ClearSearch()
    {
        // The change itself must not start the typed change's wait: the load below replaces it.
        suppressReload = true;
        try
        {
            SearchText = string.Empty;
        }
        finally
        {
            suppressReload = false;
        }

        _ = ReloadAsync();
    }

    /// <summary>The body of <see cref="ReloadAsync"/>.</summary>
    /// <param name="debounce">Wait out <see cref="SearchDelay.AfterTyping"/> first (a typed change).</param>
    /// <returns>A task completing when the list is updated (or the query was superseded); it never throws.</returns>
    private async Task ReloadCoreAsync(bool debounce)
    {
        queryCancellation?.Cancel();

        // The app is closing: the load that was running is cancelled above, and no new one starts. Nobody would see its
        // list, and the store it reads is about to close under it (AppController.IsExiting has the story).
        if (controller.IsExiting)
        {
            return;
        }

        var cancellation = queryCancellation = new CancellationTokenSource();

        // This is the latest load now (the one before was cancelled above): whether it waits, and — once that is over — the
        // text it searches, are what a key that needs the results reads (SettleSearchAsync, IsSearchPending).
        waitingForTyping = debounce;
        searchingText = null;
        try
        {
            if (debounce)
            {
                await Task.Delay(SearchDelay.AfterTyping, cancellation.Token);

                // The wait can end just as a newer load cancels this one: the delay completed first, and its continuation
                // was queued before the cancellation. The newer load owns the state below now; this one stops.
                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                waitingForTyping = false;
            }

            // The text this load searches for: what SettleSearchAsync compares with the box while it runs, and what the list
            // shows once it is in (RaiseReloaded). The view and the history version are taken at the same moment: a change
            // reported after this point marks the result stale.
            searchingText = SearchText;

            // FUZZ's ages are measured from one moment per load (its pages included), so its order cannot shift between
            // pages while the clock moves (ClipQuery.RankedAt).
            rankedAt = DateTimeOffset.UtcNow;
            var view = CurrentViewKey;
            int version = historyVersion;
            if (IsShellView)
            {
                // A shell tab: kept commands merged with the shell's live ones, every one, turned into cards a page at a time
                // (FlyoutViewModel.Shells.cs).
                await ReloadShellAsync(cancellation.Token);
                MarkLoaded(cancellation, view, version);
                return;
            }

            if (IsPromptView)
            {
                // A prompt tab: kept prompts and the archive merged newest first, one card per text, paged
                // (FlyoutViewModel.Prompts.cs).
                await ReloadPromptsAsync(cancellation.Token);
                MarkLoaded(cancellation, view, version);
                return;
            }

            if (IsEverythingView)
            {
                // Every stored entry and every pick merged at once; their cards come a page at a time as the list scrolls
                // (RowPages, LoadMoreAsync): building a card is what costs, so the tab builds the first page, not hundreds.
                var rows = await LoadEverythingRowsAsync(cancellation.Token);
                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                // Built first, then swapped in card by card: a cleared list leaves a stale selection bar (ReplaceItems).
                everythingPages = new RowPages<EverythingTabRow>(rows);
                nextPickCardId = -1;
                ReplaceItems(EverythingCards(everythingPages.Next(PageSize)));
                loaded = Items.Count;
                hasMore = everythingPages.HasMore;

                // Every row is merged already: a list of cards found by their title counts them all (no "+").
                titleMatches = rows.Any(r => r.Entry is { FoundByTitle: true }) ? (rows.Count, false) : null;
                HasPatternError = false;
                UpdateEmptyState();
                MarkLoaded(cancellation, view, version);
                RaiseReloaded();
                await UpdateStatusAsync();
                return;
            }

            var entries = await controller.History.QueryAsync(CreateQuery(0), cancellation.Token);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            // Patched, not rebuilt: unchanged cards keep their layout and decoded thumbnails (see ApplyEntries).
            ApplyEntries(entries);
            loaded = entries.Count;
            hasMore = entries.Count == PageSize;

            // The store marks every card of a titles-only page (ClipQuery.TitleMatchesOnly), and none of another page.
            titleMatches = entries.Any(e => e.FoundByTitle) ? (entries.Count, hasMore) : null;
            HasPatternError = false;
            UpdateEmptyState();
            MarkLoaded(cancellation, view, version);
            RaiseReloaded();
            await UpdateStatusAsync();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer query.
        }
        catch (SearchPatternException ex)
        {
            // An unfinished pattern ("(foo") is an ordinary moment while typing, not a failure worth logging: say what
            // is wrong, and how to search for the characters themselves. A superseded query's verdict is stale.
            if (!cancellation.IsCancellationRequested)
            {
                ShowSearchProblem(UiText.Translate("Not a valid regular expression"), UiText.Format($"{ex.Reason} Turn off .* (Alt+E) to search for these characters as they are."));
            }
        }
        catch (SearchTooSlowException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                AppLog.Info("A search's regular expression ran out of time on an item; the search was stopped.");
                ShowSearchProblem(
                    UiText.Translate("This regular expression is too slow"),
                    UiText.Format($"It needed more than {SearchMatcher.MatchTimeout.TotalMilliseconds:0} ms on one item (it backtracks heavily). Simplify it, or turn off .* (Alt+E)."));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Loading the flyout list failed.", ex);
        }
    }

    /// <summary>
    /// Appends the next page if there is one (called when scrolled near the end).
    /// </summary>
    /// <returns>A task completing when appended.</returns>
    public async Task LoadMoreAsync()
    {
        // Not while the list does not show the box's text yet (a typed change waits out SearchDelay.AfterTyping, CLAUDE.md
        // §2.76): the next page would be queried for the new text and appended to the old text's results. The load that
        // follows replaces the list anyway, and scrolling to its end asks for its own next page.
        if (!hasMore || loadingMore || IsSearchPending)
        {
            return;
        }

        loadingMore = true;
        var token = queryCancellation?.Token ?? CancellationToken.None;
        try
        {
            if (IsPromptView)
            {
                // The archive pages by its own offset; the kept prompts, loaded once, join the page their time falls on.
                await LoadMorePromptsAsync(token);
                return;
            }

            if (IsShellView)
            {
                // Every row of the tab is merged already (RowPages): the next page of cards, without a query.
                LoadMoreShellRows();
                return;
            }

            if (IsEverythingView)
            {
                // Like the shell tabs: the next page of the rows the last load merged.
                foreach (var card in EverythingCards(everythingPages.Next(PageSize)))
                {
                    Items.Add(card);
                }

                loaded = Items.Count;
                hasMore = everythingPages.HasMore;
                return;
            }

            var entries = await controller.History.QueryAsync(CreateQuery(loaded), token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            // Offsets shift when items arrive meanwhile; de-duplicate by id.
            var known = Items.Select(i => i.Id).ToHashSet();
            foreach (var entry in entries.Where(e => known.Add(e.Id)))
            {
                Items.Add(CreateItem(entry));
            }

            loaded += entries.Count;
            hasMore = entries.Count == PageSize;

            // A list of cards found by their title counts the pages it has now (its footer's "+" goes with the last one).
            if (titleMatches is not null)
            {
                titleMatches = (Items.Count, hasMore);
                StatusText = FoundByTitleStatusText();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (SearchTooSlowException)
        {
            // The first page matched in time, a later entry did not: keep what is shown, stop paging.
            hasMore = false;
            AppLog.Info("A search's regular expression ran out of time while paging; no more items are loaded for it.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Loading more flyout items failed.", ex);
        }
        finally
        {
            loadingMore = false;
        }
    }

    /// <summary>
    /// Applies an in-place update when possible (pin/recency of a visible card, deletion) to avoid
    /// resetting the scroll position; returns whether a full reload is still needed.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <returns><see langword="true"/> when the caller should reload.</returns>
    public bool TryApplyInPlace(ClipChangedEventArgs change)
    {
        switch (change.Kind)
        {
            case ClipChangeKind.Removed when change.EntryId is { } removedId:
                // A kept prompt whose place lies on a page not loaded yet must not come back with that page.
                if (IsPromptView)
                {
                    promptOrder?.Forget(removedId);
                }

                // Likewise a stored row of a merged tab whose card is not built yet: dropped from the rows still to come.
                int dropped = IsShellView ? shellPages.Forget(r => r.Entry?.Id == removedId)
                    : IsEverythingView ? everythingPages.Forget(r => r.Entry?.Id == removedId)
                    : 0;

                var removed = Items.FirstOrDefault(i => i.Id == removedId);
                if (removed is not null)
                {
                    Items.Remove(removed);
                    loaded = Math.Max(0, loaded - 1);
                    UpdateEmptyState();
                    _ = UpdateStatusAsync();
                }
                else if (dropped > 0)
                {
                    // The footer counts every row of the tab, the ones still to come included.
                    _ = UpdateStatusAsync();
                }

                return false;
            case ClipChangeKind.Updated when change.Entry is { } updated:
                var existing = Items.FirstOrDefault(i => i.Id == updated.Id);
                if (IsGroupView && !updated.GroupIds.Any(GroupSelection.Contains))
                {
                    // Taken out of the groups being viewed ("Remove from group"): it leaves this view at once, in
                    // place, so the scroll position and the neighbors' selection survive. In a merged view only
                    // once it is in none of them — still in another group shown, it stays (its badges update below).
                    if (existing is not null)
                    {
                        Items.Remove(existing);
                        loaded = Math.Max(0, loaded - 1);
                        UpdateEmptyState();
                        _ = UpdateStatusAsync();
                    }

                    return false;
                }

                // A kind that changed (an edit saved in place, CLAUDE.md §2.71; a Notepad++ tab that became a link) needs a new
                // card: a card's glyph, label and font are bound once (ClipItemViewModel's remarks). The reload makes it.
                if (existing is not null && existing.IsPinned == updated.IsPinned && existing.Kind == updated.Kind)
                {
                    existing.Update(updated);
                    return false;
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Takes a card out of the list in place (a hidden or forgotten Everything pick, which no history event
    /// announces), keeping the scroll position; the empty state and footer follow.
    /// </summary>
    /// <param name="item">The card.</param>
    public void RemoveItem(ClipItemViewModel item)
    {
        if (Items.Remove(item))
        {
            loaded = Math.Max(0, loaded - 1);
            UpdateEmptyState();
            _ = UpdateStatusAsync();
        }
    }

    /// <summary>Refreshes relative times of the visible cards.</summary>
    public void RefreshCaptions()
    {
        foreach (var item in Items)
        {
            item.RefreshCaption();
        }
    }

    /// <summary>
    /// Records that the list now shows <paramref name="view"/> as of history version <paramref name="version"/> — unless a
    /// newer load took over meanwhile, whose own result is the one that counts. The search text the list shows is recorded
    /// earlier, as the list's subscribers hear of it (<see cref="RaiseReloaded"/>): the shell and prompt tabs get here only
    /// after their status line was updated.
    /// </summary>
    /// <param name="cancellation">That load's cancellation (set when a newer load superseded it).</param>
    /// <param name="view">The view the load was made for (its search text included).</param>
    /// <param name="version">The history version when the load started (see <see cref="IsListCurrent"/>).</param>
    private void MarkLoaded(CancellationTokenSource cancellation, ViewKey view, int version)
    {
        if (!cancellation.IsCancellationRequested)
        {
            loadedState = (view, version);
        }
    }

    /// <summary>
    /// Tells the list's subscribers that <see cref="ReloadAsync"/> replaced the list (<see cref="Reloaded"/>), after recording
    /// that it shows the search text the latest load searched — so a subscriber already knows what the list shows
    /// (<see cref="ShownSearchText"/>, <see cref="IsSearchPending"/>): the panel replays the arrow keys pressed while that
    /// search waited (CLAUDE.md §2.76).
    /// </summary>
    /// <remarks>
    /// Only the latest load calls this: every caller checks right before that no newer load cancelled it, with no await in
    /// between, so <see cref="searchingText"/> is still that load's text (the UI thread runs nothing else meanwhile).
    /// </remarks>
    private void RaiseReloaded()
    {
        loadedSearchText = searchingText;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Makes <see cref="Items"/> show <paramref name="entries"/> in their order, keeping the card of every entry that is
    /// already shown (its data updated in place) and creating cards only for entries that are new to the list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A reload used to clear the list and add a new card for every entry, so each card was laid out and drawn again, each
    /// image card decoded its thumbnail again, and the list played its add animations — after the panel was already on
    /// screen. Patching the collection (remove what left, move what moved, insert what is new) leaves an unchanged card
    /// alone, which is what lets the hidden panel refresh its list cheaply after every copy (<c>ClipboardFlyout.Summon.cs</c>).
    /// </para>
    /// <para>
    /// Only cards of stored entries are reused. A card that stands for something not stored — an Everything pick, a shell
    /// command, an archived prompt — has an id that means nothing outside the load that made it, so it is never kept.
    /// </para>
    /// </remarks>
    /// <param name="entries">The entries to show, in order, each id once (a query result).</param>
    private void ApplyEntries(IReadOnlyList<ClipEntry> entries)
    {
        var reusable = new Dictionary<long, ClipItemViewModel>();
        foreach (var item in Items)
        {
            if (item.Pick is null && item.Command is null && item.Prompt is null)
            {
                reusable.TryAdd(item.Id, item);
            }
        }

        var wanted = new List<ClipItemViewModel>(entries.Count);
        foreach (var entry in entries)
        {
            // Same entry, maybe newer data (used again, pinned, regrouped); Update also recomputes the relative time. Not when
            // its kind changed (an edit saved in place turned a text into a link): its glyph, label and font are bound once,
            // so it gets a new card.
            if (reusable.Remove(entry.Id, out var card) && card.Kind == entry.Kind)
            {
                card.Update(entry);
                wanted.Add(card);
            }
            else
            {
                wanted.Add(CreateItem(entry));
            }
        }

        // Removes what left, moves what moved, inserts what is new; an unchanged list raises no notification at all.
        CollectionPatch.Apply(Items, wanted);
    }

    /// <summary>
    /// Replaces the whole list with other cards, one change at a time: every card that is not in
    /// <paramref name="cards"/> is removed by itself, then the new ones are inserted. Use it wherever a load builds all
    /// its cards anew (a tab of things that are not stored: prompts, shell commands, Everything's picks) or shows none
    /// (a search that cannot run) — never <c>Items.Clear()</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why not clear and add: a list control that is reset while a row is selected hands that row's container on with
    /// its selection bar still drawn. The container is then reused for another row, which shows the bar although it is
    /// not selected (UI Automation reports one selected row; two are drawn as selected). Seen 2026-10-09 on a Windows 11
    /// desktop: All, then Left to the Codex tab, then Right back to All showed the bar on the first and the second card.
    /// A row that is removed by itself is deselected properly: the same check through tabs that <see cref="ApplyEntries"/>
    /// loads (All, Images, Text) never left a bar behind.
    /// </para>
    /// <para>
    /// Cost: one notification per card that leaves instead of one for all of them, which is what
    /// <see cref="ApplyEntries"/> already costs when it replaces such a tab's cards with history entries.
    /// </para>
    /// </remarks>
    /// <param name="cards">The cards to show, in order, each instance once; empty to show none.</param>
    /// <exception cref="ArgumentException"><paramref name="cards"/> holds the same instance twice, or a <see langword="null"/>.</exception>
    private void ReplaceItems(IReadOnlyList<ClipItemViewModel> cards) => CollectionPatch.Apply(Items, cards);

    /// <summary>
    /// Reloads when the search text changes, once it stayed unchanged for <see cref="SearchDelay.AfterTyping"/> (0.4 s; every
    /// change starts the wait again, CLAUDE.md §2.76). Changes made with the reload suppressed (a reset for a summon,
    /// <see cref="ClearSearch"/>) are their caller's to load.
    /// </summary>
    /// <param name="value">New text.</param>
    partial void OnSearchTextChanged(string value)
    {
        if (!suppressReload)
        {
            _ = ReloadAsync(debounce: true);
        }
    }

    /// <summary>Reloads when the filter changes (and retitles the search box: the Everything tab searches Everything too).</summary>
    /// <param name="value">New filter.</param>
    partial void OnFilterChanged(ClipFilter value)
    {
        UpdateGroupTexts();
        KeyHint = CurrentKeyHint();
        if (!suppressReload)
        {
            _ = ReloadAsync();
        }
    }

    /// <summary>
    /// The footer's key hints for the state the panel is in: the groups column's while the arrow keys walk it (one text
    /// per way of walking it), otherwise the current tab's.
    /// </summary>
    /// <returns>One of the key hint texts.</returns>
    private string CurrentKeyHint()
    {
        // The constants are the English catalog texts (they also document each hint); the footer shows the translation.
        if (groupsWalk is { } walk)
        {
            return UiText.Translate(walk == GroupWalkMode.Pick ? GroupsPickKeyHint : GroupsKeyHint);
        }

        // The Run tab is where Ctrl+Enter runs a command (it works on any card with a run time, but only the
        // Run tab has room to say so). In a shell tab Delete hides a command rather than deleting anything.
        return UiText.Translate(Filter == ClipFilter.Run ? RunKeyHint
            : Filter is ClipFilter.PowerShell or ClipFilter.Cmd ? ShellKeyHint
            : Filter is ClipFilter.ClaudeCode or ClipFilter.Codex ? PromptKeyHint
            : searchBehindGlass ? TypeToSearchKeyHint : DefaultKeyHint);
    }

    /// <summary>
    /// Retitles and reloads when other groups (or the regular view) are picked. A selection of the same groups whose
    /// Shift anchor alone moved (e.g. a Shift+click on the run already shown) shows the same list: nothing to do.
    /// </summary>
    /// <param name="oldValue">The groups shown before.</param>
    /// <param name="newValue">The groups shown now.</param>
    partial void OnGroupSelectionChanged(GroupSelection oldValue, GroupSelection newValue)
    {
        if (oldValue.HasSameIds(newValue))
        {
            return;
        }

        UpdateGroupTexts();
        if (!suppressReload)
        {
            _ = ReloadAsync();
        }
    }

    /// <summary>The "Aa" toggle changed (click, Alt+C).</summary>
    /// <param name="value">New state.</param>
    partial void OnMatchCaseChanged(bool value) => OnSearchOptionChanged();

    /// <summary>The "W" toggle changed (click, Alt+W).</summary>
    /// <param name="value">New state.</param>
    partial void OnWholeWordChanged(bool value) => OnSearchOptionChanged();

    /// <summary>The ".*" toggle changed (click, Alt+E): turned on, it turns FUZZ off first (they exclude each other).</summary>
    /// <param name="value">New state.</param>
    partial void OnUseRegexChanged(bool value)
    {
        if (value && Fuzzy)
        {
            // Silently: the one save and reload below cover both toggles.
            ChangeQuietly(() => FuzzyState = false);
        }

        OnSearchOptionChanged();
    }

    /// <summary>The "FUZZ" toggle changed (click, Alt+F): turned on, it turns ".*" off first (they exclude each other).</summary>
    /// <param name="value">New state.</param>
    partial void OnFuzzyStateChanged(bool? value)
    {
        if (value != false && UseRegex)
        {
            ChangeQuietly(() => UseRegex = false);
        }

        OnSearchOptionChanged();
    }

    /// <summary>FUZZ's next state, as a click on it gives it: off → FUZZ → ↑ → off (Alt+F, CLAUDE.md §2.78).</summary>
    public void CycleFuzzy() => FuzzyState = FuzzyState switch
    {
        false => true,
        true => null,
        null => false,
    };

    /// <summary>
    /// Changes a toggle without its own save and reload (<see cref="OnSearchOptionChanged"/> returns at once while
    /// <see cref="suppressReload"/> is set): for the toggle the other one turns off, whose change is saved and searched with it.
    /// </summary>
    /// <param name="change">The change.</param>
    private void ChangeQuietly(Action change)
    {
        bool wasSuppressed = suppressReload;
        suppressReload = true;
        try
        {
            change();
        }
        finally
        {
            suppressReload = wasSuppressed;
        }
    }

    /// <summary>
    /// A search toggle changed: remember all four, and re-run the search at once (no debounce: a click is one
    /// deliberate change, not a burst of keystrokes).
    /// </summary>
    /// <remarks>
    /// With an empty search box the toggles change nothing that is shown, so the list is left alone — a reload would
    /// only throw away the scroll position and the selection. Skipped entirely while <see cref="ApplySavedSearchOptions"/>
    /// restores them (nothing new to save, and the summon reloads anyway).
    /// </remarks>
    private void OnSearchOptionChanged()
    {
        if (suppressReload)
        {
            return;
        }

        controller.Settings.Update(s => s with
        {
            SearchMatchCase = MatchCase,
            SearchWholeWord = WholeWord,
            SearchUseRegex = UseRegex,
            SearchFuzzy = Fuzzy,
            SearchFuzzyBlend = FuzzyBlend,
        });

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            _ = ReloadAsync();
        }
    }

    /// <summary>
    /// Sets the four toggles from settings without saving them back or reloading. A file with both FUZZ and ".*" on (edited by
    /// hand: the panel never saves both) shows FUZZ on and ".*" off, as <see cref="Core.Settings.AppSettings.SearchFuzzy"/> says.
    /// </summary>
    private void ApplySavedSearchOptions()
    {
        var settings = controller.Settings.Current;
        ChangeQuietly(() =>
        {
            MatchCase = settings.SearchMatchCase;
            WholeWord = settings.SearchWholeWord;
            UseRegex = settings.SearchUseRegex && !settings.SearchFuzzy;
            FuzzyState = !settings.SearchFuzzy ? false : settings.SearchFuzzyBlend ? null : true;
        });
    }

    /// <summary>
    /// The search as typed in the PC's other keyboard layouts, for FUZZ's "wrong keyboard layout" level
    /// (<see cref="ClipQuery.SearchAlternates"/>; <see cref="KeyboardLayouts.SearchAlternates"/>): read once per search text,
    /// and only while FUZZ is on.
    /// </summary>
    /// <param name="text">The search text.</param>
    /// <returns>The readings (often none), or <see langword="null"/> while FUZZ is off.</returns>
    private IReadOnlyList<string>? SearchAlternatesFor(string text)
    {
        if (!Fuzzy)
        {
            return null;
        }

        if (!string.Equals(searchAlternatesText, text, StringComparison.Ordinal))
        {
            // A few user32 calls per character and pair of layouts (none with one layout); never throws (an unreadable
            // layout means no readings, and the rest of FUZZ still works).
            searchAlternates = KeyboardLayouts.SearchAlternates(text);
            searchAlternatesText = text;
        }

        return searchAlternates;
    }

    /// <summary>
    /// Header names and search placeholder for the current view: every group shown in the header ("Work + Home",
    /// trimmed by the header), a short name in the placeholder ("Search in Work + Home…", or "Search in 4 groups…"
    /// when the names would not fit; see <see cref="GroupViewText"/>).
    /// </summary>
    private void UpdateGroupTexts()
    {
        var groups = SelectedGroups;
        GroupTitle = GroupViewText.Title(groups);
        SearchPlaceholder = groups.Count > 0 ? UiText.Format($"Search in {GroupViewText.ShortName(groups)}…")
            : searchInHeader ? UiText.Translate(HeaderSearchPlaceholder)
            : IsEverythingView ? UiText.Translate(EverythingSearchPlaceholder)
            : IsShellView ? UiText.Translate(ShellSearchPlaceholder)
            : IsPromptView ? PromptSearchPlaceholder(CurrentAgent)
            : UiText.Translate(DefaultSearchPlaceholder);
    }

    /// <summary>The ids of the groups column, top to bottom (what <see cref="GroupSelection"/> orders and runs by).</summary>
    /// <returns>A fresh list (the column may be reloaded while a caller holds it).</returns>
    private List<long> GroupColumn() => [.. Groups.Select(g => g.Id)];

    /// <summary>
    /// Loads the Everything tab's rows: every stored Everything entry and every pick Everything remembers, both narrowed by
    /// the search words, merged by <see cref="EverythingTab.Merge"/> without hidden or forgotten picks.
    /// </summary>
    /// <remarks>
    /// Until 2026-11-21 the 200 newest of each (<c>EverythingTab.MaxPicks</c>, <c>MaxStoredEntries</c>): a pick opened
    /// longer ago could not be reached. Everything answers for all of them in one reply (a few hundred bytes a pick), and
    /// the cards are built a page at a time (<see cref="everythingPages"/>).
    /// </remarks>
    /// <param name="cancellationToken">Cancels a superseded load.</param>
    /// <returns>The rows in display order.</returns>
    /// <exception cref="OperationCanceledException">Superseded by a newer load.</exception>
    private async Task<IReadOnlyList<EverythingTabRow>> LoadEverythingRowsAsync(CancellationToken cancellationToken)
    {
        var history = controller.History;
        var storedTask = QueryEveryEntryAsync(new ClipQuery
        {
            SearchText = SearchText,
            Filter = ClipFilter.Everything,
            PinnedFirst = false, // the merge orders both sources together
            HiddenRows = HiddenRows,
            TitleMatchesOnly = true, // the panel's rule (see CreateQuery)
        }, cancellationToken);

        // int.MaxValue asks Everything for every pick (its query takes a count, and no history holds that many).
        var picks = controller.Everything is { } everything
            ? await everything.GetPicksAsync(SearchText, int.MaxValue, cancellationToken)
            : new EverythingPicksResult([], EverythingPicksSource.None, null);
        var stored = await storedTask;

        // While a kept item's title matches, the tab lists the cards found by their title alone (ClipQuery.TitleMatchesOnly):
        // a pick carries no title. Everything is asked all the same, at the same time as the store: waiting for the store's
        // answer first would make every other search of the tab slower.
        IReadOnlyList<EverythingPick> shownPicks = stored.Any(e => e.FoundByTitle) ? [] : picks.Picks;
        var hidden = EverythingTab.ParseHidden(await history.GetStateValueAsync(EverythingTab.HiddenStateName));
        var forgotten = await history.FindForgottenAsync(shownPicks.Select(p => p.FilesHash).ToList());
        lastPicks = picks;
        return EverythingTab.Merge(stored, shownPicks, hidden, forgotten, controller.Settings.Current.PinnedOnTop);
    }

    /// <summary>
    /// Every stored entry a query matches, read <see cref="StoredEntriesPerQuery"/> at a time (the store's most per query):
    /// the merged tabs (Pwsh, Cmd, Everything, the prompt tabs) place each stored entry of theirs by its time among the
    /// live rows, so none may be left unread. Until 2026-11-21 each read only its newest 200.
    /// </summary>
    /// <param name="query">The query; its <see cref="ClipQuery.Offset"/> and <see cref="ClipQuery.Limit"/> are replaced.</param>
    /// <param name="cancellationToken">Cancels a superseded load.</param>
    /// <returns>The entries in the query's order, each once (a copy arriving between two reads shifts the offsets).</returns>
    /// <exception cref="OperationCanceledException">Superseded by a newer load.</exception>
    /// <exception cref="SearchPatternException">The search is an invalid regular expression.</exception>
    /// <exception cref="SearchTooSlowException">The search's regular expression ran out of time on an entry.</exception>
    private async Task<List<ClipEntry>> QueryEveryEntryAsync(ClipQuery query, CancellationToken cancellationToken)
    {
        var entries = new List<ClipEntry>();
        var seen = new HashSet<long>();
        for (int offset = 0; ; offset += StoredEntriesPerQuery)
        {
            var page = await controller.History.QueryAsync(query with { Offset = offset, Limit = StoredEntriesPerQuery }, cancellationToken);
            entries.AddRange(page.Where(e => seen.Add(e.Id)));
            if (page.Count < StoredEntriesPerQuery)
            {
                return entries;
            }
        }
    }

    /// <summary>
    /// The cards of a page of the Everything tab's rows: a stored entry's card (showing the newer time when its file was
    /// opened in Everything since it was kept — the time its place follows), or a pick's (a fresh negative id each).
    /// </summary>
    /// <param name="rows">The rows, in display order.</param>
    /// <returns>The cards, in the same order.</returns>
    private List<ClipItemViewModel> EverythingCards(IReadOnlyList<EverythingTabRow> rows)
    {
        var cards = new List<ClipItemViewModel>(rows.Count);
        foreach (var row in rows)
        {
            cards.Add(row.Entry is { } stored ? CreateItem(stored, row.Time) : ClipItemViewModel.ForPick(row.Pick!, nextPickCardId--));
        }

        return cards;
    }

    /// <summary>Builds the query for a page.</summary>
    /// <param name="offset">Rows to skip.</param>
    /// <returns>The query.</returns>
    private ClipQuery CreateQuery(int offset) => new()
    {
        SearchText = SearchText,
        SearchOptions = CurrentSearchOptions,
        SearchAlternates = SearchAlternatesFor(SearchText),
        RankedAt = rankedAt,
        Filter = Filter,
        Offset = offset,
        Limit = PageSize,
        PinnedFirst = controller.Settings.Current.PinnedOnTop,

        // Several groups are merged by the store: each item once, ordered like any other page.
        GroupIds = GroupSelection.IsEmpty ? null : GroupSelection.Ids,

        // In every tab, group view and search: the rows of tabs hidden with them (grouped entries excepted, by the store).
        HiddenRows = HiddenRows,

        // The panel's rule (the owner's choice, 2026-12-07; CLAUDE.md §2.73): while the search's words are in the title of
        // some card of the view, the list holds the cards found by their title alone; their texts' matches come back once
        // no title matches. The command line keeps listing both.
        TitleMatchesOnly = true,
    };

    /// <summary>
    /// Describes the current search for the empty state: the verb, the text and the toggles that shape it, e.g.
    /// <c>contains “foo bar” (whole words, match case)</c> or <c>matches “^\d+$” (regular expression)</c> — a toggle
    /// left on is the likeliest reason a search finds nothing, so it is named.
    /// </summary>
    /// <returns>The phrase, to follow "Nothing in …".</returns>
    private string DescribeSearch()
    {
        var qualifiers = new List<string>(3);
        if (Fuzzy)
        {
            qualifiers.Add(UiText.Translate("fuzzy"));
        }

        if (UseRegex)
        {
            qualifiers.Add(UiText.Translate("regular expression"));
        }

        if (WholeWord)
        {
            qualifiers.Add(UseRegex ? UiText.Translate("whole words only") : UiText.Translate("whole words"));
        }

        // FUZZ folds case: "Aa" changes nothing then, so it is not named (it is grayed out meanwhile).
        if (MatchCase && !Fuzzy)
        {
            qualifiers.Add(UiText.Translate("match case"));
        }

        // A pattern is shown as typed (its spaces may matter); words are trimmed like the search trims them. The brackets
        // and the separator are the language's own (Chinese uses full-width ones), so they are catalog entries too.
        var phrase = UseRegex ? UiText.Format($"matches “{SearchText}”") : UiText.Format($"contains “{SearchText.Trim()}”");
        if (qualifiers.Count == 0)
        {
            return phrase;
        }

        var joined = string.Join(UiText.Translate(", "), qualifiers);
        return UiText.Format($"{phrase} ({joined})");
    }

    /// <summary>
    /// Replaces the list with an explanation instead of results: the search cannot run (a pattern that does not parse)
    /// or was abandoned (too slow). Goes through <see cref="UpdateEmptyState"/> first, so everything an empty list
    /// resets is reset, then words the panel for the problem and marks the ".*" toggle (<see cref="HasPatternError"/>).
    /// </summary>
    /// <param name="title">The empty state's title.</param>
    /// <param name="message">What went wrong and what to do.</param>
    private void ShowSearchProblem(string title, string message)
    {
        // Card by card, not Items.Clear(): a cleared list leaves a stale selection bar on a reused row (ReplaceItems).
        ReplaceItems([]);
        loaded = 0;
        hasMore = false;
        titleMatches = null;
        UpdateEmptyState();
        EmptyTitle = title;
        EmptyMessage = message;

        // Both callers are pattern problems (only a regular expression can fail to parse or time out).
        HasPatternError = true;
        RaiseReloaded();
        _ = UpdateStatusAsync();
    }

    /// <summary>Wraps an entry in a card model.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The card model.</returns>
    private ClipItemViewModel CreateItem(ClipEntry entry) => new(entry, controller.History.GetThumbnailAsync, FindGroup);

    /// <summary>
    /// Wraps an entry of a merged tab (Claude, Codex, Pwsh, Cmd, Everything) in a card model that shows the time its row
    /// sorts by (<see cref="Core.Presentation.MergedTabRow{TItem}.Time"/>): its twin's in the other app when that is newer —
    /// a kept prompt sent again — so the card's time matches its place in the list.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="rowTime">The row's time; <see langword="null"/>, or not newer than the entry's last use, shows the last use.</param>
    /// <returns>The card model.</returns>
    private ClipItemViewModel CreateItem(ClipEntry entry, DateTimeOffset? rowTime)
    {
        var item = CreateItem(entry);
        item.ShowNewerTime(rowTime);
        return item;
    }

    /// <summary>Chooses the empty-state wording for the current search/filter.</summary>
    private void UpdateEmptyState()
    {
        IsEmpty = Items.Count == 0;
        ShowStartEverything = false;
        if (!IsEmpty)
        {
            return;
        }

        if (IsEverythingView)
        {
            UpdateEverythingEmptyState();
            return;
        }

        if (IsShellView)
        {
            UpdateShellEmptyState();
            return;
        }

        if (IsPromptView)
        {
            UpdatePromptEmptyState();
            return;
        }

        if (SelectedGroups is { Count: > 0 } groups)
        {
            // "Work", "Work or Home", "these 4 groups": true of none of the groups shown.
            bool searching = !string.IsNullOrWhiteSpace(SearchText);
            var name = GroupViewText.AnyOf(groups);
            EmptyTitle = searching ? UiText.Translate("No matches") : UiText.Format($"Nothing in {name} yet");
            EmptyMessage = searching
                ? UiText.Format($"Nothing in {name} {DescribeSearch()}.")
                : groups.Count == 1
                    ? UiText.Format($"Open the full history (the clipboard icon above), then drag cards onto the {name} icon.")
                    : UiText.Translate("Open the full history (the clipboard icon above), then drag cards onto their icons.");
        }
        else if (!string.IsNullOrWhiteSpace(SearchText))
        {
            EmptyTitle = UiText.Translate("No matches");
            EmptyMessage = UiText.Format($"Nothing in your history {DescribeSearch()}.");
        }
        else if (Filter == ClipFilter.Pinned)
        {
            EmptyTitle = UiText.Translate("Nothing pinned yet");
            EmptyMessage = UiText.Translate("Pin items (Ctrl+P) to keep them at hand forever.");
        }
        else if (Filter == ClipFilter.ShareX)
        {
            EmptyTitle = UiText.Translate("No ShareX screenshots yet");
            EmptyMessage = controller.Settings.Current.ImportShareXScreenshots
                ? UiText.Translate("Take a screenshot with ShareX — it shows up here the moment ShareX saves it.")
                : UiText.Translate("Turn on “Import ShareX screenshots” in Settings to collect them here. Copies from ShareX still show up.");
        }
        else if (Filter == ClipFilter.Snipping)
        {
            EmptyTitle = UiText.Translate("No screenshots yet");
            EmptyMessage = controller.Settings.Current.ImportWindowsScreenshots
                ? UiText.Translate("Snip with Win+Shift+S or PrtScn, or press Win+PrtScn — the screenshot shows up here the moment Windows saves it.")
                : UiText.Translate("Turn on “Snipping Tool and Win+PrtScn” in Settings to collect Windows' screenshots here.");
        }
        else if (Filter == ClipFilter.NotepadPlusPlus)
        {
            // Seen only for a moment: the tab shows only while the history holds something it lists.
            EmptyTitle = UiText.Translate("Nothing from Notepad++ yet");
            EmptyMessage = UiText.Translate("Unsaved “new” tabs show up here once they rest for a minute, and every file the moment you open it in Notepad++.");
        }
        else if (Filter == ClipFilter.Files)
        {
            EmptyTitle = UiText.Translate("No files or paths yet");
            EmptyMessage = UiText.Translate(@"Copy files in Explorer, or copy a path such as C:\folder\file.txt, /var/log/syslog or src/app.cs.");
        }
        else if (Filter == ClipFilter.Run)
        {
            EmptyTitle = UiText.Translate("No Win+R commands yet");
            EmptyMessage = controller.Settings.Current.RecordRunHistory
                ? UiText.Translate("Run something with Win+R — it shows up here at once, and stays after Windows forgets it (Windows keeps only 26).")
                : UiText.Translate("Turn on “Win+R history” in Settings to keep every command you run with Win+R here.");
        }
        else if (Filter != ClipFilter.All)
        {
            EmptyTitle = UiText.Translate("Nothing here yet");
            EmptyMessage = UiText.Translate("Items of this kind will show up as soon as you copy one.");
        }
        else
        {
            EmptyTitle = UiText.Translate("Your clipboard history is empty");
            EmptyMessage = UiText.Translate("Copy something — it will be kept here, even after a restart.");
        }
    }

    /// <summary>
    /// The empty Everything tab's wording: no matches, Everything not running (with "Start Everything" when
    /// possible), still loading, not answering, or simply nothing opened yet.
    /// </summary>
    private void UpdateEverythingEmptyState()
    {
        var state = controller.Everything?.Status.State ?? EverythingState.NotRunning;
        var problem = lastPicks?.Problem;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            EmptyTitle = UiText.Translate("No matches");
            EmptyMessage = UiText.Format($"Nothing you opened in Everything or copied from it contains “{SearchText.Trim()}”.");
        }
        else if (state == EverythingState.Loading)
        {
            EmptyTitle = UiText.Translate("Everything is loading its index");
            EmptyMessage = UiText.Translate("The files you open in Everything show up here as soon as it is ready.");
        }
        else if (state is EverythingState.NotRunning or EverythingState.Untrusted)
        {
            EmptyTitle = UiText.Translate("Everything is not running");
            ShowStartEverything = controller.Everything?.CanStart == true;
            EmptyMessage = ShowStartEverything
                ? UiText.Translate("Start it to see the files you open in it here, newest first.")
                : UiText.Translate("Open Everything (voidtools) to see the files you open in it here, newest first.");
        }
        else if (problem is not null)
        {
            // The problem is worded in English for the log too; it is translated as a whole, then made a sentence.
            EmptyTitle = UiText.Translate("Everything did not answer");
            var reason = UiText.TranslateFormatted(problem, EverythingIntegration.ProblemTemplates);
            EmptyMessage = UiText.Format($"{char.ToUpperInvariant(reason[0])}{reason[1..]}. Try again in a moment.");
        }
        else
        {
            EmptyTitle = UiText.Translate("Nothing opened in Everything yet");
            EmptyMessage = UiText.Translate("Files and folders you open from Everything's results show up here, newest first — and so does anything you copy in Everything.");
        }
    }

    /// <summary>
    /// The footer of a list that holds only cards found by their title (<see cref="titleMatches"/>), in every view: how many,
    /// and that it is their titles — why a search lists so few cards, where the texts of hundreds hold its letters.
    /// </summary>
    /// <returns>E.g. "2 cards found by their titles", or "60+ cards found by their titles" while more pages wait.</returns>
    private string FoundByTitleStatusText()
    {
        var (count, more) = titleMatches ?? (0, false);

        // "60+" is a sentence of its own, as the prompt tabs' "60+ matching" is: a language may place the "+" differently.
        return more
            ? UiText.Plural(count, $"{count:N0}+ card found by its title", $"{count:N0}+ cards found by their titles")
            : UiText.Plural(count, $"{count:N0} card found by its title", $"{count:N0} cards found by their titles");
    }

    /// <summary>The Everything tab's footer: how many picks, where from, and how many kept items.</summary>
    /// <returns>E.g. "37 opened in Everything · 2 kept" or "12 from Everything's saved history (not running)".</returns>
    private string EverythingStatusText()
    {
        // Every row of the load, the ones whose cards are not built yet included: the numbers do not depend on how far the
        // list was scrolled.
        int picks = Items.Count(i => i.Pick is not null) + everythingPages.CountRemaining(r => r.Pick is not null);
        int stored = Items.Count(i => i.Pick is null) + everythingPages.CountRemaining(r => r.Pick is null);
        var kept = stored > 0 ? UiText.Format($" · {stored:N0} kept") : string.Empty;
        return lastPicks?.Source switch
        {
            EverythingPicksSource.Live => UiText.Format($"{picks:N0} opened in Everything{kept}"),
            EverythingPicksSource.SavedFile => UiText.Format($"{picks:N0} from Everything's saved history{kept}"),
            _ => stored > 0 ? UiText.Format($"{stored:N0} from Everything") : string.Empty,
        };
    }

    /// <summary>
    /// Updates the footer counts. Also gives the footer its own words back after a message somebody else put there
    /// (<see cref="StatusText"/>), which would stand until the next load.
    /// </summary>
    /// <returns>A task completing when updated; a failure is logged and leaves the words as they are.</returns>
    internal async Task UpdateStatusAsync()
    {
        try
        {
            // A list of cards found by their title says so, in every view: it explains why a search lists so few cards.
            if (titleMatches is not null)
            {
                StatusText = FoundByTitleStatusText();
                return;
            }

            var groups = SelectedGroups;
            if (groups.Count == 1)
            {
                StatusText = UiText.Format($"{groups[0].ItemCount:N0} in {groups[0].Name}");
                return;
            }

            if (groups.Count > 1)
            {
                // Merged: an item in two of the groups is one card and counts once, which the groups' own counts
                // cannot tell, so the store counts the merged list.
                var selection = GroupSelection;
                long count = await controller.History.CountInGroupsAsync(selection.Ids);

                // Another click may have changed the view during the await: its own update writes the footer.
                if (selection.HasSameIds(GroupSelection))
                {
                    StatusText = UiText.Format($"{count:N0} in {GroupViewText.ShortName(groups)}");
                }

                return;
            }

            if (IsEverythingView)
            {
                StatusText = EverythingStatusText();
                return;
            }

            if (IsShellView)
            {
                StatusText = ShellStatusText();
                return;
            }

            if (IsPromptView)
            {
                StatusText = PromptStatusText();
                return;
            }

            var stats = await controller.History.GetStatsAsync(HiddenRows);
            if (Filter == ClipFilter.Run)
            {
                // The number that matters here: how many commands are kept, against Windows' own 26.
                StatusText = UiText.Plural(stats.RunCount, $"{stats.RunCount:N0} command kept", $"{stats.RunCount:N0} commands kept");
                return;
            }

            var counts = stats.PinnedCount > 0
                ? UiText.Plural(stats.Count, $"{stats.Count:N0} item · {stats.PinnedCount:N0} pinned", $"{stats.Count:N0} items · {stats.PinnedCount:N0} pinned")
                : UiText.Plural(stats.Count, $"{stats.Count:N0} item", $"{stats.Count:N0} items");

            // Said while a tab's rows are hidden, so an entry that is not listed is not taken for one that was lost (the
            // owner's choice, 2026-11-09). The total above still counts them.
            StatusText = stats.HiddenCount > 0 ? counts + UiText.Format($" · {stats.HiddenCount:N0} hidden") : counts;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reading history stats failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Everything that decides which entries a load shows, and in which order: two keys are equal exactly when a load for one
    /// would show the same list as a load for the other (with the same history), which is what <see cref="IsListCurrent"/>
    /// relies on.
    /// </summary>
    /// <param name="Search">The search box's text, as typed.</param>
    /// <param name="Filter">The tab.</param>
    /// <param name="Groups">The ids of the groups shown, in column order, comma-separated (empty in the regular view).</param>
    /// <param name="Options">The search toggles.</param>
    /// <param name="PinnedFirst">
    /// Whether pinned entries come first (<see cref="Core.Settings.AppSettings.PinnedOnTop"/>, read when the load starts):
    /// the same entries in another order are another list, and the row a load selects depends on it.
    /// </param>
    /// <param name="HiddenRows">
    /// The tabs hidden with their rows (<see cref="HiddenRows"/>), comma-separated: hiding or showing a tab's rows leaves
    /// other entries in the list, so a list loaded before is stale, also in a hidden panel that waits for the next summon.
    /// </param>
    private readonly record struct ViewKey(string Search, ClipFilter Filter, string Groups, SearchOptions Options, bool PinnedFirst, string HiddenRows);
}
