using System.Globalization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The picture that follows the pointer while cards are dragged out of the panel (CLAUDE.md §2.94): the card the drag began on, on
/// a ground of its own, with the edges of the others behind it and their number at its corner. It hangs below the pointer
/// (<see cref="CardDragPicture"/>), so that what the user aims at stays in sight.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not the row itself.</b> WinUI would show the row alone, on no ground at all: the panel's glass stays behind, so the words
/// float over whatever lies below, and nothing says that seven more cards come along.
/// </para>
/// <para>
/// <b>The drag starts from this element, and WinUI draws it.</b> A drag shows the element it was started from, and does not wait
/// for its picture: the cards leave the list at once, and the picture follows a frame or two later. Drawn by the panel first, the
/// drag had to wait for it, on a busy PC for up to a second, and cards let go in that time were lost while the panel had the
/// keyboard. So the card is not a picture of its row but the same card once more, from the list's own template.
/// </para>
/// <para>
/// <b>In the panel, and never seen in it</b>: its elements follow the panel's theme that way. They are made at the first drag and
/// take no room; a canvas asks for none, and between two drags it is not laid out at all.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
/// <param name="host">The panel's root; receives the canvas at the first drag.</param>
/// <param name="template">What draws a card in the list.</param>
internal sealed class DraggedCardsPicture(Panel host, DataTemplate template)
{
    /// <summary>How far the edge of each card behind the front one shows, in DIPs.</summary>
    private const double SheetStep = 5;

    /// <summary>How far the number stands out over the card's corner, in DIPs.</summary>
    private const double CountOverlap = 9;

    /// <summary>What holds the picture's elements in the panel; collapsed between two drags.</summary>
    private Canvas? stage;

    /// <summary>The whole picture, the element a drag starts from.</summary>
    private Grid? whole;

    /// <summary>The cards behind, the last one first, then the front one: the order they are drawn in.</summary>
    private Border[] sheets = [];

    /// <summary>Draws the front card smaller, as the layout says.</summary>
    private Viewbox? shrink;

    /// <summary>The front card's edge, in the size and the look of a row of the list.</summary>
    private Border? card;

    /// <summary>The front card.</summary>
    private ContentPresenter? content;

    /// <summary>The number of cards.</summary>
    private Border? count;

    /// <summary>The number's text.</summary>
    private TextBlock? countText;

    /// <summary>Lays the picture out for a drag.</summary>
    /// <param name="item">The card the drag began on, as the list shows it.</param>
    /// <param name="row">Its row, which says how large the card is.</param>
    /// <param name="press">The press the drag begins from.</param>
    /// <param name="cards">How many cards are dragged.</param>
    /// <returns>
    /// The element to start the drag from, and the press as that element sees it, by which WinUI holds the picture under the
    /// pointer; <see langword="null"/> when the row has no size (it left the list): there is nothing to draw then.
    /// </returns>
    public (UIElement Picture, PointerPoint Press)? Arrange(object item, FrameworkElement row, PointerPoint press, int cards)
    {
        // The card as it is seen. Its row is a little larger, by a rim that WinUI leaves unfilled: with it, a ring of the bare ground stood
        // between the picture's outline and the tint of a selected card.
        double width = row.ActualWidth - (2 * CardTintReach.RowSide);
        double height = row.ActualHeight - (2 * CardTintReach.RowEnd);
        var layout = CardDragPicture.Of(width, height, cards);
        if (layout.Sheets == 0)
        {
            return null;
        }

        Make();
        double overlap = layout.Sheets > 1 ? CountOverlap : 0;
        for (int i = 0; i < sheets.Length; i++)
        {
            // 0 for the front card, which is the last one drawn.
            int behind = sheets.Length - 1 - i;
            sheets[i].Visibility = behind < layout.Sheets ? Visibility.Visible : Visibility.Collapsed;
            sheets[i].Margin = new Thickness(behind * SheetStep, overlap + (behind * SheetStep), 0, 0);
            sheets[i].Width = layout.Width;
            sheets[i].Height = layout.Height;
        }

        content!.Content = item;
        card!.Width = width;
        card.Height = height;
        shrink!.Width = width * layout.Scale;
        shrink.Height = height * layout.Scale;
        count!.Visibility = cards > 1 ? Visibility.Visible : Visibility.Collapsed;
        countText!.Text = cards.ToString("N0", CultureInfo.CurrentCulture);

        // Over the front card's own corner, not over the edges behind it: half of it stands out, at any number of cards.
        double edges = (layout.Sheets - 1) * SheetStep;
        count.Margin = new Thickness(0, 0, Math.Max(0, edges - CountOverlap), 0);
        whole!.Width = CardDragPicture.Beside + layout.Width + Math.Max(edges, overlap);
        whole.Height = CardDragPicture.Below + layout.Height + edges;
        whole.Padding = new Thickness(CardDragPicture.Beside, CardDragPicture.Below - overlap, 0, 0);
        stage!.Visibility = Visibility.Visible;

        // WinUI draws the element as it is laid out when the drag starts, which is now, and holds it by its corner: the room above the card
        // is part of the picture.
        whole.UpdateLayout();
        return (whole, press.GetTransformedPoint(new Placed(default)));
    }

