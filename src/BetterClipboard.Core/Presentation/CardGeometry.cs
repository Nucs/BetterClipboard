namespace BetterClipboard.Core.Presentation;

/// <summary>The widths of a card's icons as the app measured them, in DIPs, those included whose room is only kept; else 0.</summary>
/// <param name="TypeIcon">The type icon.</param>
/// <param name="UnsavedEdit">The unsaved-edit mark.</param>
/// <param name="Groups">The group icons, all of them together.</param>
/// <param name="Pin">The pin.</param>
public readonly record struct CardIconWidths(double TypeIcon, double UnsavedEdit, double Groups, double Pin);

/// <summary>From where to where, from left to right, each element of a card goes (<see cref="CardGeometry.Columns"/>), in DIPs.</summary>
/// <remarks>Meaningless for an element the layout does not show: the app never asks for it.</remarks>
/// <param name="AboveLeft">Where the words of the line above the content begin.</param>
/// <param name="AboveWidth">The room for them; what does not fit is cut with "…".</param>
/// <param name="AboveEdgeLeft">Where the words at that line's right edge begin.</param>
/// <param name="BelowLeft">Where the words of the line below the content begin.</param>
/// <param name="BelowWidth">The room for them.</param>
/// <param name="BelowEdgeLeft">Where the words at that line's right edge begin.</param>
/// <param name="ContentLeft">Where the content begins.</param>
/// <param name="ContentWidth">The room for it.</param>
/// <param name="TypeIconLeft">Where the type icon begins.</param>
/// <param name="UnsavedEditLeft">Where the unsaved-edit mark begins.</param>
/// <param name="GroupsLeft">Where the group icons begin.</param>
/// <param name="PinLeft">Where the pin begins.</param>
public readonly record struct CardColumns(
    double AboveLeft,
    double AboveWidth,
    double AboveEdgeLeft,
    double BelowLeft,
    double BelowWidth,
    double BelowEdgeLeft,
    double ContentLeft,
    double ContentWidth,
    double TypeIconLeft,
    double UnsavedEditLeft,
    double GroupsLeft,
    double PinLeft);

/// <summary>From where on, from top to bottom, each line of a card goes (<see cref="CardGeometry.Rows"/>), in DIPs.</summary>
/// <remarks>Meaningless for a line the layout does not show.</remarks>
/// <param name="AboveTop">The line above the content.</param>
/// <param name="TitleAboveTop">The title on a line of its own under it.</param>
/// <param name="ContentTop">The content.</param>
/// <param name="TitleBelowTop">The title on a line of its own right under the content.</param>
/// <param name="BelowTop">The line below the content.</param>
/// <param name="Height">The whole card's, without its padding.</param>
public readonly record struct CardRows(double AboveTop, double TitleAboveTop, double ContentTop, double TitleBelowTop, double BelowTop, double Height);

/// <summary>
/// Turns a card's layout into rectangles (CLAUDE.md §2.87): the arithmetic of the app's card panel, apart from it so that its
/// promises can be proven for every layout there is. Above all, what shows at rest stands at the same spot under the mouse.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two steps, as WinUI lays out:</b> a text's height depends on its width, so the widths come first
/// (<see cref="Columns"/>), then the app measures the words and the content in them, then the heights (<see cref="Rows"/>).
/// </para>
/// <para>
/// <b>The numbers are the card's of before parts could be placed</b>, whose grid had five columns with 6 DIPs between them: a
/// card as it ships is the same to the pixel. That grid kept the gap of a mark that was not there, so on a line whose words
/// start at the left a card without a pin has its group icons 6 DIPs before the edge; on the sides that came later, and beside
/// the content, the marks close up.
/// </para>
/// <para>Pure and thread-safe.</para>
/// </remarks>
public static class CardGeometry
{
    /// <summary>The gap between two elements beside each other, in DIPs.</summary>
    public const double Gap = 6;

    /// <summary>The gap between a line of words and the content, in DIPs.</summary>
    public const double LineGap = 6;

    /// <summary>The gap between two lines of words, in DIPs: a title's own line and its neighbor, or both lines of a card without content.</summary>
    public const double WordsGap = 3;

    /// <summary>
    /// The least room between the words from the left and the words at the right edge of a split line, in DIPs: enough to read
    /// them as two things once the first are cut with "…".
    /// </summary>
    public const double EdgeGap = 12;

    /// <summary>
    /// How far an icon beside a text or a picture stands below its top edge, in DIPs: a 12-DIP icon in the middle of the text's
    /// first line (about 16 DIPs in the cards' font).
    /// </summary>
    public const double MarkInset = 2;

