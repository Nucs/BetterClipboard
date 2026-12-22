using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>What a card has to show right now, before the user's choice of parts is applied (<see cref="CardLayout.For"/>).</summary>
/// <param name="Kind">The entry's kind: it decides which content the card can show.</param>
/// <param name="HasCaption">
/// Whether the first line has any words left, a title in it included (<see cref="CardCaption.Compose(CardTitle?,
/// IReadOnlyList{CaptionPiece}, CardPartSet)"/> already left the hidden ones out).
/// </param>
/// <param name="HasSecondLine">Whether a title stands on a line of its own under the first one.</param>
/// <param name="HasDraft">Whether an edit of the card was left unsaved.</param>
/// <param name="HasGroups">Whether the card is in a group whose icon is known.</param>
/// <param name="IsPinned">Whether the card is pinned.</param>
/// <param name="IsCutOff">Whether the card shows less than its whole text: only then does it have a dotted line and an eye.</param>
public readonly record struct CardFacts(ClipKind Kind, bool HasCaption, bool HasSecondLine, bool HasDraft, bool HasGroups, bool IsPinned, bool IsCutOff);

/// <summary>
/// What a card draws and where (CLAUDE.md §2.87): each element of the card template shown or not, and the grid cells of the ones
/// that move when the first line has no words. Worked out from the card's facts and the parts the user hides
/// (<see cref="For"/>); the app only turns it into XAML values.
/// </summary>
/// <remarks>
/// <para>
/// <b>A card is never blank.</b> Any combination of parts can be hidden, but a card with no words in its first lines and no
/// content would be an empty box nobody could choose from: such a card shows its content after all. The type icon and the marks
/// do not count as something to know a card by, so a pinned card is never just a pin.
/// </para>
/// <para>
/// <b>No line for icons alone</b> (the owner's choice of 2026-12-22, "Beside the content", from the panel drawn both ways): when
/// the first line has no words left, the type icon moves to the left of the content and the marks to its right, and the line is
/// gone, so one-line cards stay one line high. The marks close up to the right edge there, each hidden one leaving its cell to
/// the content.
/// </para>
/// <para>
/// <b>With every part shown nothing moves:</b> the values are the cells the template had before parts could be hidden (icon,
/// words, unsaved edit, groups, pin in columns 0 to 4 of the first row; the content under them across all five).
/// </para>
/// </remarks>
public readonly record struct CardLayout
{
    /// <summary>The grid row of the first line.</summary>
    public const int FirstLineRow = 0;

    /// <summary>The grid row of the content (row 1 is the title's own line).</summary>
    public const int ContentRow = 2;

    /// <summary>The last of the grid's columns (0 the type icon, 1 the words, 2 to 4 the marks).</summary>
    private const int LastColumn = 4;

    /// <summary>The type icon shows.</summary>
    public bool TypeIcon { get; private init; }

    /// <summary>The first line's words show: some are left after the user's choice of parts.</summary>
    public bool Caption { get; private init; }

    /// <summary>The title's own line shows.</summary>
    public bool SecondLine { get; private init; }

    /// <summary>The unsaved-edit mark shows.</summary>
    public bool UnsavedEdit { get; private init; }

    /// <summary>The group icons show.</summary>
    public bool Groups { get; private init; }

    /// <summary>The pin shows.</summary>
    public bool Pin { get; private init; }

    /// <summary>The text shows.</summary>
    public bool Text { get; private init; }

    /// <summary>The "⋯" line under the text shows.</summary>
    public bool MoreLine { get; private init; }

    /// <summary>The eye on the text shows.</summary>
    public bool TextEye { get; private init; }

    /// <summary>The picture shows.</summary>
    public bool Picture { get; private init; }

    /// <summary>The eye on the picture shows.</summary>
    public bool PictureEye { get; private init; }

    /// <summary>The color's round sample shows.</summary>
    public bool Color { get; private init; }

    /// <summary>The color's code shows.</summary>
    public bool ColorCode { get; private init; }

    /// <summary>Whether the card shows any of what was copied.</summary>
    public bool HasContent => Text || Picture || Color || ColorCode;

    /// <summary>Whether the first lines hold any words: the ones about the copy, or the user's title.</summary>
    public bool HasWords => Caption || SecondLine;

    /// <summary>
    /// Whether the type icon and the marks stand beside the content because the first line has no words. Never while the card
    /// shows no content: such a card always has words.
    /// </summary>
    public bool MarksBesideContent => !HasWords;

    /// <summary>The grid row of the type icon and the marks: the first line's, or the content's.</summary>
    public int MarkRow => MarksBesideContent ? ContentRow : FirstLineRow;

    /// <summary>
    /// The first line's column: after the type icon, or in its place when that is hidden, so the words start where the content
    /// under them does. An empty icon column would still leave its spacing.
    /// </summary>
    public int CaptionColumn => TypeIcon ? 1 : 0;

    /// <summary>How many columns the first line's words take: the icon's too when that is hidden.</summary>
    public int CaptionColumnSpan => 2 - CaptionColumn;

    /// <summary>The unsaved-edit mark's column: left of the group icons and the pin.</summary>
    public int UnsavedEditColumn => MarksBesideContent ? LastColumn - Count(Groups) - Count(Pin) : LastColumn - 2;

    /// <summary>The group icons' column: left of the pin.</summary>
    public int GroupsColumn => MarksBesideContent ? LastColumn - Count(Pin) : LastColumn - 1;

    /// <summary>The pin's column: always the last, so pins line up from card to card.</summary>
    public int PinColumn => LastColumn;

    /// <summary>The content's first column: past the type icon when that stands beside it.</summary>
    public int ContentColumn => MarksBesideContent && TypeIcon ? 1 : 0;

    /// <summary>How many columns the content takes: all that no icon beside it needs.</summary>
    public int ContentColumnSpan => LastColumn + 1 - ContentColumn - (MarksBesideContent ? Count(UnsavedEdit) + Count(Groups) + Count(Pin) : 0);

    /// <summary>
    /// Works out what a card draws (see the type's remarks).
    /// </summary>
    /// <param name="facts">What the card has to show.</param>
    /// <param name="parts">The parts the user shows.</param>
    /// <returns>The layout: always with words or content.</returns>
    public static CardLayout For(CardFacts facts, CardPartSet parts)
    {
        bool isPicture = facts.Kind == ClipKind.Image;
        bool isColor = facts.Kind == ClipKind.Color;
        bool isText = !isPicture && !isColor;

        bool text = isText && parts.Shows(CardPart.Text);
        bool picture = isPicture && parts.Shows(CardPart.Picture);
        bool color = isColor && parts.Shows(CardPart.Color);
        bool code = isColor && parts.Shows(CardPart.ColorCode);
        if (!text && !picture && !color && !code && !facts.HasCaption && !facts.HasSecondLine)
        {
            // Nothing left to know the card by: its content shows, whole (a color with its code), whatever is hidden.
            (text, picture, color, code) = (isText, isPicture, isColor, isColor);
        }

        return new CardLayout
        {
            TypeIcon = parts.Shows(CardPart.TypeIcon),
            Caption = facts.HasCaption,
            SecondLine = facts.HasSecondLine,
            UnsavedEdit = facts.HasDraft && parts.Shows(CardPart.UnsavedEdit),
            Groups = facts.HasGroups && parts.Shows(CardPart.Groups),
            Pin = facts.IsPinned && parts.Shows(CardPart.Pin),
            Text = text,

            // Both belong to a text on the card: with the text hidden there is nothing they would continue.
            MoreLine = text && facts.IsCutOff && parts.Shows(CardPart.MoreLine),
            TextEye = text && facts.IsCutOff && parts.Shows(CardPart.TextEye),
            Picture = picture,
            PictureEye = picture && parts.Shows(CardPart.PictureEye),
            Color = color,
            ColorCode = code,
        };
    }

    /// <summary>One column for an icon that shows, none for a hidden one.</summary>
    /// <param name="shown">Whether it shows.</param>
    /// <returns>1 or 0.</returns>
    private static int Count(bool shown) => shown ? 1 : 0;
}