    /// <summary>The drag is over: the elements leave the layout and let go of the card.</summary>
    public void Clear()
    {
        if (stage is not null)
        {
            stage.Visibility = Visibility.Collapsed;
            content!.Content = null;
        }
    }

    /// <summary>
    /// Makes the elements once. Whole styles rather than brushes: the panel's theme need not be Windows', and only a style's
    /// theme resources follow the element they are set on (App.xaml).
    /// </summary>
    private void Make()
    {
        if (stage is not null)
        {
            return;
        }

        var styles = Application.Current.Resources;
        content = new ContentPresenter { ContentTemplate = template, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        card = new Border { Style = (Style)styles["DraggedCardFaceStyle"], Child = content };
        shrink = new Viewbox { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = card };
        sheets = [.. Enumerable.Range(0, CardDragPicture.MostSheets).Select(_ => new Border { Style = (Style)styles["DraggedCardStyle"] })];
        sheets[^1].Child = shrink;
        countText = new TextBlock { Style = (Style)styles["DraggedCardCountTextStyle"] };
        count = new Border { Style = (Style)styles["DraggedCardCountStyle"], Child = countText };

        // Solid, not a little transparent as Explorer's: WinUI blends every element by itself, and the edge of the card behind would show
        // through the front one as a thin line.
        var picture = new Grid();
        foreach (var sheet in sheets)
        {
            picture.Children.Add(sheet);
        }

        picture.Children.Add(count);

        // Invisible in the panel; its own opacity is not part of what is drawn of it. The ground, the faintest there is, keeps the room above
        // the card: WinUI cuts off what is wholly transparent around a picture, and the card would stand at the pointer's tip again.
        whole = new Grid { Opacity = 0, Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(1, 128, 128, 128)), Children = { picture } };
        stage = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { whole } };
        AutomationProperties.SetAccessibilityView(stage, AccessibilityView.Raw);
        host.Children.Add(stage);
    }

    /// <summary>
    /// Puts a press at a place of our choosing. WinUI holds a drag's picture by the place its press has in the element the drag
    /// starts from, and the press was made on the row, somewhere else in the panel.
    /// </summary>
    /// <param name="place">The place, in the picture's DIPs.</param>
    private sealed partial class Placed(Point place) : IPointerPointTransform
    {
        /// <summary>Nothing asks for the way back, and there is none: every point ends in the same place.</summary>
        public IPointerPointTransform Inverse => this;

        /// <summary>Moves a point to the place.</summary>
        /// <param name="inPoint">The point, whatever it is.</param>
        /// <param name="outPoint">The place.</param>
        /// <returns>Always <see langword="true"/>.</returns>
        public bool TryTransform(Point inPoint, out Point outPoint)
        {
            outPoint = place;
            return true;
        }

        /// <summary>Moves a contact's rectangle to the place, in its size; a mouse has none.</summary>
        /// <param name="inRect">The rectangle.</param>
        /// <param name="outRect">The rectangle at the place.</param>
        /// <returns>Always <see langword="true"/>.</returns>
        public bool TryTransformBounds(Rect inRect, out Rect outRect)
        {
            outRect = new Rect(place.X, place.Y, inRect.Width, inRect.Height);
            return true;
        }
    }
}
