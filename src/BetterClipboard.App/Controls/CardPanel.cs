using System.Globalization;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BetterClipboard.App.Controls;

/// <summary>What a child of a <see cref="CardPanel"/> is on the card: the panel places it by that, not by its order.</summary>
public enum CardRole
{
    /// <summary>Not said: the child gets no room. A template that forgets a role fails <c>CardLayoutTests</c>.</summary>
    None,

    /// <summary>The icon of what the card is.</summary>
    TypeIcon,

    /// <summary>The words from the left of the line above the content.</summary>
    Above,

    /// <summary>The words at that line's right edge.</summary>
    AboveEdge,

    /// <summary>The unsaved-edit mark.</summary>
    UnsavedEdit,

    /// <summary>The group icons.</summary>
    Groups,

    /// <summary>The pin.</summary>
    Pin,

    /// <summary>The title on a line of its own under the line above the content.</summary>
    TitleAbove,

    /// <summary>What was copied: a text, a picture or a color, each a child of its own of which one shows.</summary>
    Content,

    /// <summary>The title on a line of its own right under the content.</summary>
    TitleBelow,

    /// <summary>The words from the left of the line below the content.</summary>
    Below,

    /// <summary>The words at that line's right edge.</summary>
    BelowEdge,
}

/// <summary>
/// Lays a card out as its look says (CLAUDE.md §2.87): every element of the card is there once, whatever line it stands on, and
/// this panel puts it there. The panel's cards, Settings' examples and the title dialog's preview all use it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not a grid.</b> A part that can stand above the content, below it or beside it would need a cell in each place, and so
/// the element three times over; a grid's columns are also shared by all rows, so the marks of one line would take room from
/// the other. The arithmetic is <see cref="CardGeometry"/>'s, which the tests prove for every arrangement; here is only the
/// measuring. As cards ship, every element stands where the grid of before put it.
/// </para>
/// <para>
/// <b>What waits for the mouse</b> is laid out and invisible (<see cref="CardIcon.Waits"/>): its room is kept, so nothing moves
/// when it comes.
/// </para>
/// <para>
/// <b>Each child is asked once per pass.</b> Every read of a XAML element crosses into native code, and a summon may lay out
/// twenty cards: the children's roles are read once in the panel's life, their sizes once per measure.
/// </para>
/// <para>
/// <b>The mark of a selected card</b> (<see cref="Number"/>, CLAUDE.md §2.94) is no element of the template, since most cards
/// never have one: the panel makes it with the first number it is given. It stands on the card's edge, outside the panel, and
/// counts in no size, so nothing on a card moves when the card is selected, whatever Settings lets the card show.
/// </para>
/// <para>UI thread only, like every XAML element.</para>
/// </remarks>
public sealed partial class CardPanel : Panel
{
    /// <summary>The width taken where a parent asks how wide the card would like to be, in DIPs: a card of the panel at its default size.</summary>
    private const double UnlimitedWidth = 350;

    /// <summary>
    /// How far the mark of a selected card reaches past the panel on every side, in DIPs. The panel is inset in its row by the
    /// row's padding and border (<c>ClipItemContainerStyle</c> in App.xaml: 13 and 11); WinUI's row fills itself 4 and 2 short of
    /// its own edge, and the mark's frame lies outside that fill with its thickness, 2: so 13 - 4 + 2 and 11 - 2 + 2
    /// (<c>CardSelectionSourceTests</c> does the sum). At the sides it leaves one more free, or the bar that marks the current
    /// row at its left would melt into the frame; above and below the first row has no more room in the list.
    /// </summary>
    private static readonly Thickness CardEdge = new(12, 11, 12, 11);

    /// <summary>Identifies the attached property <c>Role</c>.</summary>
    public static readonly DependencyProperty RoleProperty = DependencyProperty.RegisterAttached(
        "Role", typeof(CardRole), typeof(CardPanel), new PropertyMetadata(CardRole.None, OnRoleChanged));

