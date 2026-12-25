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
    /// Views.CaptionInlines, the title bold or not), and the title of its second line when it goes there, without the pieces the
    /// user hides (ClipItemViewModel.Parts.cs). Refreshed on every flyout show (the time), and when the entry changes
    /// (<see cref="Update"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Caption))]
    public partial CaptionLine Line { get; private set; }

    /// <summary>
    /// The first row as one text, title included: source app · relative time · extra facts. What a view that shows plain text
    /// uses (the text viewer's header).
    /// </summary>
    /// <remarks>
    /// Always whole, whatever the cards hide (CLAUDE.md §2.87): the viewer is where a user who took the app and the time off the
    /// cards still finds them. Worded at each read.
    /// </remarks>
    public string Caption => CardCaption.Compose(Entry.Title, Pieces(), CardPartSet.Everything).Text;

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
    /// <para>
    /// For a card that is not stored (an archived prompt, a shell command, an Everything pick), the row it has now: titling it
    /// keeps it as a history entry first, whose row then names it the way such entries are named.
    /// </para>
    /// <para>
    /// Without the pieces the cards hide, but with the title even while cards show none (<see cref="ShowsTitles"/>): a dialog
    /// that ignored every key typed into it would look broken.
    /// </para>
    /// </remarks>
    /// <param name="title">The title to show, or <see langword="null"/> for the row without one.</param>
    /// <returns>The row, split around the title, and the second line's title.</returns>
    public CaptionLine CaptionFor(CardTitle? title) => CardCaption.Compose(title, Pieces(), parts.With(CardPart.Title, shown: true));

    /// <summary>
    /// Whether the card shows the title it has (Settings › Panel › What cards show › <i>Title</i>): the title dialog says so when
    /// it does not, since a title saved then changes nothing the user can see.
    /// </summary>
    public bool ShowsTitles => parts.Shows(CardPart.Title);

    /// <summary>The weight titles are drawn with.</summary>
    /// <param name="bold">Whether titles are bold.</param>
    /// <returns><see cref="FontWeights.Bold"/> or <see cref="FontWeights.Normal"/>.</returns>
    public static global::Windows.UI.Text.FontWeight WeightFor(bool bold) => bold ? FontWeights.Bold : FontWeights.Normal;
}
