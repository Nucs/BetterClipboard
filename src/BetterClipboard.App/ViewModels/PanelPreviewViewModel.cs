using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>A button in the header of a small panel (<see cref="PanelPreviewViewModel"/>).</summary>
/// <param name="Glyph">Its glyph, or empty for the groups button, whose ribbon is a path.</param>
/// <param name="IsOn">Whether it is drawn as switched on: the pin of a pinned panel, the glass of an open search box.</param>
public sealed record PanelPreviewButton(string Glyph, bool IsOn)
{
    /// <summary>Shows the font glyph.</summary>
    public Visibility GlyphVisibility => Glyph.Length > 0 && !IsOn ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows the font glyph in the accent color, on the ground of a switched-on button.</summary>
    public Visibility OnVisibility => Glyph.Length > 0 && IsOn ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows the groups button's ribbon.</summary>
    public Visibility RibbonVisibility => Glyph.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// The top or the end of the panel, drawn small beside Settings › Panel › Search box and Bottom bar (CLAUDE.md §2.92): what the
/// choice does to the panel, with the user's own header buttons and cards arranged as theirs are.
/// </summary>
/// <remarks>
/// Made anew for every change of what it shows; only its cards live on, and follow their settings themselves. UI thread only,
/// like the cards.
/// </remarks>
public sealed class PanelPreviewViewModel
{
    /// <summary>What the drawn search finds: a part of the address on the card below it, the same in every language.</summary>
    private const string SearchedFor = "better";

    /// <summary>The room for the cards in DIPs: the top of the list, cut off, and its end with the bar and without it.</summary>
    private const double TopCardsHeight = 58, EndCardsHeight = 104, BarHeight = 23;

    /// <summary>Creates a preview; <see cref="Tops"/> and <see cref="End"/> say what it is.</summary>
    /// <param name="caption">What it shows, in the interface language.</param>
    /// <param name="cards">The cards in it.</param>
    private PanelPreviewViewModel(string caption, IReadOnlyList<ClipItemViewModel> cards)
    {
        Caption = caption;
        Cards = cards;
    }

    /// <summary>What it shows, over it.</summary>
    public string Caption { get; }

    /// <summary>The cards in it.</summary>
    public IReadOnlyList<ClipItemViewModel> Cards { get; }

    /// <summary>The header and the tabs show: the top of the panel, not its end.</summary>
    public Visibility TopVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>The name and the buttons show, not covered by a search box open in the header.</summary>
    public Visibility HeaderVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>A search box stands in the header.</summary>
    public Visibility SearchInHeaderVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>A search box stands in a row of its own.</summary>
    public Visibility SearchRowVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>The search box holds a typed text; it shows its placeholder otherwise.</summary>
    public Visibility TypedVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>The placeholder shows.</summary>
    public Visibility PlaceholderVisibility => TypedVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The search box ends with a ×: the one behind a glass.</summary>
    public Visibility CloseVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>The bottom bar shows.</summary>
    public Visibility BarVisibility { get; private init; } = Visibility.Collapsed;

    /// <summary>The text in the search box.</summary>
    public string Typed => SearchedFor;

    /// <summary>The panel's own placeholder.</summary>
    public string Placeholder { get; } = UiText.Translate(FlyoutViewModel.DefaultSearchPlaceholder);

    /// <summary>The panel's own key hints for the place of the search box.</summary>
    public string KeyHint { get; private init; } = string.Empty;

    /// <summary>The number of items, a made-up one.</summary>
    public string Status { get; } = UiText.Plural(213, $"{213:N0} item", $"{213:N0} items");

    /// <summary>The header's buttons, from left to right.</summary>
    public IReadOnlyList<PanelPreviewButton> Buttons { get; private init; } = [];

    /// <summary>The tab the panel is in.</summary>
    public string ShownTab { get; } = UiText.Translate("All");

    /// <summary>The tabs after it that every panel has.</summary>
    public IReadOnlyList<string> OtherTabs { get; } =
        [UiText.Translate("Pinned"), UiText.Translate("Text"), UiText.Translate("Images"), UiText.Translate("Links"), UiText.Translate("Files")];

    /// <summary>The room the cards have, in DIPs.</summary>
    public double CardsHeight { get; private init; }

