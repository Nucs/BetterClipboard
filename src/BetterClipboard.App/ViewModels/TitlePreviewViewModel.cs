using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// The title dialog's live preview (CLAUDE.md §2.73; the owner chose "With a live preview"): the card drawn as it will look
/// with the title being typed, its place and whether it shows instead of the source — changing as the user types and picks.
/// The panel's <c>TitlePreviewTemplate</c> draws it with the card template's own pieces and theme colors.
/// </summary>
/// <remarks>UI thread only, like the card it shows.</remarks>
public sealed partial class TitlePreviewViewModel : ObservableObject
{
    /// <summary>The most characters of the card's text the preview's one line is given; the line is cut with … anyway.</summary>
    private const int BodyChars = 200;

    /// <summary>Creates the preview of a card with a title.</summary>
    /// <param name="card">The card being titled.</param>
    /// <param name="title">The title it starts with (the card's own, or none), shown at once.</param>
    /// <exception cref="ArgumentNullException"><paramref name="card"/> is <see langword="null"/>.</exception>
    public TitlePreviewViewModel(ClipItemViewModel card, CardTitle? title)
    {
        Card = card ?? throw new ArgumentNullException(nameof(card));
        (Lines, Look) = card.WithTitle(title);

        // The first line of what the card shows: enough to recognize it.
        var text = card.CardText;
        int lineEnd = text.IndexOfAny(['\r', '\n']);
        var first = lineEnd >= 0 ? text[..lineEnd] : text;
        BodyText = first.Length > BodyChars ? first[..BodyChars] : first;
    }

    /// <summary>The card being titled; the template reads its glyph, font, thumbnail, color and title weight.</summary>
    public ClipItemViewModel Card { get; }

    /// <summary>The card's lines as they will read, each split around the title when it is in it.</summary>
    [ObservableProperty]
    public partial CardLines Lines { get; private set; }

    /// <summary>What the preview draws and where: the card's look with that title, without its marks.</summary>
    [ObservableProperty]
    public partial CardLook Look { get; private set; }

    /// <summary>The first line of the card's text (unused for a picture or a color, which show themselves).</summary>
    public string BodyText { get; }

    /// <summary>The text line's font: the card's own (monospace for text).</summary>
    public FontFamily BodyFont => Card.BodyFontFamily;

    /// <summary>
    /// Shows another title: what the dialog's text box, place and "instead of the app" say now. Unchanged lines and an
    /// unchanged look raise nothing.
    /// </summary>
    /// <param name="title">The title, or <see langword="null"/> while the text box is blank.</param>
    public void Show(CardTitle? title) => (Lines, Look) = Card.WithTitle(title);
}
