using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// How the panel and its cards look, in Settings › Panel: <i>What cards show</i>, <i>Card titles</i>, <i>Search box</i> and
/// <i>Bottom bar</i> (CLAUDE.md §2.87, §2.92). Each area has examples right beside its choices, redrawn at every click, and Reset,
/// Shuffle and Undo under them (the owner's design of 2026-12-24).
/// </summary>
/// <remarks>
/// <para>
/// The examples are cards like the panel's (<see cref="ClipItemViewModel"/>), so what a circle does to them is what it does to
/// every card: the same rules lay both out. They follow the cards' font and <i>Bold titles</i> too.
/// </para>
/// <para>
/// Every change goes one way: saved (<see cref="ChangeLook"/>), noted for Undo, and shown again from what was saved. So a circle,
/// its example and the panel never say three different things.
/// </para>
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>What was changed in the areas since the window opened, for the Undo buttons.</summary>
    private readonly PanelLookHistory lookHistory = new();

    /// <summary>The areas' buttons and examples, made at their first use (<see cref="Look"/>).</summary>
    private readonly Dictionary<PanelArea, LookAreaViewModel> looks = [];

    /// <summary>Whether the examples' titles show instead of the app now (<see cref="CardSamples.For"/>): made that way, they are made anew when it changes.</summary>
    private bool examplesHideSource;

    /// <summary>
    /// Runs a change of the user's in the areas; the window puts its own around it, so that the control they made it with stays
    /// where it is on screen while examples above it grow or shrink (<c>SettingsWindow.KeepInPlace</c>). Just the change until then.
    /// </summary>
    public Action<Action> KeepInPlace { get; set; } = static change => change();

    /// <summary>What the small panels were drawn for, so they are drawn anew only when something in them changes.</summary>
    private (string Place, bool Bar, string Buttons, bool Pinned)? previewsDrawnFor;

    /// <summary>The table <i>About the copy</i>.</summary>
    public CircleTableViewModel CopyTable => field ??= PartTable(CardPartGroup.Copy);

    /// <summary>The table <i>What you added</i>.</summary>
    public CircleTableViewModel AddedTable => field ??= PartTable(CardPartGroup.Added);

    /// <summary>The table <i>Content</i>.</summary>
    public CircleTableViewModel ContentTable => field ??= PartTable(CardPartGroup.Content);

    /// <summary>The order of the words on the lines.</summary>
    public WordOrderViewModel WordOrder => field ??= new WordOrderViewModel((word, later) =>
        ChangeLook(s => s with { CardWordOrder = CardWordOrder.From(s.CardWordOrder).Move(word, later).ToNames() }));

    /// <summary>The side of each line.</summary>
    public CircleTableViewModel LineSides => field ??= new CircleTableViewModel(
        UiText.Translate("Where the words stand"),
        [UiText.Translate("Left"), UiText.Translate("Right"), UiText.Translate("Split")],
        BothSides(),
        (row, column) => ChangeLook(s => row == 0 ? s with { CardLineAbove = SideNames[column] } : s with { CardLineBelow = SideNames[column] }));

    /// <summary>Where the titles go.</summary>
    public CircleTableViewModel TitlePlaces => field ??= TitlePlaceTable(place => ChangeLook(s => PanelAreas.PlaceTitles(s, place)));

    /// <summary>The buttons and examples beside <i>About the copy</i>. A property for each area: x:Bind takes no argument.</summary>
    public LookAreaViewModel CopyLook => Look(PanelArea.Copy);

    /// <summary>The buttons and examples beside <i>What you added</i>.</summary>
    public LookAreaViewModel AddedLook => Look(PanelArea.Added);

    /// <summary>The buttons and examples beside <i>Content</i>.</summary>
    public LookAreaViewModel ContentLook => Look(PanelArea.Content);

    /// <summary>The buttons and examples beside <i>The lines</i>.</summary>
    public LookAreaViewModel LinesLook => Look(PanelArea.Lines);

    /// <summary>The buttons and examples beside the titles' choices.</summary>
    public LookAreaViewModel TitlesLook => Look(PanelArea.Titles);

    /// <summary>The buttons under the search box's small panels.</summary>
    public LookAreaViewModel SearchBoxLook => Look(PanelArea.SearchBox);

    /// <summary>The buttons under the bottom bar's small panel.</summary>
    public LookAreaViewModel BottomBarLook => Look(PanelArea.BottomBar);

    /// <summary>The buttons at the top of <i>What cards show</i>, for all of its areas at once.</summary>
    public LookAreaViewModel AllCardsLook => field ??= new LookAreaViewModel(UiText.Translate("What cards show"), PanelAreas.OfCards, ActOnLook);

    /// <summary>Settings › Panel › Search box: 0 behind a glass that opens it in the header, 1 one that opens it under the header, 2 always there.</summary>
    [ObservableProperty]
    public partial int SearchBoxPlaceIndex { get; set; }

    /// <summary>Settings › Panel › Bottom bar (<see cref="AppSettings.ShowBottomBar"/>).</summary>
    [ObservableProperty]
    public partial bool ShowBottomBar { get; set; }

    /// <summary>The small panels beside the search box's choices.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PanelPreviewViewModel> SearchBoxPreviews { get; private set; } = [];

    /// <summary>The small panel beside the bottom bar's switch, in a list like the others.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PanelPreviewViewModel> BottomBarPreviews { get; private set; } = [];

    /// <summary>The sides' stored names, in the order of <see cref="LineSides"/>' columns.</summary>
    private static string[] SideNames { get; } = [.. Enum.GetValues<LineSide>().Select(Core.Presentation.LineSides.Name)];

    /// <summary>
    /// Draws the examples in the cards' font of now (UI thread; <see cref="AppController.CopiedTextFontsChanged"/>): a font
    /// picked further down the page shows on them as it does on the panel's cards.
    /// </summary>
    public void RefreshCardSampleFonts()
    {
        var font = ClipItemViewModel.UseCardFont(controller.CopiedTextFonts);
        foreach (var card in ExampleCards())
        {
            card.ApplyCardFont(font);
        }
    }

    /// <summary>
    /// The table of a title's places: the start, the end, or a line of its own, above the content and below it. Settings asks
    /// for every title, the title dialog for one.
    /// </summary>
    /// <param name="chosen">Called with the place the user picks.</param>
    /// <returns>The table, nothing chosen until <see cref="ShowTitlePlace"/>.</returns>
    internal static CircleTableViewModel TitlePlaceTable(Action<TitlePlace> chosen) => new(
        UiText.Translate("Where titles stand"),
        [UiText.Translate("At the start"), UiText.Translate("At the end"), UiText.Translate("Own line")],
        BothSides(),
        (row, column) => chosen((TitlePlace)((row * TitlePlacesPerSide) + column)),
        oneChoice: true);

    /// <summary>Shows a place in a table of <see cref="TitlePlaceTable"/>.</summary>
    /// <param name="table">The table.</param>
    /// <param name="place">The place.</param>
    internal static void ShowTitlePlace(CircleTableViewModel table, TitlePlace place) => table.ShowOne((int)place / TitlePlacesPerSide, (int)place % TitlePlacesPerSide);

    /// <summary>How many places a title has on one side of the content: <see cref="TitlePlace"/>'s first three are above it, the others their twins below.</summary>
    private const int TitlePlacesPerSide = 3;

    /// <summary>The two rows of a table that asks the same above and below the content.</summary>
    /// <returns>The rows.</returns>
    private static CircleRow[] BothSides() => [new(UiText.Translate("Above the content")), new(UiText.Translate("Below the content"))];

    /// <summary>
    /// The table of a group of parts: its own row first, which moves all of them, then a row per part; a circle for each place
    /// a part can have (<see cref="CardParts.CanStand"/>).
    /// </summary>
    /// <param name="group">The group.</param>
    /// <returns>The table.</returns>
    private CircleTableViewModel PartTable(CardPartGroup group)
    {
        var parts = CardParts.In(group);
        var places = PlacesOf(group);
        return new CircleTableViewModel(
            CardPartLabels.Of(group),
            places.Select(place => CardPartLabels.Of(place, group == CardPartGroup.Content)).ToArray(),
            [
                new CircleRow(CardPartLabels.Of(group), IsHeading: true),
                .. parts.Select(part => new CircleRow(CardPartLabels.Of(part), Columns: Enumerable.Range(0, places.Length).Where(column => CardParts.CanStand(part, places[column])).ToArray())),
            ],
            (row, column) => ChangeLook(s => row == 0 ? PanelAreas.Move(s, group, places[column]) : PanelAreas.Move(s, parts[row - 1], places[column])));
    }

    /// <summary>The places a group's table has a column for: those any of its parts can have.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The places, from left to right.</returns>
    private static CardPlace[] PlacesOf(CardPartGroup group) => Enum.GetValues<CardPlace>().Where(place => CardParts.In(group).Any(part => CardParts.CanStand(part, place))).ToArray();

    /// <summary>An area's buttons and examples, made at the first question.</summary>
    /// <param name="area">The area.</param>
    /// <returns>The same object every time.</returns>
    private LookAreaViewModel Look(PanelArea area)
    {
        if (!looks.TryGetValue(area, out var look))
        {
            string name = area switch
            {
                PanelArea.Copy => CardPartLabels.Of(CardPartGroup.Copy),
                PanelArea.Added => CardPartLabels.Of(CardPartGroup.Added),
                PanelArea.Content => CardPartLabels.Of(CardPartGroup.Content),
                PanelArea.Lines => UiText.Translate("The lines"),
                PanelArea.Titles => UiText.Translate("Card titles"),
                PanelArea.SearchBox => UiText.Translate("Search box"),
                _ => UiText.Translate("Bottom bar"),
            };
            look = new LookAreaViewModel(name, [area], ActOnLook)
            {
                Examples = CardSamples.For(area, DateTimeOffset.UtcNow, examplesHideSource).Select(sample => new CardExampleViewModel(sample.Caption, ExampleCard(sample), sample.UnderMouse)).ToArray(),
            };
            looks.Add(area, look);
        }

        return look;
    }

    /// <summary>Every card the examples are made of; the small panels show some of them again.</summary>
    /// <returns>The cards.</returns>
    private IEnumerable<ClipItemViewModel> ExampleCards() => PanelAreas.All.SelectMany(area => Look(area).Examples).Select(example => example.Card);

    /// <summary>A sample as a card: a prompt and a command through the same makers their tabs use, the others as entries.</summary>
    /// <param name="sample">The sample.</param>
    /// <returns>The card, showing the sample's own number of lines, and held when the mouse is drawn on it.</returns>
    private static ClipItemViewModel ExampleCard(CardSample sample)
    {
        var card = sample.Prompt is { } prompt ? ClipItemViewModel.ForPrompt(prompt, -100)
            : sample.Command is { } command ? ClipItemViewModel.ForCommand(command, -101)
            : new ClipItemViewModel(sample.Entry!, _ => Task.FromResult<byte[]?>(null), groupId => sample.Groups.FirstOrDefault(group => group.Id == groupId));
        card.ApplyCardLines(sample.Lines);
        card.HasDraft = sample.HasDraft;
        card.SetHeld(sample.UnderMouse);
        return card;
    }

    /// <summary>
    /// Makes one change of the user's in the areas: it is saved, which the controller applies to the panel at once, noted for
    /// Undo, and shown in every area, since the choices of one change the examples of all.
    /// </summary>
    /// <param name="change">The change.</param>
    private void ChangeLook(Func<AppSettings, AppSettings> change)
    {
        if (loading)
        {
            return; // the page shows what is saved, and nobody chose anything
        }

        KeepInPlace(() =>
        {
            var before = controller.Settings.Current;
            controller.Settings.Update(change);
            var after = controller.Settings.Current;
            lookHistory.Note(before, after);
            ShowLook(after);
        });
    }

    /// <summary>Reset, Shuffle or Undo was pressed.</summary>
    /// <param name="act">Which.</param>
    /// <param name="areas">The areas it acts on.</param>
    private void ActOnLook(LookAreaViewModel.Act act, IReadOnlyList<PanelArea> areas)
    {
        if (act != LookAreaViewModel.Act.Undo)
        {
            ChangeLook(s => areas.Aggregate(s, (look, area) => act == LookAreaViewModel.Act.Reset ? PanelAreas.Reset(look, area) : PanelAreas.Shuffle(look, area, Random.Shared)));
            return;
        }

        KeepInPlace(() =>
        {
            // Only the areas are taken from what the history gives back: another setting may have been saved meanwhile. Not noted
            // itself: Undo walks back, and pressing it twice must not come forward again.
            var restored = lookHistory.Undo(controller.Settings.Current, [.. areas]);
            controller.Settings.Update(s => areas.Aggregate(s, (look, area) => PanelAreas.Take(look, restored, area)));
            ShowLook(controller.Settings.Current);
        });
    }

    /// <summary>
    /// Shows a snapshot's looks in the areas without saving anything: the circles, the order, the examples, the small panels and
    /// the buttons. Called by <see cref="Load"/>, and at once after the user's own change.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void ShowLook(AppSettings settings)
    {
        bool was = loading;
        loading = true;
        try
        {
            var arrangement = settings.CardArrangement;
            foreach (var (table, group) in new[] { (CopyTable, CardPartGroup.Copy), (AddedTable, CardPartGroup.Added), (ContentTable, CardPartGroup.Content) })
            {
                var places = PlacesOf(group);
                table.Show([ColumnOf(arrangement.PlaceOf(group)), .. CardParts.In(group).Select(part => ColumnOf(arrangement.PlaceOf(part)))]);

                int? ColumnOf(CardPlace? place) => place is { } known ? Array.IndexOf(places, known) : null;
            }

            WordOrder.Show(arrangement.Order);
            LineSides.Show([(int)arrangement.AboveSide, (int)arrangement.BelowSide]);
            ShowTitlePlace(TitlePlaces, arrangement.TitlePlace);
            BoldCardTitles = settings.BoldCardTitles;
            CardTitleHidesSource = settings.CardTitleHidesSource;
            SearchBoxPlaceIndex = (int)settings.SearchBoxPlaceValue;
            ShowBottomBar = settings.ShowBottomBar;
            ShowExamples(settings);
            ShowPreviews(settings);
            foreach (var look in PanelAreas.All.Select(Look).Append(AllCardsLook))
            {
                look.Show(settings, lookHistory);
            }
        }
        finally
        {
            loading = was;
        }
    }

    /// <summary>Arranges the examples as the settings say, and draws their titles and texts as they say.</summary>
    /// <param name="settings">The settings.</param>
    private void ShowExamples(AppSettings settings)
    {
        if (examplesHideSource != settings.CardTitleHidesSource)
        {
            // A title carries this choice itself, as on a card: the examples get titles made with the new one.
            examplesHideSource = settings.CardTitleHidesSource;
            var now = DateTimeOffset.UtcNow;
            foreach (var area in PanelAreas.All)
            {
                foreach (var (example, sample) in Look(area).Examples.Zip(CardSamples.For(area, now, examplesHideSource)))
                {
                    if (sample.Entry is { } entry)
                    {
                        example.Card.Update(entry);
                    }
                }
            }
        }

        foreach (var card in ExampleCards())
        {
            card.ApplyArrangement(settings.CardArrangement);
            card.ApplyTitlesBold(settings.BoldCardTitles);
        }

        RefreshCardSampleFonts();
    }

    /// <summary>
    /// Draws the small panels of the search box and the bottom bar, when anything in them changed; the cards in them are
    /// examples of the other areas, and follow their arrangement themselves.
    /// </summary>
    /// <param name="settings">The settings.</param>
    private void ShowPreviews(AppSettings settings)
    {
        var drawnFor = (settings.SearchBoxPlace, settings.ShowBottomBar, string.Join(' ', [.. settings.PanelButtonOrder, "-", .. settings.HiddenPanelButtons]), settings.KeepPanelOpen);
        if (previewsDrawnFor == drawnFor)
        {
            return;
        }

        previewsDrawnFor = drawnFor;
        var link = TitlesLook.Examples.First(example => example.Card.Kind == ClipKind.Link).Card;
        var edited = CopyLook.Examples.First(example => example.Card.Kind == ClipKind.Text && example.Card.Prompt is null).Card;
        var color = ContentLook.Examples.First(example => example.Card.Kind == ClipKind.Color).Card;
        SearchBoxPreviews = PanelPreviewViewModel.Tops(settings, link, IsPanelButtonListed);
        BottomBarPreviews = [PanelPreviewViewModel.End(settings, [link, edited, color])];
    }

    /// <summary>The user ticked or unticked <i>Bold titles</i>.</summary>
    /// <param name="value">New value.</param>
    partial void OnBoldCardTitlesChanged(bool value) => ChangeLook(s => s with { BoldCardTitles = value });

    /// <summary>The user ticked or unticked <i>New titles show instead of the app</i>.</summary>
    /// <param name="value">New value.</param>
    partial void OnCardTitleHidesSourceChanged(bool value) => ChangeLook(s => s with { CardTitleHidesSource = value });

    /// <summary>The user picked a place for the search box.</summary>
    /// <param name="value">The choice; -1 (nothing chosen, while the list is built) and anything past the last changes nothing.</param>
    partial void OnSearchBoxPlaceIndexChanged(int value)
    {
        if (Enum.IsDefined((SearchBoxPlace)value))
        {
            ChangeLook(s => s with { SearchBoxPlace = SearchBoxPlaces.Name((SearchBoxPlace)value) });
        }
    }

    /// <summary>The user switched the bottom bar.</summary>
    /// <param name="value">New value.</param>
    partial void OnShowBottomBarChanged(bool value) => ChangeLook(s => s with { ShowBottomBar = value });
}
