using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// What a card shows of the title the user gave it (CLAUDE.md §2.73): how heavy titles are drawn, and what the title dialog's
/// preview draws of the card (Settings › Panel › Card titles). Where the title stands is a matter of the card's lines
/// (ClipItemViewModel.Parts.cs).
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
    /// All of the card's words as one text, title included: source app · relative time · extra facts. What a view that shows
    /// plain text uses (the text viewer's header).
    /// </summary>
    /// <remarks>
    /// Always whole and on one line, whatever the cards hide and wherever they put it (CLAUDE.md §2.87): the viewer is where a
    /// user who took the app and the time off the cards still finds them. Worded at each read.
    /// </remarks>
    public string Caption => CardCaption.WholeLine(Entry.Title, Pieces());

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
    /// The card as it would look with another title (the title dialog's preview): its lines with the title placed and the source
    /// kept or left out as <paramref name="title"/> says, and the look that goes with them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a card that is not stored (an archived prompt, a shell command, an Everything pick), the lines it has now: titling it
    /// keeps it as a history entry first, whose lines then name it the way such entries are named.
    /// </para>
    /// <para>
    /// The card at rest, without the pieces the cards hide, but always with the title, also while cards show none
    /// (<see cref="ShowsTitles"/>): a dialog that ignored every key typed into it would look broken. And always with its content,
    /// which says which card is being titled; without the marks, which the preview does not draw.
    /// </para>
    /// </remarks>
    /// <param name="title">The title to show, or <see langword="null"/> for the card without one.</param>
    /// <returns>The lines and the look.</returns>
    public (CardLines Lines, CardLook Look) WithTitle(CardTitle? title)
    {
        CardPart[] always = [CardPart.Title, CardPart.Text, CardPart.Picture, CardPart.Color, CardPart.ColorCode];
        var shown = arrangement with { Places = always.Aggregate(arrangement.Places, (places, part) => places.With(part, CardPlace.Above)) };
        var lines = CardCaption.Compose(title, Pieces(), shown);
        var words = LineFacts.Of(lines);
        var facts = new CardFacts(Kind, HasDraft: false, HasGroups: false, IsPinned: false, IsCutOff: false);
        return (lines, CardLook.For(CardLayout.For(facts, shown, words, words, isHeld: false)));
    }

    /// <summary>
    /// Whether the card ever shows the title it has (Settings › Panel › What cards show › <i>Title</i>): the title dialog says so
    /// when it does not, since a title saved then changes nothing the user can see.
    /// </summary>
    public bool ShowsTitles => arrangement.Places.Of(CardPart.Title) != CardPlace.Hidden;

    /// <summary>The weight titles are drawn with.</summary>
    /// <param name="bold">Whether titles are bold.</param>
    /// <returns><see cref="FontWeights.Bold"/> or <see cref="FontWeights.Normal"/>.</returns>
    public static global::Windows.UI.Text.FontWeight WeightFor(bool bold) => bold ? FontWeights.Bold : FontWeights.Normal;
}
