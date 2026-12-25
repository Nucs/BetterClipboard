using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// A <see cref="CardLayout"/> in XAML's own types: what the card template and Settings' sample cards bind for every element's
/// visibility and grid cell (CLAUDE.md §2.87). It decides nothing: what shows and where is <see cref="CardLayout"/>'s, which
/// is unit-tested.
/// </summary>
/// <remarks>
/// <para>
/// One immutable object per layout, shared by every card that looks alike (<see cref="For"/>): a card holds one property, so a
/// change of the parts, a pin or a draft is one notification instead of a dozen, and a card whose look did not change raises
/// nothing. A few dozen layouts exist in practice, whatever the history's size.
/// </para>
/// <para>UI thread only: the shared objects sit in a plain dictionary.</para>
/// </remarks>
public sealed class CardLook
{
    /// <summary>The gap between the first line and the content, in DIPs: the card template's row spacing before parts could be hidden.</summary>
    private const double ContentGap = 6;

    /// <summary>
    /// How far an icon beside a text or a picture stands below its top edge, in DIPs: a 12-DIP icon in the middle of the text's
    /// first line (about 16 DIPs in the cards' font).
    /// </summary>
    private const double MarkInset = 2;

    /// <summary>The looks made so far, by their layout.</summary>
    private static readonly Dictionary<CardLayout, CardLook> Made = [];

    /// <summary>Turns a layout into XAML values.</summary>
    /// <param name="layout">The layout.</param>
    private CardLook(CardLayout layout)
    {
        TypeIcon = VisibleWhen(layout.TypeIcon);
        Caption = VisibleWhen(layout.Caption);
        CaptionColumn = layout.CaptionColumn;
        CaptionColumnSpan = layout.CaptionColumnSpan;
        SecondLine = VisibleWhen(layout.SecondLine);
        UnsavedEdit = VisibleWhen(layout.UnsavedEdit);
        UnsavedEditColumn = layout.UnsavedEditColumn;
        Groups = VisibleWhen(layout.Groups);
        GroupsColumn = layout.GroupsColumn;
        Pin = VisibleWhen(layout.Pin);
        MarkRow = layout.MarkRow;

        // On the first line the icons fill its height and the badges are centered, as the template always had them. Beside the
        // content they stand at its first line, or in the middle of a color, whose sample is twice a line high.
        bool beside = layout.MarksBesideContent;
        bool besideColor = beside && (layout.Color || layout.ColorCode);
        var besideAlignment = besideColor ? VerticalAlignment.Center : VerticalAlignment.Top;
        IconAlignment = beside ? besideAlignment : VerticalAlignment.Stretch;
        BadgesAlignment = beside ? besideAlignment : VerticalAlignment.Center;
        MarkMargin = beside && !besideColor ? new Thickness(0, MarkInset, 0, 0) : default;

        ContentColumn = layout.ContentColumn;
        ContentColumnSpan = layout.ContentColumnSpan;
        ContentMargin = layout.HasWords ? new Thickness(0, ContentGap, 0, 0) : default;
        Text = VisibleWhen(layout.Text);
        MoreLine = VisibleWhen(layout.MoreLine);
        TextEye = VisibleWhen(layout.TextEye);
        Picture = VisibleWhen(layout.Picture);
        PictureEye = VisibleWhen(layout.PictureEye);
        ColorRow = VisibleWhen(layout.Color || layout.ColorCode);
        Color = VisibleWhen(layout.Color);
        ColorCode = VisibleWhen(layout.ColorCode);
    }

    /// <summary>The icon of what the card is.</summary>
    public Visibility TypeIcon { get; }

    /// <summary>The first line's words. Collapsed when none are left: an empty text block would still take a line's height.</summary>
    public Visibility Caption { get; }

    /// <summary>The first line's column.</summary>
    public int CaptionColumn { get; }

    /// <summary>The columns the first line's words take.</summary>
    public int CaptionColumnSpan { get; }

    /// <summary>The title's own line.</summary>
    public Visibility SecondLine { get; }

    /// <summary>The unsaved-edit mark.</summary>
    public Visibility UnsavedEdit { get; }

    /// <summary>The unsaved-edit mark's column.</summary>
    public int UnsavedEditColumn { get; }

    /// <summary>The group icons.</summary>
    public Visibility Groups { get; }

    /// <summary>The group icons' column.</summary>
    public int GroupsColumn { get; }

    /// <summary>The pin.</summary>
    public Visibility Pin { get; }

    /// <summary>The row of the type icon and the marks: the first line's, or the content's.</summary>
    public int MarkRow { get; }

    /// <summary>How the type icon, the unsaved-edit mark and the pin stand in their row.</summary>
    public VerticalAlignment IconAlignment { get; }

    /// <summary>How the group icons stand in their row: a text block, which would sit at the top where an icon centers itself.</summary>
    public VerticalAlignment BadgesAlignment { get; }

    /// <summary>The icons' distance from the top of the content they stand beside; none on the first line.</summary>
    public Thickness MarkMargin { get; }

    /// <summary>The content's first column.</summary>
    public int ContentColumn { get; }

    /// <summary>The columns the content takes.</summary>
    public int ContentColumnSpan { get; }

    /// <summary>The gap above the content, there only while lines of words stand over it.</summary>
    public Thickness ContentMargin { get; }

    /// <summary>The copied text.</summary>
    public Visibility Text { get; }

    /// <summary>The "⋯" line under a cut-off text.</summary>
    public Visibility MoreLine { get; }

    /// <summary>The eye on a cut-off text.</summary>
    public Visibility TextEye { get; }

    /// <summary>The picture's box.</summary>
    public Visibility Picture { get; }

    /// <summary>The eye on a picture.</summary>
    public Visibility PictureEye { get; }

    /// <summary>The row that holds a color's sample and its code: there while either shows.</summary>
    public Visibility ColorRow { get; }

    /// <summary>The color's round sample.</summary>
    public Visibility Color { get; }

    /// <summary>The color's code.</summary>
    public Visibility ColorCode { get; }

    /// <summary>The look of a layout: the one made before when there is one.</summary>
    /// <param name="layout">The layout (<see cref="CardLayout.For"/>).</param>
    /// <returns>The shared look; the same object for equal layouts, so an unchanged look raises no change.</returns>
    public static CardLook For(CardLayout layout)
    {
        if (!Made.TryGetValue(layout, out var look))
        {
            look = new CardLook(layout);
            Made.Add(layout, look);
        }

        return look;
    }

    /// <summary>A flag as a visibility.</summary>
    /// <param name="shown">Whether the element shows.</param>
    /// <returns><see cref="Visibility.Visible"/> or <see cref="Visibility.Collapsed"/>.</returns>
    private static Visibility VisibleWhen(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
