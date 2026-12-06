using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// The font a card's text is drawn in (Settings › Panel › Text font, and its <i>Font per place</i> › Cards; CLAUDE.md
/// §2.79): set for every card when the panel is made and whenever the fonts change, also while the panel shows.
/// </summary>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// The default font's chain on the cards, as they had it since 2026-11-16: Cascadia Mono, else Cascadia Code (Windows
    /// Terminal's), else Consolas. XAML falls back along it, so the cards draw in a monospace font on every Windows.
    /// </summary>
    private const string DefaultCardChain = "Cascadia Mono, Cascadia Code, Consolas";

    /// <summary>
    /// The font every card made from now on draws its text in: set by the panel when it is made and whenever the fonts
    /// change (<see cref="UseCardFont"/>, through <see cref="FlyoutViewModel.ApplyTextFonts"/>, which also tells the cards that
    /// exist already). UI thread only, like every card; shared for the reason <see cref="DefaultCardLines"/> gives.
    /// </summary>
    public static FontFamily DefaultCardFont { get; private set; } = new(DefaultCardChain);

    /// <summary>This card's font: <see cref="DefaultCardFont"/> when the card was made, then whatever <see cref="ApplyCardFont"/> sets.</summary>
    private FontFamily cardFont = DefaultCardFont;

    /// <summary>
    /// The font a color card's code is drawn in: the cards' font, as for any text the user copied. Text cards draw in it too
    /// (<see cref="BodyFontFamily"/>).
    /// </summary>
    public FontFamily CardFontFamily => cardFont;

    /// <summary>
    /// Makes <see cref="DefaultCardFont"/> the cards' font in <paramref name="fonts"/>: the default chain while the cards draw
    /// in the default font, else the picked family alone. One instance per font, shared by every card: fonts that leave the
    /// cards' font as it was return the instance the cards hold already, so <see cref="ApplyCardFont"/> raises nothing.
    /// </summary>
    /// <param name="fonts">The fonts in use (<see cref="AppController.CopiedTextFonts"/>).</param>
    /// <returns>The cards' font.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fonts"/> is <see langword="null"/>.</exception>
    public static FontFamily UseCardFont(TextFontSet fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        string source = string.Equals(fonts.Cards, fonts.DefaultFamily, StringComparison.OrdinalIgnoreCase) ? DefaultCardChain : fonts.Cards;
        if (!string.Equals(DefaultCardFont.Source, source, StringComparison.Ordinal))
        {
            DefaultCardFont = new FontFamily(source);
        }

        return DefaultCardFont;
    }

    /// <summary>
    /// Draws this card's text in a font from now on (the fonts changed): the template's text and color blocks follow at once,
    /// also while the panel shows. Nothing happens for the font the card has.
    /// </summary>
    /// <param name="font">The cards' font (<see cref="UseCardFont"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="font"/> is <see langword="null"/>.</exception>
    public void ApplyCardFont(FontFamily font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (ReferenceEquals(cardFont, font))
        {
            return;
        }

        cardFont = font;
        OnPropertyChanged(nameof(BodyFontFamily));
        OnPropertyChanged(nameof(CardFontFamily));
    }
}
