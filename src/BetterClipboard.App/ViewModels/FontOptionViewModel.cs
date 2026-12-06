using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// One row of Settings › Panel › Text font's lists (CLAUDE.md §2.79): a font's name drawn in that font, with a short hint
/// after it (default, original, monospace, missing, after restart).
/// </summary>
/// <remarks>
/// Not an <see cref="ISearchableItem"/> on purpose: Settings' search would otherwise read every installed font's name as the
/// card's text, and a search for "light" or "black" would find the card through "Segoe UI Light" or "Arial Black". The
/// card's keywords say what it is about.
/// </remarks>
public sealed class FontOptionViewModel
{
    /// <summary>Creates a row.</summary>
    /// <param name="choice">What the row stands for (<see cref="TextFontList.Build"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="choice"/> is <see langword="null"/>.</exception>
    public FontOptionViewModel(TextFontChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        Choice = choice;
        Label = choice.Kind == TextFontChoiceKind.SameAsTextFont ? UiText.Translate("Same as the text font") : choice.Name;
        Hint = choice switch
        {
            { Kind: TextFontChoiceKind.Default } => UiText.Translate("default"),
            { Kind: TextFontChoiceKind.Original } => UiText.Translate("original"),
            { IsInstalled: false } => UiText.Translate("missing"),

            // Before "monospace": a font installed after the app started is drawn only once it restarts, which matters more.
            { NeedsRestart: true } => UiText.Translate("after restart"),
            { Kind: TextFontChoiceKind.Installed, IsMonospaced: true } => UiText.Translate("monospace"),
            _ => string.Empty,
        };

        // Each name in its own font, the list's preview. Not "Same as the text font" (words of the interface), a font Windows
        // lacks (it would be drawn in a substitute, as if it were there), one installed after the app started (XAML cannot
        // find it yet, so the same substitute), or a symbol font (its letters are pictures).
        Font = choice.Family is { } family && choice.IsInstalled && !choice.NeedsRestart && !choice.IsSymbol
            ? new FontFamily(family)
            : FontFamily.XamlAutoFontFamily;
    }

    /// <summary>What the row stands for: its family, kind and flags.</summary>
    public TextFontChoice Choice { get; }

    /// <summary>The row's name: the family's name in the user's language, or "Same as the text font".</summary>
    public string Label { get; }

    /// <summary>The hint after the name ("default", "original", "monospace", "missing", "after restart"), or empty.</summary>
    public string Hint { get; }

    /// <summary>Shows the hint while there is one.</summary>
    public Visibility HintVisibility => Hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The font the name is drawn in: the family itself where that shows it, else the interface's font.</summary>
    public FontFamily Font { get; }

    /// <summary>
    /// What a screen reader says for the row: its name and its hint ("Cascadia Mono (default)"), through the catalog's
    /// "{0} ({1})", so each language words the brackets its own way (full-width in Chinese, embedded in Hebrew).
    /// </summary>
    public string AccessibleName => Hint.Length > 0 ? UiText.Format($"{Label} ({Hint})") : Label;

    /// <summary>
    /// The row's accessible name: a combo box's item container has no name of its own, and UI Automation reads a data item's
    /// text from this (without it, screen readers would say the type's name).
    /// </summary>
    /// <returns><see cref="AccessibleName"/>.</returns>
    public override string ToString() => AccessibleName;
}
