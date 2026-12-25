using System.Globalization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace BetterClipboard.App.Controls;

/// <summary>
/// Draws the picture that follows the pointer while cards are dragged out of the panel (CLAUDE.md §2.94): the card the drag began
/// on, on a ground of its own, with the edges of the others behind it and their number at its corner.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not WinUI's own.</b> It would be the row alone, on no ground at all: the panel's glass stays behind, so the words
/// float over whatever lies below, and nothing says that seven more cards come along.
/// </para>
/// <para>
/// <b>Drawn by WinUI, off the panel's screen.</b> The card is drawn as it stands in the list, then once more with what goes
/// around it, from elements that are part of the panel, so that they follow its theme, but are never seen in it. They are made at
/// the first drag and take no room: a canvas asks for none, and between two drags it is not laid out at all.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
/// <param name="host">The panel's root; receives the canvas at the first drag.</param>
internal sealed class DraggedCardsPicture(Panel host)
{
    /// <summary>How far the edge of each card behind the front one shows, in DIPs.</summary>
    private const double SheetStep = 5;

    /// <summary>How far the number stands out over the card's corner, in DIPs.</summary>
    private const double CountOverlap = 9;

    /// <summary>How solid the picture is: the place under it stays recognizable.</summary>
    private const double Solidity = 0.92;

    /// <summary>What holds the picture's elements in the panel; collapsed between two drags.</summary>
    private Canvas? stage;

    /// <summary>The whole picture.</summary>
    private Grid? whole;

    /// <summary>The cards behind, the last one first, then the front one: the order they are drawn in.</summary>
    private Border[] sheets = [];

    /// <summary>The card itself, drawn before.</summary>
    private Image? card;

    /// <summary>The number of cards.</summary>
    private Border? count;

    /// <summary>The number's text.</summary>
    private TextBlock? countText;

    /// <summary>Draws the picture for a drag.</summary>
    /// <param name="row">The row of the card the drag began on.</param>
    /// <param name="at">Where the pointer took it, in the row's DIPs.</param>
    /// <param name="cards">How many cards are dragged.</param>
    /// <returns>
    /// The picture and the pointer's place in it, both in pixels; <see langword="null"/> when it could not be drawn (the row left
    /// the list, WinUI refused; logged): the drag then goes on with WinUI's own.
    /// </returns>
    public async Task<(SoftwareBitmap Bitmap, Point Pointer)?> DrawAsync(FrameworkElement row, Point at, int cards)
    {
        try
        {
            var layout = CardDragPicture.Of(row.ActualWidth, row.ActualHeight, at.X, at.Y, cards);
            if (layout.Sheets == 0 || row.XamlRoot is not { } root)
            {
                return null;
            }

            var drawn = new RenderTargetBitmap();
            await drawn.RenderAsync(row);
            Arrange(layout, drawn, row.ActualWidth, row.ActualHeight, cards);
            whole!.UpdateLayout();
            var picture = new RenderTargetBitmap();
            await picture.RenderAsync(whole);
            if (picture.PixelWidth == 0 || picture.PixelHeight == 0)
            {
                return null;
            }

            var pixels = await picture.GetPixelsAsync();
            var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                pixels, BitmapPixelFormat.Bgra8, picture.PixelWidth, picture.PixelHeight, BitmapAlphaMode.Premultiplied);

            // WinUI drew at the monitor's scale, and the drag shows the bitmap pixel by pixel.
            double overlap = layout.Sheets > 1 ? CountOverlap : 0;
            return (bitmap, new Point(layout.PointerX * root.RasterizationScale, (layout.PointerY + overlap) * root.RasterizationScale));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"The picture of a drag could not be drawn ({ex.GetType().Name} 0x{ex.HResult:X8}); WinUI's own is shown.");
            return null;
        }
        finally
        {
            if (stage is not null)
            {
                // Two pictures of the card's size are of no use after this.
                stage.Visibility = Visibility.Collapsed;
                card!.Source = null;
            }
        }
    }

    /// <summary>Gives the elements their places and sizes for one drag, making them at the first.</summary>
    /// <param name="layout">The layout.</param>
    /// <param name="drawn">The card as it stands in the list.</param>
    /// <param name="cardWidth">The card's width in the list.</param>
    /// <param name="cardHeight">The card's height in the list.</param>
    /// <param name="cards">How many cards are dragged.</param>
    private void Arrange(CardDragPicture layout, ImageSource drawn, double cardWidth, double cardHeight, int cards)
    {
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

        card!.Source = drawn;
        card.Width = cardWidth * layout.Scale;
        card.Height = cardHeight * layout.Scale;
        count!.Visibility = cards > 1 ? Visibility.Visible : Visibility.Collapsed;
        countText!.Text = cards.ToString("N0", CultureInfo.CurrentCulture);

        // Over the front card's own corner, not over the edges behind it: half of it stands out, at any number of cards.
        double edges = (layout.Sheets - 1) * SheetStep;
        count.Margin = new Thickness(0, 0, Math.Max(0, edges - CountOverlap), 0);
        whole!.Width = layout.Width + Math.Max(edges, overlap);
        whole.Height = overlap + layout.Height + edges;
        stage!.Visibility = Visibility.Visible;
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
        card = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        sheets = [.. Enumerable.Range(0, CardDragPicture.MostSheets).Select(_ => new Border { Style = (Style)styles["DraggedCardStyle"] })];
        sheets[^1].Child = card;
        countText = new TextBlock { Style = (Style)styles["DraggedCardCountTextStyle"] };
        count = new Border { Style = (Style)styles["DraggedCardCountStyle"], Child = countText };

        var picture = new Grid { Opacity = Solidity };
        foreach (var sheet in sheets)
        {
            picture.Children.Add(sheet);
        }

        picture.Children.Add(count);

        // Invisible in the panel; its own opacity is not part of what is drawn of it.
        whole = new Grid { Opacity = 0, Children = { picture } };
        stage = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed, Children = { whole } };
        AutomationProperties.SetAccessibilityView(stage, AccessibilityView.Raw);
        host.Children.Add(stage);
    }
}
