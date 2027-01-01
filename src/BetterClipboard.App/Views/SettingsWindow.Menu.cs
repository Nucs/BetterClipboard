using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace BetterClipboard.App.Views;

/// <summary>
/// Settings' side menu (CLAUDE.md §2.93; the owner's request, 2026-12-24: "settings is growing larger, we need to add a side scroll
/// menu, meaning that you click on the side menu on title and it scrolls to the position in the settings"): read from the page,
/// it takes the page to a section or a setting, follows it while it scrolls, and holds what a search left.
/// </summary>
/// <remarks>
/// <para>
/// <b>The page is the menu's source</b>, as it is the search's: its section titles and cards, after <see cref="ApplyEdition"/>
/// took out the ones this edition does not have. A new card shows up in the menu by itself; a new section needs an icon on its
/// title (<see cref="SettingsSection"/>). A card with something to look at binds <see cref="SettingsCard.Mark"/>.
/// </para>
/// <para>
/// <b>Who moves whom.</b> A click in the menu glides the page there and marks the place at once (<see cref="GoTo"/>); the budget
/// warning's notification comes to its card the same way. The sections it passes do not take the mark, and at the page's end,
/// where several can be in view with none of them at the top, the clicked one keeps it. Every move of the user's (the wheel, a
/// key, the scroll bar) moves the mark (<see cref="FollowPage"/>). Core's <see cref="SettingsPageMoves"/> tells the two apart.
/// </para>
/// <para>
/// <b>Room.</b> The window opens <see cref="SettingsMenu.FullWidth"/> wider than before the menu, so the cards kept their width.
/// Made narrower, it first gives up the titles, then the menu's column (<see cref="SettingsMenu.LayoutFor"/>): a button beside
/// the search box then opens the menu over the page. Another width wraps every text anew, so the same offset would show another
/// setting than the marked one: the page keeps the place instead (<see cref="SettingsPage_SizeChanged"/>).
/// </para>
/// </remarks>
public sealed partial class SettingsWindow
{
    /// <summary>The search row's margins beside the page's column, as in the markup.</summary>
    private static readonly Thickness SearchRowPadding = new(32, 10, 32, 10);

    /// <summary>The same with room at the left for the button that opens the menu.</summary>
    private static readonly Thickness SearchRowPaddingWithButton = new(60, 10, 32, 10);

    /// <summary>One section of the page with its row in the menu.</summary>
    /// <param name="Title">Its title on the page.</param>
    /// <param name="Row">Its row.</param>
    /// <param name="Cards">Its settings' cards, in page order; the row's settings are in the same order.</param>
    private sealed record MenuSection(TextBlock Title, SettingsMenuSectionViewModel Row, IReadOnlyList<SettingsCard> Cards);

    /// <summary>The page's sections, read once in the constructor: neither they nor the cards change while the window lives.</summary>
    private readonly List<MenuSection> menuSections = [];

    /// <summary>Where each card is, for the search, which goes by cards.</summary>
    private readonly Dictionary<SettingsCard, SettingsPlace> menuPlaces = [];

    /// <summary>The callbacks on the cards' marks, to take them off when the window closes.</summary>
    private readonly List<(SettingsCard Card, DependencyProperty Property, long Token)> menuMarkCallbacks = [];

    /// <summary>What is open, in view and left by a search.</summary>
    private SettingsMenu menu = new([0]);

    /// <summary>How the menu stands now; <see langword="null"/> before the first layout, so that the first one always counts.</summary>
    private SettingsMenuLayout? menuLayout;

    /// <summary>Whether the menu lies over the page now (a window without room beside it).</summary>
    private bool menuOver;

    /// <summary>Which of the scroller's reports are the user's, and which follow from a click in the menu or a new width.</summary>
    private readonly SettingsPageMoves menuMoves = new();

    /// <summary>
    /// Where the marked place stood in the view when the user last moved the page: what a new width keeps, and the widths after it
    /// too, so that a window made small and large again is where it was. <see langword="null"/> before the page ever moved and at
    /// its very top, which stays the top by itself.
    /// </summary>
    private SettingsSpot? menuSpot;

    /// <summary>Whether the state is being written into the rows: what their arrows report meanwhile is no press.</summary>
    private bool drawingMenu;