    /// <summary>
    /// Shares a card's width out: the icons at the ends of the line they stand on, or beside the content; the words between
    /// them; the content in what is left.
    /// </summary>
    /// <param name="layout">What the card draws.</param>
    /// <param name="width">The card's width without its padding, in DIPs; not negative.</param>
    /// <param name="icons">The icons' widths.</param>
    /// <param name="aboveEdge">The width of the words at the right edge of the line above the content; 0 without any.</param>
    /// <param name="belowEdge">The width of those of the line below it.</param>
    /// <returns>Where each element goes. No width is negative: on a card too narrow for it, an element gets no room.</returns>
    public static CardColumns Columns(CardLayout layout, double width, CardIconWidths icons, double aboveEdge, double belowEdge)
    {
        var above = Line(CardSpot.AboveLine, layout.AboveSide, aboveEdge);
        var below = Line(CardSpot.BelowLine, layout.BelowSide, belowEdge);

        // Beside the content: closed up to the right edge, each one leaving its room to the content when it is not there. The
        // room of one that waits for the mouse is taken already, so the text has the same width before and after it comes.
        double right = width;
        double besidePin = Beside(layout.Pin.Spot, icons.Pin);
        double besideGroups = Beside(layout.Groups.Spot, icons.Groups);
        double besideEdit = Beside(layout.UnsavedEdit.Spot, icons.UnsavedEdit);
        double besideIcon = Beside(layout.TypeIcon.Spot, icons.TypeIcon);
        double left = layout.TypeIcon.Spot == CardSpot.LeftOfContent ? icons.TypeIcon + Gap : 0;
        return new CardColumns(
            above.Left, above.Width, above.EdgeLeft,
            below.Left, below.Width, below.EdgeLeft,
            left, Math.Max(0, right - left),
            layout.TypeIcon.Spot == CardSpot.RightOfContent ? besideIcon : 0,
            At(layout.UnsavedEdit.Spot, above.UnsavedEdit, below.UnsavedEdit, besideEdit),
            At(layout.Groups.Spot, above.Groups, below.Groups, besideGroups),
            At(layout.Pin.Spot, above.Pin, below.Pin, besidePin));

        // One line: the marks from the right edge inwards, then the words between them and the type icon.
        (double Left, double Width, double EdgeLeft, double UnsavedEdit, double Groups, double Pin) Line(CardSpot spot, LineSide side, double edge)
        {
            // The first card's grid had a gap for every mark, there or not (the type's remarks); a line that ends at the right
            // edge keeps none for a mark that is not there, or "the right edge" would lie 18 DIPs inside the card.
            bool keepsGaps = side == LineSide.Left;
            double end = width;
            double pin = Mark(layout.Pin.Spot, icons.Pin);
            double groups = Mark(layout.Groups.Spot, icons.Groups);
            double edit = Mark(layout.UnsavedEdit.Spot, icons.UnsavedEdit);
            double edgeLeft = Math.Max(0, end - edge);
            double start = layout.TypeIcon.Spot == spot ? icons.TypeIcon + Gap : 0;
            double wordsEnd = edge > 0 ? edgeLeft - EdgeGap : end;
            return (start, Math.Max(0, wordsEnd - start), edgeLeft, edit, groups, pin);

            double Mark(CardSpot stands, double markWidth)
            {
                bool here = stands == spot;
                double at = end - (here ? markWidth : 0);
                if (here || keepsGaps)
                {
                    end = at - Gap;
                }

                return at;
            }
        }

        double Beside(CardSpot stands, double iconWidth)
        {
            if (stands != CardSpot.RightOfContent)
            {
                return right;
            }

            double at = right - iconWidth;
            right = at - Gap;
            return at;
        }

        static double At(CardSpot stands, double onAbove, double onBelow, double beside) => stands switch
        {
            CardSpot.AboveLine => onAbove,
            CardSpot.BelowLine => onBelow,
            _ => beside,
        };
    }

    /// <summary>Stacks a card's lines, each given the height the app measured, with a gap only between two that are there.</summary>
    /// <param name="layout">What the card draws.</param>
    /// <param name="above">The height of the line above the content: its words', or its icons' when they are taller.</param>
    /// <param name="titleAbove">The height of the title on a line of its own under it.</param>
    /// <param name="content">The content's height.</param>
    /// <param name="titleBelow">The height of the title on a line of its own under the content.</param>
    /// <param name="below">The height of the line below the content.</param>
    /// <returns>Where each line begins, and the card's height.</returns>
    public static CardRows Rows(CardLayout layout, double above, double titleAbove, double content, double titleBelow, double below)
    {
        double height = 0;
        bool afterContent = false;

        // From top to bottom, so nothing a line below adds can move one above it.
        double aboveTop = Next(layout.Lines.HasAbove, above, isContent: false);
        double titleAboveTop = Next(layout.Lines.TitleAbove, titleAbove, isContent: false);
        double contentTop = Next(layout.HasContent, content, isContent: true);
        double titleBelowTop = Next(layout.Lines.TitleBelow, titleBelow, isContent: false);
        double belowTop = Next(layout.Lines.HasBelow, below, isContent: false);
        return new CardRows(aboveTop, titleAboveTop, contentTop, titleBelowTop, belowTop, height);

        double Next(bool shows, double lineHeight, bool isContent)
        {
            if (!shows)
            {
                return height;
            }

            if (height > 0 || afterContent)
            {
                height += isContent || afterContent ? LineGap : WordsGap;
            }

            double top = height;
            height += lineHeight;
            afterContent = isContent;
            return top;
        }
    }
}
