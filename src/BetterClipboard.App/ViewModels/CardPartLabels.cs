using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.App.ViewModels;

/// <summary>What Settings › Panel › What cards show calls the parts of a card, their groups and their places (CLAUDE.md §2.87).</summary>
public static class CardPartLabels
{
    /// <summary>
    /// A part's name in Settings. Words of their own, not the card menu's or the tabs' that read alike in English: "Pin" is a
    /// command there, and "App" the title of a Settings section, which other languages word differently.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <returns>The name, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is no member Settings knows: a new one needs its name here.</exception>
    public static string Of(CardPart part) => part switch
    {
        CardPart.TypeIcon => UiText.Translate("Type icon"),
        CardPart.App => UiText.Translate("App it came from"),
        CardPart.Document => UiText.Translate("Document or project"),
        CardPart.Time => UiText.Translate("Time"),
        CardPart.Edited => UiText.Translate("Edited mark"),
        CardPart.Details => UiText.Translate("Details"),
        CardPart.Title => UiText.Translate("Title"),
        CardPart.UnsavedEdit => UiText.Translate("Unsaved edit"),
        CardPart.Groups => UiText.Translate("Group icons"),
        CardPart.Pin => UiText.Translate("Pin icon"),
        CardPart.Text => UiText.Translate("Text"),
        CardPart.MoreLine => UiText.Translate("Dotted line (⋯)"),
        CardPart.TextEye => UiText.Translate("Eye on a longer text"),
        CardPart.Picture => UiText.Translate("Picture"),
        CardPart.PictureEye => UiText.Translate("Eye on a picture"),
        CardPart.Color => UiText.Translate("Color"),
        CardPart.ColorCode => UiText.Translate("Color code"),
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "No label for it."),
    };

    /// <summary>A group's name in Settings: the bold row of its table.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The name, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="group"/> is no member Settings knows.</exception>
    public static string Of(CardPartGroup group) => group switch
    {
        CardPartGroup.Copy => UiText.Translate("About the copy"),
        CardPartGroup.Added => UiText.Translate("What you added"),
        CardPartGroup.Content => UiText.Translate("Content"),
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "No label for it."),
    };

    /// <summary>The heading of a place's column.</summary>
    /// <param name="place">The place.</param>
    /// <param name="ofContent">Whether over the content's table, whose parts are visible rather than above themselves.</param>
    /// <returns>The heading, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="place"/> is no member Settings knows.</exception>
    public static string Of(CardPlace place, bool ofContent) => place switch
    {
        CardPlace.Above => ofContent ? UiText.Translate("Visible") : UiText.Translate("Above"),
        CardPlace.Below => UiText.Translate("Below"),
        CardPlace.OnHover => UiText.Translate("On hover"),
        CardPlace.Hidden => UiText.Translate("Hidden"),
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, "No heading for it."),
    };
}
