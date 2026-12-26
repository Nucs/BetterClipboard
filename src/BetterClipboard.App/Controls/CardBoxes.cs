using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The boxes beside the cards while cards are selected (CLAUDE.md §2.94): one for every row the list has made, left of its card,
/// empty or filled with the card's number among the selected ones. The measures are <see cref="CardBox"/>'s; when boxes show, and the
/// room for them, are the panel's (<c>ClipboardFlyout.SelectionBoxes.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Not in the rows, although each belongs to one.</b> WinUI cuts off what a row draws outside its round corners and takes no press
/// there, and it ends the app when a row's template holds anything beside its presenter. So this is the list's header, an element
/// without a size at the top of what the list scrolls: from there the boxes move with the rows to the pixel, in the middle of a turn
/// of the wheel as well, and the list's view cuts them off at its edges like the rows (tried in a lab on 2026-12-26: 122 pictures of
/// a list scrolled hard, no box more than half a pixel off its row).
/// </para>
/// <para>
/// <b>A press beside a card is one on its row.</b> Around each box lies a room that takes the mouse, as high as the row and as wide
/// as what is left of it; <see cref="RowOf"/> says whose it is.
/// </para>
/// <para>
/// <b>Placed by transforms, never by a layout.</b> The boxes follow the rows in the event that comes after every layout
/// (<see cref="Show"/>): what asked for another one there each time would be answered by the same event again, and WinUI ends such a
/// circle with an exception. What does ask for one, asks once: a new number, another scaling, a tint that ended a pixel before its card.
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class CardBoxes : Canvas
{
    /// <summary>
    /// The boxes made so far, each for the one row it was made for: the list uses its rows again for other cards, so there are never
    /// many, and none has to change its place because another row went.
    /// </summary>
    private readonly Dictionary<SelectorItem, RowBox> made = [];

    /// <summary>How many pixels a DIP had when the boxes were measured last; 0 before the first time.</summary>
    private double measuredAt;

    /// <summary>Makes the layer, without a box. It is no part of what a screen reader reads: the rows say it in words.</summary>
    public CardBoxes() => AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);

    /// <summary>The mouse, a finger or a pen came into the room beside a row, as over the row itself.</summary>
    public event Action<SelectorItem, PointerRoutedEventArgs>? RowEntered;

    /// <summary>
    /// The mouse's button came up after a press in the room beside a row, wherever the mouse is by then. Raised before anybody else
    /// hears of the release, as a row's own click is.
    /// </summary>
    public event Action<SelectorItem, PointerRoutedEventArgs>? RowReleased;

    /// <summary>
    /// The room beside a row was tapped. A mouse's click raises it too, behind <see cref="RowReleased"/>, which has dealt with it.
    /// </summary>
    public event Action<SelectorItem, TappedRoutedEventArgs>? RowTapped;

    /// <summary>Whose room an event came from.</summary>
    /// <param name="source">The event's original source.</param>
    /// <returns>The row beside it; <see langword="null"/> for everything that is not the room of a box.</returns>
    public SelectorItem? RowOf(object? source) =>
        source is Border { Tag: SelectorItem row } room && made.TryGetValue(row, out var box) && ReferenceEquals(box.Room, room) ? row : null;

    /// <summary>
    /// Where an element of a list stands, from the upper left corner of all that the list scrolls, added up from the layout.
    /// </summary>
    /// <remarks>
    /// Not by <c>TransformToVisual</c>. That goes by way of the scroller, also between two elements the scroller moves together, and Windows
    /// moves it on a thread of its own: while the wheel turned, a row's place and the layer's were from two moments, and one box after the
    /// other stood up to 55 pixels off its card for some frames (QA of 2026-12-26: 16 times in eleven scrolls).
    /// </remarks>
    /// <param name="element">A row, or what stands in a row or in the list's header.</param>
    /// <returns>Its upper left corner in DIPs, the same however far the list is scrolled.</returns>
    public static (double X, double Y) PlaceInList(UIElement element)
    {
        double x = 0, y = 0;
        for (DependencyObject? at = element; at is UIElement part and not ItemsPresenter; at = VisualTreeHelper.GetParent(at))
        {
            var offset = part.ActualOffset;
            x += offset.X;
            y += offset.Y;
        }

        return (x, y);
    }

    /// <summary>
    /// Gives every row its box, where the row is now, and hides those of all other rows; and tells the tint of a selected card how far it is
    /// to the card's edges. Called after every layout of the list while boxes show: what stands right already is only compared.
    /// </summary>
    /// <param name="rows">The rows that show a card, each with its card and the card's number; 0 for one that is not selected.</param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
    public void Show(IEnumerable<(SelectorItem Row, ClipItemViewModel Card, int Number)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        double pixels = XamlRoot is { RasterizationScale: > 0 } root ? root.RasterizationScale : 1;
        if (measuredAt != pixels)
        {
            // WinUI rounds a size to whole pixels when it measures, and does not measure again because these have changed: the right and the
            // lower edge of every box stayed blurred until the next selection.
            measuredAt = pixels;
            foreach (var box in made.Values)
            {
                box.Box.InvalidateMeasure();
                box.Box.Child.InvalidateMeasure();
            }
        }

        var layer = PlaceInList(this);
        var spare = made.Values.ToHashSet();
        foreach (var (row, card, number) in rows)
        {
            if (!made.TryGetValue(row, out var box))
            {
                box = Make(row);
                made.Add(row, box);
            }

            spare.Remove(box);
            var at = PlaceInList(row);
            box.StandAt(at.X - layer.X + CardTintReach.RowSide - CardBox.Room, at.Y - layer.Y, row.ActualHeight, pixels);
            box.Give(card, number);
            if (number > 0 && row.ContentTemplateRoot is CardPanel panel && FillOf(row) is { } fill)
            {
                panel.TintReach = CardTintReach.Of(PlaceOf(fill), PlaceOf(panel), pixels);
            }
        }

        foreach (var box in spare)
        {
            box.Hide();
        }

        static (double X, double Y, double Width, double Height) PlaceOf(FrameworkElement part)
        {
            var (x, y) = PlaceInList(part);
            return (x, y, part.ActualWidth, part.ActualHeight);
        }
    }

    /// <summary>
    /// What WinUI fills a row with, the card as it is seen: a border that the row's presenter makes for itself (WinUI 2.3.9). Not by its
    /// place among the presenter's children, for the bar of the current row may be one too.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <returns>The border; <see langword="null"/> when there is none like it (another version): the tint keeps its usual reach then.</returns>
    private static Border? FillOf(SelectorItem row)
    {
        if (VisualTreeHelper.GetChildrenCount(row) == 0 || VisualTreeHelper.GetChild(row, 0) is not ListViewItemPresenter presenter)
        {
            return null;
        }

        int parts = VisualTreeHelper.GetChildrenCount(presenter);
        for (int i = 0; i < parts; i++)
        {
            if (VisualTreeHelper.GetChild(presenter, i) is Border border && border.ActualWidth > row.ActualWidth / 2)
            {
                return border;
            }
        }

        return null;
    }

    /// <summary>
    /// Hides all boxes and lets go of their cards; the elements stay for the next selection, but for those of rows the list has thrown
    /// away since: a row nobody shows any more would be kept alive by its box.
    /// </summary>
    public void Clear()
    {
        foreach (var (row, box) in made.ToList())
        {
            box.Hide();
            if (VisualTreeHelper.GetParent(row) is null)
            {
                made.Remove(row);
                Children.Remove(box.Room);
                Children.Remove(box.Box);
            }
        }
    }

    /// <summary>
    /// Makes the box of a row. Whole styles rather than brushes: the panel's theme need not be the app's, and only a style's theme
    /// resources follow the element they are set on (App.xaml).
    /// </summary>
    /// <param name="row">The row.</param>
    /// <returns>The box, hidden until it gets a card.</returns>
    private RowBox Make(SelectorItem row)
    {
        var styles = Application.Current.Resources;

        // One unit high, and stretched to the row's height by its transform.
        var room = new Border { Style = (Style)styles["CardBoxRoomStyle"], Width = CardBox.Room, Height = 1, Tag = row };

        // As a row does with a press on it: one that nobody has dealt with moves the panel's window, and the release comes back here
        // from wherever the hand has slipped to. A finger is not held on to: it may be about to scroll the list.
        room.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
            {
                room.CapturePointer(e.Pointer);
            }
        };
        room.PointerReleased += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
            {
                RowReleased?.Invoke(row, e);
            }
        };
        room.PointerEntered += (_, e) => RowEntered?.Invoke(row, e);
        room.Tapped += (_, e) => RowTapped?.Invoke(row, e);
        var number = new TextBlock { Style = (Style)styles["CardBoxNumberStyle"] };
        var box = new RowBox(room, new Border { Child = number }, number, (Style)styles["CardBoxStyle"], (Style)styles["CardBoxSelectedStyle"]);
        Children.Add(room);
        Children.Add(box.Box);
        return box;
    }

    /// <summary>
    /// One row's box: its elements and what they show. Nothing is set that is set already, for not every property of XAML's looks
    /// whether its value is new before it asks for a layout.
    /// </summary>
    private sealed class RowBox
    {
        /// <summary>Puts <see cref="Room"/> beside the row, as high as the row.</summary>
        private readonly CompositeTransform roomPlace = new();

        /// <summary>Puts <see cref="Box"/> into the room.</summary>
        private readonly TranslateTransform boxPlace = new();

        /// <summary>The number in the box.</summary>
        private readonly TextBlock number;

        /// <summary>The look of the box of a card that is not selected.</summary>
        private readonly Style empty;

        /// <summary>The look of a selected card's.</summary>
        private readonly Style filled;

        /// <summary>Where the row was last: the left of its room, its top and its height, and the pixels of a DIP.</summary>
        private (double Left, double Top, double Height, double Pixels) place;

        /// <summary>The number shown; 0 for an empty box, -1 before the first.</summary>
        private int shown = -1;

        /// <summary>Whether the box shows at all.</summary>
        private bool visible = true;

        /// <summary>Takes the elements over and hides them.</summary>
        /// <param name="room">What takes the mouse around the box.</param>
        /// <param name="box">The box.</param>
        /// <param name="number">The number in it.</param>
        /// <param name="empty">The look of the box of a card that is not selected.</param>
        /// <param name="filled">The look of a selected card's.</param>
        public RowBox(Border room, Border box, TextBlock number, Style empty, Style filled)
        {
            Room = room;
            Box = box;
            this.number = number;
            this.empty = empty;
            this.filled = filled;
            room.RenderTransform = roomPlace;
            box.RenderTransform = boxPlace;
            Hide();
        }

        /// <summary>What takes the mouse around the box; the box itself lets it through.</summary>
        public Border Room { get; }

        /// <summary>The box.</summary>
        public Border Box { get; }

        /// <summary>Puts the box beside its row.</summary>
        /// <param name="left">The left of the row's room.</param>
        /// <param name="top">The row's top.</param>
        /// <param name="height">The row's height.</param>
        /// <param name="pixels">
        /// How many pixels a DIP has: the box is put on whole ones, which a layout would do by itself, or its edges were blurred.
        /// </param>
        public void StandAt(double left, double top, double height, double pixels)
        {
            if (place == (left, top, height, pixels))
            {
                return;
            }

            place = (left, top, height, pixels);
            roomPlace.TranslateX = left;
            roomPlace.TranslateY = top;
            roomPlace.ScaleY = height;
            boxPlace.X = OnPixel(left + CardBox.Inset);
            boxPlace.Y = OnPixel(top + CardTintReach.RowEnd + CardBox.TopIn(height - (2 * CardTintReach.RowEnd)));

            double OnPixel(double value) => Math.Round(value * pixels) / pixels;
        }

        /// <summary>Shows the box for a card.</summary>
        /// <param name="card">The card, by which a right click on the box finds its menu.</param>
        /// <param name="its">The card's number; 0 leaves the box empty.</param>
        public void Give(ClipItemViewModel card, int its)
        {
            if (!ReferenceEquals(Room.DataContext, card))
            {
                Room.DataContext = card;
            }

            if (shown != its)
            {
                if (shown > 0 != its > 0 || shown < 0)
                {
                    Box.Style = its > 0 ? filled : empty;
                }

                shown = its;
                number.Text = its > 0 ? CardBox.Text(its) : string.Empty;
                number.FontSize = CardBox.FontSizeFor(its);
                number.Margin = new Thickness(0, 0, 0, CardBox.RoomBelow(its));
            }

            if (!visible)
            {
                visible = true;
                Room.Visibility = Box.Visibility = Visibility.Visible;
            }
        }

        /// <summary>Hides the box and lets go of the card.</summary>
        public void Hide()
        {
            if (visible)
            {
                visible = false;
                Room.Visibility = Box.Visibility = Visibility.Collapsed;
                Room.DataContext = null;
            }
        }
    }
}