    /// <summary>Identifies <see cref="Look"/>.</summary>
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(
        nameof(Look), typeof(CardLook), typeof(CardPanel), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies <see cref="Number"/>.</summary>
    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(
        nameof(Number), typeof(int), typeof(CardPanel), new PropertyMetadata(0, OnNumberChanged));

    /// <summary>The children with their roles, read once (<see cref="Parts"/>).</summary>
    private readonly List<(UIElement Child, CardRole Role)> parts = [];

    /// <summary>
    /// What each role measured in the last measure, by the role's number; for the content the child that shows. Still true in the
    /// arrange that follows: WinUI measures the panel again whenever a child's wish changes.
    /// </summary>
    private readonly Size[] sizes = new Size[Enum.GetValues<CardRole>().Length];

    /// <summary>
    /// The frame and the tint of a selected card, the panel's first child so that they lie under everything on the card;
    /// <see langword="null"/> until the card is selected for the first time, and then kept, collapsed, for the next time.
    /// </summary>
    private Border? selectedFrame;

    /// <summary>The number in the corner of a selected card, the panel's last child: made and kept with <see cref="selectedFrame"/>.</summary>
    private Border? selectedNumber;

    /// <summary>
    /// What the card draws and where. A new one lays the card out again; the elements' visibility is bound to the same object by
    /// the template, so both change in one frame. <see langword="null"/> lays nothing out.
    /// </summary>
    public CardLook? Look
    {
        get => GetValue(LookProperty) as CardLook;
        set => SetValue(LookProperty, value);
    }

    /// <summary>
    /// The card's number among the selected cards, drawn in its corner with a frame round the card; 0, the usual case, draws
    /// neither and makes neither.
    /// </summary>
    public int Number
    {
        get => (int)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    /// <summary>What an element is on its card.</summary>
    /// <param name="element">A child of a card panel.</param>
    /// <returns>Its role; <see cref="CardRole.None"/> when none was given.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public static CardRole GetRole(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(RoleProperty) is CardRole role ? role : CardRole.None;
    }

    /// <summary>Says what an element is on its card.</summary>
    /// <param name="element">A child of a card panel.</param>
    /// <param name="value">Its role; one each, but for <see cref="CardRole.Content"/>, of whose children one shows at a time.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public static void SetRole(DependencyObject element, CardRole value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(RoleProperty, value);
    }

    /// <summary>
    /// Measures the icons and the words at the lines' edges as wide as they like, then the words and the content in the room
    /// those leave them, since a text's height depends on its width.
    /// </summary>
    /// <param name="availableSize">The room the parent offers; the card takes all of its width.</param>
    /// <returns>That width, and the height of the card's lines with the gaps between them.</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        var layout = Look?.Layout ?? default;
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : UnlimitedWidth;
        Array.Clear(sizes);
        foreach (var (child, role) in Parts())
        {
            if (role is CardRole.TypeIcon or CardRole.UnsavedEdit or CardRole.Groups or CardRole.Pin or CardRole.AboveEdge or CardRole.BelowEdge)
            {
                Measure(child, role, double.PositiveInfinity);
            }
        }

        var columns = Columns(layout, width);
        foreach (var (child, role) in Parts())
        {
            switch (role)
            {
                case CardRole.Above:
                    Measure(child, role, columns.AboveWidth);
                    break;
                case CardRole.Below:
                    Measure(child, role, columns.BelowWidth);
                    break;
                case CardRole.TitleAbove or CardRole.TitleBelow:
                    Measure(child, role, width);
                    break;
                case CardRole.Content:
                    Measure(child, role, columns.ContentWidth);
                    break;
                case CardRole.None:
                    Measure(child, role, 0);
                    break;
            }
        }