    /// <summary>Which end of the cards is in sight when they need more room than they have.</summary>
    public VerticalAlignment CardsAlignment { get; private init; } = VerticalAlignment.Top;

    /// <summary>
    /// The top of the panel for a place of the search box: as it opens, and, where the box is behind a glass, once it is open.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="card">The card under the tabs.</param>
    /// <param name="hasButton">Which of the hideable buttons this copy's panel has (one without updates has no button for them).</param>
    /// <returns>Two previews, or one for a box that is always there.</returns>
    public static IReadOnlyList<PanelPreviewViewModel> Tops(AppSettings settings, ClipItemViewModel card, Func<PanelButton, bool> hasButton)
    {
        var place = settings.SearchBoxPlaceValue;
        if (!SearchBoxPlaces.HasGlass(place))
        {
            return [Top(UiText.Translate("The panel, always with its search box"), isOpen: false)];
        }

        return
        [
            Top(UiText.Translate("The panel as it opens"), isOpen: false),
            Top(UiText.Translate("After a click on the glass, Ctrl+F or the first letter"), isOpen: true),
        ];

        PanelPreviewViewModel Top(string caption, bool isOpen)
        {
            bool inHeader = isOpen && place == SearchBoxPlace.InHeader;
            return new PanelPreviewViewModel(caption, [card])
            {
                TopVisibility = Visibility.Visible,
                HeaderVisibility = inHeader ? Visibility.Collapsed : Visibility.Visible,
                SearchInHeaderVisibility = inHeader ? Visibility.Visible : Visibility.Collapsed,
                SearchRowVisibility = place == SearchBoxPlace.Always || (isOpen && !inHeader) ? Visibility.Visible : Visibility.Collapsed,
                TypedVisibility = isOpen ? Visibility.Visible : Visibility.Collapsed,
                CloseVisibility = isOpen ? Visibility.Visible : Visibility.Collapsed,
                Buttons = HeaderButtons(settings, isOpen, hasButton),
                CardsHeight = TopCardsHeight,
            };
        }
    }

    /// <summary>The end of the panel, with its bar or without it.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="cards">The last cards of the list.</param>
    /// <returns>The preview.</returns>
    public static PanelPreviewViewModel End(AppSettings settings, IReadOnlyList<ClipItemViewModel> cards) => new(
        settings.ShowBottomBar ? UiText.Translate("The end of the panel, with the bar") : UiText.Translate("The end of the panel: the cards take the bar's room"),
        cards)
    {
        BarVisibility = settings.ShowBottomBar ? Visibility.Visible : Visibility.Collapsed,
        KeyHint = UiText.Translate(FlyoutViewModel.DefaultKeyHintFor(settings.SearchBoxPlaceValue)),
        CardsHeight = settings.ShowBottomBar ? EndCardsHeight : EndCardsHeight + BarHeight,
        CardsAlignment = VerticalAlignment.Bottom,
    };

    /// <summary>The header's buttons as the user's panel has them, the glass first and Settings last.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="isOpen">Whether the search box is open: then the glass is switched on.</param>
    /// <param name="hasButton">Which of the hideable buttons this copy's panel has.</param>
    /// <returns>The buttons.</returns>
    private static IReadOnlyList<PanelPreviewButton> HeaderButtons(AppSettings settings, bool isOpen, Func<PanelButton, bool> hasButton)
    {
        var buttons = new List<PanelPreviewButton>();
        if (SearchBoxPlaces.HasGlass(settings.SearchBoxPlaceValue))
        {
            buttons.Add(new PanelPreviewButton("\uE721", isOpen));
        }

        foreach (var button in PanelButtons.Arrange(settings.PanelButtonOrder).Where(button => hasButton(button) && !PanelButtons.IsHidden(settings.HiddenPanelButtons, button)))
        {
            // The pin of a pinned panel is the filled one (E842), as in the header.
            bool isPinned = button == PanelButton.KeepOpen && settings.KeepPanelOpen;
            buttons.Add(new PanelPreviewButton(isPinned ? "\uE842" : PanelButtonRowViewModel.GlyphOf(button), isPinned));
        }

        buttons.Add(new PanelPreviewButton("\uE713", false));
        return buttons;
    }
}