    /// <summary>Reads the page into the menu (from the constructor, after the edition's cards are settled).</summary>
    private void InitializeMenu()
    {
        TextBlock? title = null;
        var cards = new List<SettingsCard>();
        foreach (var child in SettingsPage.Children)
        {
            if (child is TextBlock next)
            {
                AddMenuSection(title, cards);
                (title, cards) = (next, []);
            }
            else if (child is SettingsCard card && title is not null)
            {
                cards.Add(card);
            }
        }

        AddMenuSection(title, cards);
        menu = new SettingsMenu([.. menuSections.Select(section => section.Cards.Count)]);
        MenuView.Show([.. menuSections.Select(section => section.Row)]);
        DrawMenu();

        MenuView.Picked += Menu_Picked;
        MenuView.PauseRequested += Menu_PauseRequested;
        Root.SizeChanged += Root_SizeChanged;
        SettingsPage.SizeChanged += SettingsPage_SizeChanged;

        // Before any control sees the key (a closed list picks an entry by its first letter), and also when one handled it.
        Root.PreviewKeyDown += Root_PreviewKeyDown;
    }

    /// <summary>Makes a section's rows and follows its cards' marks.</summary>
    /// <param name="title">The section's title, or <see langword="null"/> above the first one (nothing to add).</param>
    /// <param name="cards">Its cards.</param>
    private void AddMenuSection(TextBlock? title, List<SettingsCard> cards)
    {
        if (title is null)
        {
            return;
        }

        int index = menuSections.Count;
        var settings = cards.Select((card, i) => new SettingsMenuSettingViewModel(new SettingsPlace(index, i), card.Header)).ToArray();
        var row = new SettingsMenuSectionViewModel(SettingsPlace.Of(index), title.Text, SettingsSection.GetGlyph(title), settings);
        row.OpenChanged += MenuSection_OpenChanged;
        menuSections.Add(new MenuSection(title, row, cards));
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            menuPlaces[card] = new SettingsPlace(index, i);
            foreach (var property in new[] { SettingsCard.MarkProperty, SettingsCard.MarkTextProperty })
            {
                menuMarkCallbacks.Add((card, property, card.RegisterPropertyChangedCallback(property, CardMarkChanged)));
            }
        }

