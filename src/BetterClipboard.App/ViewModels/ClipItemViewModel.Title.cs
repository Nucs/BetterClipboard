using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// What a card shows of the title the user gave it (CLAUDE.md §2.73): its first row split around the title, the title's own
/// line under that row, and how heavy titles are drawn (Settings › Panel › Card titles).
/// </summary>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// Whether every card made from now on draws its title bold (<see cref="AppSettings.BoldCardTitles"/>): set by the panel
    /// when it is made and whenever the setting changes (<see cref="FlyoutViewModel.ApplyCardTitles"/>), which also tells the
    /// cards that exist already. UI thread only, like every card; shared for the reason <see cref="DefaultCardLines"/> gives.
    /// </summary>
    public static bool DefaultTitlesBold { get; set; } = true;

    /// <summary>
    /// The card's first row, split around its title (the card template draws the parts as runs of one text block through
    /// Views.CaptionInlines, the title bold or not), and the title of its second line when it goes there. Refreshed on every flyout show (the time),
    /// and when the entry changes (<see cref="Update"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Caption))]
    [NotifyPropertyChangedFor(nameof(SecondLineVisibility))]
    public partial CaptionLine Line { get; private set; }

    /// <summary>
    /// The first row as one text, title included: source app · relative time · extra facts. What a view that shows plain text
    /// uses (the text viewer's header).
    /// </summary>
    public string Caption => Line.Text;

    /// <summary>The title's own line under the first row: shown when the card's title goes there.</summary>
    public Visibility SecondLineVisibility => Line.SecondLine.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>How heavy the card's title is drawn: bold, or the text's normal weight (<see cref="DefaultTitlesBold"/>).</summary>
    [ObservableProperty]
    public partial global::Windows.UI.Text.FontWeight TitleWeight { get; private set; } = WeightFor(DefaultTitlesBold);

    /// <summary>The title the user gave the card, or <see langword="null"/>; a card that is not stored never has one.</summary>
    public CardTitle? Title => Entry.Title;

    /// <summary>
    /// Draws this card's title bold or not from now on (the setting changed). A card without a title takes the weight too, for
    /// the title it may get.
    /// </summary>
    /// <param name="bold">Whether titles are bold.</param>
    public void ApplyTitlesBold(bool bold) => TitleWeight = WeightFor(bold);

    /// <summary>
    /// The card's first row as it would read with another title (the title dialog's preview): the same pieces as the card's
    /// own row, the title placed and the source kept or left out as <paramref name="title"/> says.
    /// </summary>
    /// <remarks>
    /// For a card that is not stored (an archived prompt, a shell command, an Everything pick), the row it has now: titling it
    /// keeps it as a history entry first, whose row then names it the way such entries are named.
    /// </remarks>
    /// <param name="title">The title to show, or <see langword="null"/> for the row without one.</param>
    /// <returns>The row, split around the title, and the second line's title.</returns>
    public CaptionLine CaptionFor(CardTitle? title) => BuildCaption(title);

    /// <summary>The weight titles are drawn with.</summary>
    /// <param name="bold">Whether titles are bold.</param>
    /// <returns><see cref="FontWeights.Bold"/> or <see cref="FontWeights.Normal"/>.</returns>
    public static global::Windows.UI.Text.FontWeight WeightFor(bool bold) => bold ? FontWeights.Bold : FontWeights.Normal;
}
