using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// A <see cref="CardLayout"/> in XAML's own types: what the card template, Settings' examples and the title dialog's preview
/// bind for every element's visibility, and what the card panel places them by (CLAUDE.md §2.87). It decides nothing: what shows
/// and where is <see cref="CardLayout"/>'s, which is unit-tested.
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
    /// <summary>The looks made so far, by their layout.</summary>
    private static readonly Dictionary<CardLayout, CardLook> Made = [];

    /// <summary>Turns a layout into XAML values.</summary>
    /// <param name="layout">The layout.</param>
    private CardLook(CardLayout layout)
    {
        Layout = layout;
        var lines = layout.Lines;
        Above = VisibleWhen(lines.Above);
        AboveEdge = VisibleWhen(lines.AboveEdge);
        TitleAbove = VisibleWhen(lines.TitleAbove);
        TitleBelow = VisibleWhen(lines.TitleBelow);
        Below = VisibleWhen(lines.Below);
        BelowEdge = VisibleWhen(lines.BelowEdge);

        // There, though it may wait for the mouse: a collapsed icon would keep no room, so the card panel draws it invisible.
        TypeIcon = VisibleWhen(layout.TypeIcon.Spot != CardSpot.None);
        UnsavedEdit = VisibleWhen(layout.UnsavedEdit.Spot != CardSpot.None);
        Groups = VisibleWhen(layout.Groups.Spot != CardSpot.None);
        Pin = VisibleWhen(layout.Pin.Spot != CardSpot.None);

        Text = VisibleWhen(layout.Text);
        MoreLine = VisibleWhen(layout.MoreLine);
        TextEye = VisibleWhen(layout.TextEye);
        Picture = VisibleWhen(layout.Picture);
        PictureEye = VisibleWhen(layout.PictureEye);
        ColorRow = VisibleWhen(layout.HasColor);
        Color = VisibleWhen(layout.Color);
        ColorCode = VisibleWhen(layout.ColorCode);
    }

    /// <summary>The layout itself, by which the card panel places the elements (<see cref="Controls.CardPanel"/>).</summary>
    public CardLayout Layout { get; }

    /// <summary>The icon of what the card is.</summary>
    public Visibility TypeIcon { get; }

    /// <summary>The words from the left of the line above the content. Collapsed without any: an empty text block would still take a line's height.</summary>
    public Visibility Above { get; }

    /// <summary>The words at that line's right edge.</summary>
    public Visibility AboveEdge { get; }

    /// <summary>The title on a line of its own above the content.</summary>
    public Visibility TitleAbove { get; }

    /// <summary>The title on a line of its own below the content.</summary>
    public Visibility TitleBelow { get; }

    /// <summary>The words from the left of the line below the content.</summary>
    public Visibility Below { get; }

    /// <summary>The words at that line's right edge.</summary>
    public Visibility BelowEdge { get; }

    /// <summary>The unsaved-edit mark.</summary>
    public Visibility UnsavedEdit { get; }

    /// <summary>The group icons.</summary>
    public Visibility Groups { get; }

    /// <summary>The pin.</summary>
    public Visibility Pin { get; }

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