        ShowMarks(menuSections[index]);
    }

    /// <summary>
    /// Takes the menu's handlers off (window closing). The rows, the view and the page belong to this window alone, but handlers
    /// that hold it would keep them all in memory should anything still hold one of them (<see cref="OnClosed"/>).
    /// </summary>
    private void CloseMenu()
    {
        MenuView.Picked -= Menu_Picked;
        MenuView.PauseRequested -= Menu_PauseRequested;
        Root.SizeChanged -= Root_SizeChanged;
        SettingsPage.SizeChanged -= SettingsPage_SizeChanged;
        Root.PreviewKeyDown -= Root_PreviewKeyDown;
        foreach (var section in menuSections)
        {
            section.Row.OpenChanged -= MenuSection_OpenChanged;
        }

        foreach (var (card, property, token) in menuMarkCallbacks)
        {
            card.UnregisterPropertyChangedCallback(property, token);
        }

        menuMarkCallbacks.Clear();
    }

    /// <summary>x:Bind helper: something waits for the user.</summary>
    /// <param name="waiting">Whether it does.</param>
    /// <returns>The card's mark.</returns>
    public SettingsMark AttentionWhen(bool waiting) => waiting ? SettingsMark.Attention : SettingsMark.None;

    /// <summary>x:Bind helper: closing Settings, or going on as now, deletes something.</summary>
    /// <param name="losing">Whether it does.</param>
    /// <returns>The card's mark.</returns>
    public SettingsMark CautionWhen(bool losing) => losing ? SettingsMark.Caution : SettingsMark.None;

    /// <summary>x:Bind helper: something does not work now.</summary>
    /// <param name="works">Whether it works.</param>
    /// <returns>The card's mark.</returns>
    public SettingsMark CriticalUnless(bool works) => works ? SettingsMark.None : SettingsMark.Critical;

    /// <summary>
    /// x:Bind helper: <see cref="CautionWhen"/> for a card with two reasons. A function of its own, since x:Bind takes no function as
    /// another one's argument (the XAML compiler ends with an internal error).
    /// </summary>
    /// <param name="first">The first reason.</param>
    /// <param name="second">The second reason.</param>
    /// <returns>The card's mark.</returns>
    public SettingsMark CautionWhenEither(bool first, bool second) => CautionWhen(first || second);

    /// <summary>x:Bind helper: the words of whichever reason a card has for its mark; the first when it has both.</summary>
    /// <param name="first">The first reason in words, empty when it is not there.</param>
    /// <param name="second">The second reason in words.</param>
    /// <returns>The text.</returns>
    public string FirstOf(string first, string second) => string.IsNullOrEmpty(first) ? second : first;

    /// <summary>A card's mark, or its words, changed: its row and its section's follow.</summary>
    /// <param name="sender">The card.</param>
    /// <param name="property">Which of the two.</param>
    private void CardMarkChanged(DependencyObject sender, DependencyProperty property)
    {
        if (sender is SettingsCard card && menuPlaces.TryGetValue(card, out var place))
        {
            ShowMarks(menuSections[place.Section]);
        }
    }

    /// <summary>Puts a section's marks into its rows: each setting's own, and on the title the most serious one.</summary>
    /// <param name="section">The section.</param>
    private static void ShowMarks(MenuSection section)
    {
        var (mark, words) = (SettingsMark.None, string.Empty);
        for (int i = 0; i < section.Cards.Count; i++)
        {
            var card = section.Cards[i];
            var row = section.Row.Settings[i];
            row.MarkText = card.Mark == SettingsMark.None ? string.Empty : card.MarkText ?? string.Empty;
            row.Mark = card.Mark;
            if (card.Mark > mark)
            {
                (mark, words) = (card.Mark, row.MarkText);
            }
        }

        section.Row.MarkText = words;
        section.Row.Mark = mark;
    }

    /// <summary>The window's width changed: the menu stands beside the page in full, as icons, or not at all.</summary>
    /// <param name="sender">The window's root element.</param>
    /// <param name="e">Its new size.</param>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var layout = SettingsMenu.LayoutFor(e.NewSize.Width);
        if (layout == menuLayout)
        {
            return;
        }

        menuLayout = layout;
        menuOver = false;
        PlaceMenu();
    }

    /// <summary>
    /// Puts the menu where <see cref="menuLayout"/> and <see cref="menuOver"/> have it: in its column, or over the page with a
    /// shade behind it that takes the click which closes it.
    /// </summary>
    private void PlaceMenu()
    {
        bool hidden = menuLayout == SettingsMenuLayout.Hidden;
        MenuColumn.Width = new GridLength(SettingsMenu.WidthOf(menuLayout ?? SettingsMenuLayout.Full));
        MenuView.Visibility = !hidden || menuOver ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(MenuView, menuOver ? 2 : 1);

        // Over the page, the Tab key goes round in it: what comes after it lies behind it.
        MenuView.TabFocusNavigation = menuOver ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        MenuView.Width = menuOver ? SettingsMenu.FullWidth : double.NaN;
        MenuView.HorizontalAlignment = menuOver ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        MenuView.SetLook(menuOver ? SettingsMenuLook.Over : menuLayout == SettingsMenuLayout.Icons ? SettingsMenuLook.Strip : SettingsMenuLook.Beside);
        MenuShade.Visibility = menuOver ? Visibility.Visible : Visibility.Collapsed;
        MenuButton.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        SearchRow.Padding = hidden ? SearchRowPaddingWithButton : SearchRowPadding;
        MenuView.RevealCurrent();
    }

    /// <summary>The button beside the search box: opens the menu over the page, at the row the page shows.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Click data.</param>
    private void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        menuOver = true;
        PlaceMenu();

        // Its rows are laid out only now that it shows.
        MenuView.UpdateLayout();
        MenuView.FocusCurrent(MenuButton.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic);
    }

    /// <summary>A click beside the menu that lies over the page puts it away, and does nothing else.</summary>
    /// <param name="sender">The shade behind the menu.</param>
    /// <param name="e">Tap data.</param>
    private void MenuShade_Tapped(object sender, TappedRoutedEventArgs e) => CloseMenuOver(FocusState.Programmatic);

    /// <summary>Puts the menu away that lies over the page and gives the keyboard back to its button. Does nothing otherwise.</summary>
    /// <param name="how">The focus state to give: a key leaves a focus rectangle on the button.</param>
    private void CloseMenuOver(FocusState how)
    {
        if (!menuOver)
        {
            return;
        }

        menuOver = false;
        PlaceMenu();
        MenuButton.Focus(how);
    }

    /// <summary>A row was picked: the page goes there.</summary>
    /// <param name="sender">The menu.</param>
    /// <param name="place">The section or setting.</param>
    private void Menu_Picked(object? sender, SettingsPlace place) => GoTo(place);

    /// <summary>The button at the menu's foot: the same switch as Settings › Capture › Pause capturing.</summary>
    /// <param name="sender">The menu.</param>
    /// <param name="e">Nothing.</param>
    private void Menu_PauseRequested(object? sender, EventArgs e) => ViewModel.IsCapturePaused = !ViewModel.IsCapturePaused;

    /// <summary>An arrow was pressed: that section lists its settings, or folds them. The page stays where it is.</summary>
    /// <param name="sender">The section's row.</param>
    /// <param name="open">Whether it lists them now.</param>
    private void MenuSection_OpenChanged(object? sender, bool open)
    {
        if (!drawingMenu && sender is SettingsMenuSectionViewModel row)
        {
            menu.SetOpen(row.Place.Section, open);
        }
    }

    /// <summary>
    /// A digit key goes to the section that has its number in the menu, from anywhere in the window ("no ctrl, just number
    /// click"), but never while it could mean something else: in a box that takes text, with Ctrl, Alt, Shift or a Windows key, or
    /// while a list, a menu or a dialog is open. Esc puts the menu away that lies over the page. The first key of all has the rest
    /// of the page made (<see cref="MakeAllLooks"/>).
    /// </summary>
    /// <param name="sender">The window's root element.</param>
    /// <param name="e">The key.</param>
    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Whatever hears the key, it hears it on the whole page: Shift+Tab goes to the page's last control, which would move out of
        // the view again as the areas above it come in.
        MakeAllLooks();
        if (e.Key == VirtualKey.Escape && menuOver)
        {
            e.Handled = true;
            CloseMenuOver(FocusState.Keyboard);
            return;
        }

        int digit = e.Key switch
        {
            >= VirtualKey.Number0 and <= VirtualKey.Number9 => e.Key - VirtualKey.Number0,
            >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9 => e.Key - VirtualKey.NumberPad0,
            _ => -1,
        };
        if (digit < 0 || IsAnyModifierDown() || IsTypingOrChoosing())
        {
            return;
        }

        e.Handled = true;

        // A key held down repeats: one press is one jump.
        if (!e.KeyStatus.WasKeyDown && menu.SectionOf(digit) is { } section)
        {
            GoTo(SettingsPlace.Of(section));
        }
    }

    /// <summary>Whether Ctrl, Alt, Shift or a Windows key is down: a digit with one of them is another shortcut, or another character.</summary>
    /// <returns><see langword="true"/> when any is.</returns>
    private static bool IsAnyModifierDown() =>
        new[] { VirtualKey.Control, VirtualKey.Menu, VirtualKey.Shift, VirtualKey.LeftWindows, VirtualKey.RightWindows }
            .Any(key => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down));

    /// <summary>
    /// Whether a digit belongs to what has the keyboard: a box the user types into (the search, the shortcut box, a number box, the
    /// ignored apps), or anything that is open over the page.
    /// </summary>
    /// <returns><see langword="true"/> when the digit is not ours.</returns>
    private bool IsTypingOrChoosing()
    {
        if (Root.XamlRoot is not { } root)
        {
            return true;
        }

        // A tooltip is an open popup too, and takes no keys: the one of a row the mouse rests on must not switch the digits off.
        return FocusManager.GetFocusedElement(root) is TextBox or PasswordBox or RichEditBox
            || VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.Child is not ToolTip);
    }

    /// <summary>
    /// Takes the page to a section or a setting and marks it; a setting's card also shows a ring for a moment. A menu that lies over
    /// the page goes away, whatever asked for the place (a row, a digit, the budget warning's notification): it would hide it.
    /// </summary>
    /// <param name="place">Where to. Nothing happens when a search hides it.</param>
    /// <param name="glides">Whether the page glides there, where Windows' animations are on; else it is there at once.</param>
    private void GoTo(SettingsPlace place, bool glides = true)
    {
        CloseMenuOver(FocusState.Programmatic);

        // Before anything is measured: what is below them stands higher until they are there.
        MakeAllLooks();
        var stops = PageStops();
        int at = stops.FindIndex(stop => stop.Place == place);
        if (at < 0)
        {
            return; // a search hides it: there is nothing to go to
        }

        menu.GoTo(place);
        DrawMenu();
        bool animations = new UISettings().AnimationsEnabled;
        double target = SettingsMenu.OffsetFor(stops[at], isFirst: at == 0, Scroller.ScrollableHeight);
        PutPage(target, glides && animations);
        RememberSpot(stops, target);
        if (!place.IsTitle)
        {
            menuSections[place.Section].Cards[place.Setting].ShowArrival(fades: animations);
        }
    }

    /// <summary>Scrolls the page without the mark following it: the mark already says what is to be seen there.</summary>
    /// <param name="offset">How far down, within what the page can scroll.</param>
    /// <param name="glides">Whether it glides there, or is there at once.</param>
    private void PutPage(double offset, bool glides)
    {
        bool moves = !SettingsPageMoves.AreSame(offset, Scroller.VerticalOffset)
            && Scroller.ChangeView(null, offset, null, disableAnimation: !glides);
        menuMoves.Put(offset, moves, glides);
    }

    /// <summary>The page scrolled: the mark follows, unless the page went where a click or a new width put it.</summary>
    /// <param name="sender">The scroller.</param>
    /// <param name="e">Whether it is still moving.</param>
    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (Scroller.VerticalOffset > 0)
        {
            // Nothing of the page may come in above what the user has scrolled to.
            MakeAllLooks();
        }

        if (menuMoves.IsByUser(Scroller.VerticalOffset, e.IsIntermediate))
        {
            FollowPage();
        }
    }

    /// <summary>
    /// The page's width changed with the window's: its texts wrapped anew, and what stood under the top of the view moved away.
    /// Puts the marked place back where it stood. A change of the height alone (a status line that appeared) moves nothing.
    /// </summary>
    /// <remarks>
    /// At once, before anything of the new layout is drawn, and once more when it has come to rest (<see cref="EndNewWidth"/>): one
    /// new width of the window can be two of the page, where the menu folds to its icons (<see cref="SettingsPageMoves"/>).
    /// </remarks>
    /// <param name="sender">The page.</param>
    /// <param name="e">Its old and new size.</param>
    private void SettingsPage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool isFirst = e.PreviousSize.Width == 0;
        if (!isFirst && Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= 0.5)
        {
            KeepPlace();
        }
    }

    /// <summary>
    /// The page is about to get another width (<see cref="Scroller_SizeChanged"/>): until its layout has come to rest, what the
    /// scroller reports is not the user's doing.
    /// </summary>
    private void BeginNewWidth()
    {
        // Spelled out: Windows.System, imported for the key codes, has a DispatcherQueuePriority of its own.
        if (menuMoves.BeginNewWidth()
            && !DispatcherQueue.TryEnqueueGuarded(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, EndNewWidth))
        {
            menuMoves.EndNewWidth(); // nothing is queued any more: the app is ending
        }
    }

    /// <summary>
    /// The layout of a new width has come to rest: the place goes where it belongs in it, and the user's moves count again. One that
    /// came meanwhile, while the page had no place to keep, moves the mark now.
    /// </summary>
    private void EndNewWidth()
    {
        menuMoves.EndNewWidth();

        // The window can close before this runs: its page is not there to be asked any more.
        if (closed)
        {
            return;
        }

        if (SettingsPageMoves.MissedTheUsers(Scroller.VerticalOffset, keepsPlace: menuSpot is not null))
        {
            FollowPage();
        }
        else
        {
            KeepPlace();
        }
    }

    /// <summary>Puts the marked place back where it stood in the view (<see cref="menuSpot"/>), as far as the page goes.</summary>
    private void KeepPlace()
    {
        // The window can close between the new width and the second time: its page is not there to be asked any more.
        if (closed || menuSpot is not { } spot)
        {
            return;
        }

        var stops = PageStops();
        int at = stops.FindIndex(stop => stop.Place == menu.Current);
        if (at < 0)
        {
            return;
        }

        // A glide under way goes on, or gets a new goal; it must not be cut short (SettingsPageMoves.IsGliding).
        double offset = SettingsMenu.OffsetKeeping(spot, stops[at].Top, HeightOf(menu.Current), Scroller.ScrollableHeight);
        if (!menuMoves.IsGlidingTo(offset))
        {
            PutPage(offset, glides: menuMoves.IsGliding);
        }
    }

    /// <summary>Notes where the marked place stands in the view (<see cref="menuSpot"/>).</summary>
    /// <param name="stops">The page's titles and cards as laid out now.</param>
    /// <param name="offset">How far the page is scrolled, or will be once it arrives.</param>
    private void RememberSpot(List<SettingsStop> stops, double offset)
    {
        int at = stops.FindIndex(stop => stop.Place == menu.Current);
        menuSpot = at < 0 || SettingsPageMoves.AreSame(offset, 0) ? null : new SettingsSpot(stops[at].Top - offset, HeightOf(menu.Current));
    }

    /// <summary>How high a title or a card is on the page now.</summary>
    /// <param name="place">Which one.</param>
    /// <returns>The height.</returns>
    private double HeightOf(SettingsPlace place)
    {
        var (title, _, cards) = menuSections[place.Section];
        return place.IsTitle ? title.ActualHeight : cards[place.Setting].ActualHeight;
    }

    /// <summary>Marks what the page shows now, and scrolls a long menu so that the mark can be seen.</summary>
    private void FollowPage()
    {
        var stops = PageStops();
        if (SettingsMenu.InView(stops, Scroller.VerticalOffset, Scroller.ViewportHeight, Scroller.ExtentHeight) is { } place && menu.Follow(place))
        {
            DrawMenu();
        }

        RememberSpot(stops, Scroller.VerticalOffset);
    }

    /// <summary>Where the titles and cards stand on the page as laid out now, from top to bottom, without what a search hides.</summary>
    /// <returns>The places.</returns>
    private List<SettingsStop> PageStops()
    {
        // The offsets of the last layout, which is what the page shows; reading them costs no layout of its own. They are asked
        // for with every step of a scroll.
        var stops = new List<SettingsStop>(menuPlaces.Count + menuSections.Count);
        for (int section = 0; section < menuSections.Count; section++)
        {
            var (title, _, cards) = menuSections[section];
            if (title.Visibility == Visibility.Visible)
            {
                stops.Add(new SettingsStop(SettingsPlace.Of(section), title.ActualOffset.Y));
            }

            for (int setting = 0; setting < cards.Count; setting++)
            {
                if (cards[setting].Visibility == Visibility.Visible)
                {
                    stops.Add(new SettingsStop(new SettingsPlace(section, setting), cards[setting].ActualOffset.Y));
                }
            }
        }

        return stops;
    }

    /// <summary>
    /// A search shows, changed, or ended: the menu holds what the page does, with the same words marked.
    /// </summary>
    /// <param name="query">The query, or <see langword="null"/> once the search ended.</param>
    /// <param name="found">The matches of the cards that stay, by card.</param>
    private void FilterMenu(SettingsSearchQuery? query, IReadOnlyDictionary<SettingsCard, SettingsSearchMatch> found)
    {
        menu.Filter(query is null ? null : found.Keys.Select(card => menuPlaces[card]));
        var brush = query is null ? null : HighlightBrush();
        foreach (var (title, row, cards) in menuSections)
        {
            // The page's titles have the strongest text color, in the window's own theme.
            row.Found = brush is null ? null : new SearchHighlight(SettingsSearch.Mark(query!, title.Text), brush, title.Foreground);
            for (int i = 0; i < cards.Count; i++)
            {
                row.Settings[i].Found = brush is not null && found.TryGetValue(cards[i], out var match)
                    ? new SearchHighlight(SettingsSearch.Mark(match, cards[i].Header), brush, title.Foreground)
                    : null;
            }
        }

        DrawMenu();
    }

    /// <summary>Writes the menu's state into its rows.</summary>
    private void DrawMenu()
    {
        drawingMenu = true;
        try
        {
            for (int section = 0; section < menuSections.Count; section++)
            {
                var row = menuSections[section].Row;
                row.IsShown = menu.Shows(SettingsPlace.Of(section));
                row.IsCurrent = menu.Current.Section == section;
                for (int setting = 0; setting < row.Settings.Count; setting++)
                {
                    var place = new SettingsPlace(section, setting);
                    row.Settings[setting].IsShown = menu.Shows(place);
                    row.Settings[setting].IsCurrent = menu.Current == place;
                }

                // Last: the list opens with its rows already right.
                row.IsOpen = menu.IsOpen(section);
            }
        }
        finally
        {
            drawingMenu = false;
        }

        MenuView.RevealCurrent();
    }
}