        // The mark is measured, as WinUI wants of every child, and takes no part in the card's size.
        double height = Rows(layout).Height;
        selectedFrame?.Measure(new Size(width + CardEdge.Left + CardEdge.Right, height + CardEdge.Top + CardEdge.Bottom));
        selectedNumber?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(width, height);
    }

    /// <summary>Puts every element where the look and the measured sizes say.</summary>
    /// <param name="finalSize">The size the parent gives.</param>
    /// <returns><paramref name="finalSize"/>: the card takes what it was given.</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = Look?.Layout ?? default;
        var columns = Columns(layout, finalSize.Width);
        var rows = Rows(layout);
        double above = LineHeight(layout, CardSpot.AboveLine), below = LineHeight(layout, CardSpot.BelowLine), content = ContentHeight(layout);
        foreach (var (child, role) in Parts())
        {
            var size = sizes[(int)role];
            child.Arrange(role switch
            {
                CardRole.TypeIcon => IconSlot(layout.TypeIcon.Spot, columns.TypeIconLeft, size),
                CardRole.UnsavedEdit => IconSlot(layout.UnsavedEdit.Spot, columns.UnsavedEditLeft, size),
                CardRole.Groups => IconSlot(layout.Groups.Spot, columns.GroupsLeft, size),
                CardRole.Pin => IconSlot(layout.Pin.Spot, columns.PinLeft, size),
                CardRole.Above => WordsSlot(layout.AboveSide, columns.AboveLeft, columns.AboveWidth, rows.AboveTop, above, size),
                CardRole.AboveEdge => new Rect(columns.AboveEdgeLeft, rows.AboveTop, size.Width, above),
                CardRole.TitleAbove => new Rect(0, rows.TitleAboveTop, finalSize.Width, size.Height),
                CardRole.Content => new Rect(columns.ContentLeft, rows.ContentTop, columns.ContentWidth, size.Height),
                CardRole.TitleBelow => new Rect(0, rows.TitleBelowTop, finalSize.Width, size.Height),
                CardRole.Below => WordsSlot(layout.BelowSide, columns.BelowLeft, columns.BelowWidth, rows.BelowTop, below, size),
                CardRole.BelowEdge => new Rect(columns.BelowEdgeLeft, rows.BelowTop, size.Width, below),
                _ => default,
            });
        }

        // The mark goes round the whole card, which reaches past the panel on every side: the row does not cut it off.
        selectedFrame?.Arrange(new Rect(
            -CardEdge.Left, -CardEdge.Top, finalSize.Width + CardEdge.Left + CardEdge.Right, finalSize.Height + CardEdge.Top + CardEdge.Bottom));
        if (selectedNumber is { } number)
        {
            number.Arrange(new Rect(-CardEdge.Left, -CardEdge.Top, number.DesiredSize.Width, number.DesiredSize.Height));
        }

        return finalSize;

        // On a line an icon gets the line's height and centers itself in it, as it did in its grid row. Beside the content it
        // stands at the content's first line, or in the middle of a color, whose sample is twice a line high.
        Rect IconSlot(CardSpot spot, double left, Size size) => spot switch
        {
            CardSpot.None => default,
            CardSpot.AboveLine => new Rect(left, rows.AboveTop, size.Width, above),
            CardSpot.BelowLine => new Rect(left, rows.BelowTop, size.Width, below),
            _ when layout.HasColor => new Rect(left, rows.ContentTop, size.Width, content),
            _ => new Rect(left, rows.ContentTop + CardGeometry.MarkInset, size.Width, size.Height),
        };

        // Against the right edge the words get no more than their own width, at the end of their room.
        static Rect WordsSlot(LineSide side, double left, double room, double top, double height, Size size)
        {
            double width = side == LineSide.Right ? Math.Min(size.Width, room) : room;
            return new Rect(left + room - width, top, width, height);
        }
    }

    /// <summary>
    /// The template's children with their roles: read at the first pass and kept, since a template's children stay the same. Read
    /// again when their number changed or a role came later (<see cref="OnRoleChanged"/>). The mark of a selected card, which the
    /// panel added itself, is none of them: it has no role and gets its place by itself.
    /// </summary>
    /// <returns>The children, in the template's order.</returns>
    private List<(UIElement Child, CardRole Role)> Parts()
    {
        // The frame stands before the template's children and the number after them.
        int mark = selectedFrame is null ? 0 : 1;
        if (parts.Count != Children.Count - (2 * mark))
        {
            parts.Clear();
            for (int i = mark; i < Children.Count - mark; i++)
            {
                var child = Children[i];
                parts.Add((child, GetRole(child)));
            }
        }

        return parts;
    }

    /// <summary>Measures a child and notes what it needs.</summary>
    /// <param name="child">The child.</param>
    /// <param name="role">Its role.</param>
    /// <param name="width">The width it may take; its height is its own.</param>
    private void Measure(UIElement child, CardRole role, double width)
    {
        child.Measure(new Size(width, double.PositiveInfinity));

        // Of the content's children one shows, and the collapsed ones measure nothing.
        var size = child.DesiredSize;
        ref var known = ref sizes[(int)role];
        known = new Size(Math.Max(known.Width, size.Width), Math.Max(known.Height, size.Height));
    }

    /// <summary>Where everything goes from left to right, by the sizes measured last.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <param name="width">The card's width.</param>
    /// <returns>The columns.</returns>
    private CardColumns Columns(CardLayout layout, double width) => CardGeometry.Columns(
        layout,
        width,
        new CardIconWidths(sizes[(int)CardRole.TypeIcon].Width, sizes[(int)CardRole.UnsavedEdit].Width, sizes[(int)CardRole.Groups].Width, sizes[(int)CardRole.Pin].Width),
        sizes[(int)CardRole.AboveEdge].Width,
        sizes[(int)CardRole.BelowEdge].Width);

    /// <summary>Where everything goes from top to bottom, by the sizes measured last.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <returns>The rows.</returns>
    private CardRows Rows(CardLayout layout) => CardGeometry.Rows(
        layout,
        LineHeight(layout, CardSpot.AboveLine),
        sizes[(int)CardRole.TitleAbove].Height,
        ContentHeight(layout),
        sizes[(int)CardRole.TitleBelow].Height,
        LineHeight(layout, CardSpot.BelowLine));

    /// <summary>The height of one of the two lines: its words', or its icons' when they are taller.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <param name="line"><see cref="CardSpot.AboveLine"/> or <see cref="CardSpot.BelowLine"/>.</param>
    /// <returns>The height, in DIPs.</returns>
    private double LineHeight(CardLayout layout, CardSpot line)
    {
        bool above = line == CardSpot.AboveLine;
        double words = Math.Max(sizes[(int)(above ? CardRole.Above : CardRole.Below)].Height, sizes[(int)(above ? CardRole.AboveEdge : CardRole.BelowEdge)].Height);
        return Math.Max(words, TallestIcon(layout, line, line));
    }

    /// <summary>The content's height: at least that of the icons beside it.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <returns>The height, in DIPs.</returns>
    private double ContentHeight(CardLayout layout)
    {
        double icons = TallestIcon(layout, CardSpot.LeftOfContent, CardSpot.RightOfContent);
        return Math.Max(sizes[(int)CardRole.Content].Height, icons > 0 && !layout.HasColor ? icons + CardGeometry.MarkInset : icons);
    }

    /// <summary>The height of the tallest icon that stands at one of two spots.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <param name="one">One spot.</param>
    /// <param name="other">The other, or the same again.</param>
    /// <returns>The height; 0 when no icon stands there.</returns>
    private double TallestIcon(CardLayout layout, CardSpot one, CardSpot other)
    {
        return Math.Max(
            Math.Max(Height(layout.TypeIcon, CardRole.TypeIcon), Height(layout.UnsavedEdit, CardRole.UnsavedEdit)),
            Math.Max(Height(layout.Groups, CardRole.Groups), Height(layout.Pin, CardRole.Pin)));

        double Height(CardIcon icon, CardRole role) => icon.Spot == one || icon.Spot == other ? sizes[(int)role].Height : 0;
    }

    /// <summary>The look changed: the icons that wait turn invisible, the others visible, and the card is laid out again.</summary>
    /// <param name="d">The panel.</param>
    /// <param name="e">The change.</param>
    private static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (CardPanel)d;
        panel.ShowIcons();
        panel.InvalidateMeasure();
    }

    /// <summary>The card was selected or let go, or its place among the selected cards changed.</summary>
    /// <param name="d">The panel.</param>
    /// <param name="e">The change.</param>
    private static void OnNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((CardPanel)d).ShowNumber();

    /// <summary>
    /// Draws the mark of a selected card with its number, or takes it off the card. The first number a panel gets makes the mark;
    /// rows are reused for other cards as the list scrolls, so it is kept from then on and only hidden.
    /// </summary>
    private void ShowNumber()
    {
        int number = Number;
        if (number <= 0)
        {
            if (selectedFrame is not null && selectedNumber is not null)
            {
                selectedFrame.Visibility = selectedNumber.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (selectedFrame is null || selectedNumber is null)
        {
            // Whole styles rather than brushes: the panel's theme need not be the app's, and only a style's theme resources
            // follow the element they are set on (App.xaml).
            var styles = Application.Current.Resources;
            var frame = new Border { Style = (Style)styles["SelectedCardFrameStyle"] };
            var badge = new Border
            {
                Style = (Style)styles["SelectedCardNumberStyle"],
                Child = new TextBlock { Style = (Style)styles["SelectedCardNumberTextStyle"] },
            };
            Children.Insert(0, frame);
            Children.Add(badge);
            selectedFrame = frame;
            selectedNumber = badge;
        }

        if (selectedNumber.Child is TextBlock text)
        {
            // Plain digits: a separator for thousands would only widen the corner.
            text.Text = number.ToString(CultureInfo.InvariantCulture);
        }

        selectedFrame.Visibility = selectedNumber.Visibility = Visibility.Visible;
    }

    /// <summary>A child learned its role after the panel had looked: the panel looks again.</summary>
    /// <param name="d">The child.</param>
    /// <param name="e">The change.</param>
    private static void OnRoleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement { Parent: CardPanel { parts.Count: > 0 } panel })
        {
            panel.parts.Clear();
            panel.ShowIcons();
            panel.InvalidateMeasure();
        }
    }

    /// <summary>Draws the icons that are there, and hides in their place those that wait for the user to come to the card.</summary>
    private void ShowIcons()
    {
        if (Look?.Layout is not { } layout)
        {
            return;
        }

        foreach (var (child, role) in Parts())
        {
            CardIcon? icon = role switch
            {
                CardRole.TypeIcon => layout.TypeIcon,
                CardRole.UnsavedEdit => layout.UnsavedEdit,
                CardRole.Groups => layout.Groups,
                CardRole.Pin => layout.Pin,
                _ => null,
            };
            if (icon is { } known)
            {
                child.Opacity = known.Waits ? 0 : 1;
            }
        }
    }
}
