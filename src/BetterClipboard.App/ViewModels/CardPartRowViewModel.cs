using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// One box of Settings › Panel › What cards show (CLAUDE.md §2.87): a part of a card, ticked while cards show it.
/// </summary>
/// <remarks>
/// The user's tick is reported through the constructor's callback, which saves it; <see cref="Assign"/> changes the box without
/// reporting, since it only shows what is saved.
/// </remarks>
public sealed partial class CardPartRowViewModel : ObservableObject
{
    /// <summary>Called when the user ticks or unticks the box: the part and whether cards should show it.</summary>
    private readonly Action<CardPart, bool> shownChanged;

    /// <summary>Whether <see cref="Assign"/> is setting the box: its change is then no user's.</summary>
    private bool assigning;

    /// <summary>Creates a box, unticked until <see cref="Assign"/>.</summary>
    /// <param name="part">The part.</param>
    /// <param name="shownChanged">Called when the user ticks or unticks the box: the part and whether cards should show it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="shownChanged"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> has no label (<see cref="LabelOf"/>).</exception>
    public CardPartRowViewModel(CardPart part, Action<CardPart, bool> shownChanged)
    {
        ArgumentNullException.ThrowIfNull(shownChanged);
        Part = part;
        Label = LabelOf(part);
        this.shownChanged = shownChanged;
    }

    /// <summary>The part.</summary>
    public CardPart Part { get; }

    /// <summary>The part's name, in the interface language; also the box's name for screen readers.</summary>
    public string Label { get; }

    /// <summary>Whether cards show the part: the box's tick. The user's change is saved through the callback.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    /// <summary>
    /// A part's name in Settings. Words of their own, not the card menu's or the tabs' that read alike in English: "Pin" is a
    /// command there, and "App" the title of a Settings section, which other languages word differently.
    /// </summary>
    /// <param name="part">The part.</param>
    /// <returns>The name, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is no member Settings knows: a new one needs its name here.</exception>
    public static string LabelOf(CardPart part) => part switch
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

    /// <summary>Shows what is saved, without reporting it.</summary>
    /// <param name="shown">Whether cards show the part.</param>
    public void Assign(bool shown)
    {
        assigning = true;
        try
        {
            IsShown = shown;
        }
        finally
        {
            assigning = false;
        }
    }

    /// <summary>The user ticked or unticked the box: reports it, so Settings saves the hidden list.</summary>
    /// <param name="value">Whether cards should show the part.</param>
    partial void OnIsShownChanged(bool value)
    {
        if (!assigning)
        {
            shownChanged(Part, value);
        }
    }
}
