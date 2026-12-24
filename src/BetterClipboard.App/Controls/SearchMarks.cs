using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Controls;

/// <summary>Where Settings' search found its words in a row's text, and the colors that mark them there.</summary>
/// <param name="Spans">The stretches, as offsets into the text (<see cref="SettingsSearch.Mark(SettingsSearchMatch, string)"/>).</param>
/// <param name="Brush">The background: a translucent accent, legible under the text in both themes.</param>
/// <param name="Ink">
/// The marked letters' own color. A row's text changes its color under the pointer and with the place in view, and letters that
/// were marked before keep the color they were given: the strongest one suits both, a color taken from the text would not.
/// </param>
public sealed record SearchHighlight(IReadOnlyList<TextSpan> Spans, Brush Brush, Brush Ink);

/// <summary>
/// Marks what Settings' search found in the texts of the page and of its side menu (the owner, 2026-12-24: "we highlight matches
/// in settings page everywhere"): the stretches get a colored background; on the page the text keeps its own color, in the menu
/// they stand out in the strongest one (<see cref="SearchHighlight"/>).
/// </summary>
/// <remarks>
/// <para>
/// A card's title and description keep their own way (<see cref="SettingsCard.ApplySearchHighlights"/>), which also survives a new
/// template. Everything else on a card is found where it is drawn (<see cref="TextsOf"/>): a button's text, a closed list's
/// choice, a status line, a row, whatever a card will hold one day.
/// </para>
/// <para>
/// Boxes the user types into (the ignored apps, the shortcut) cannot be marked: WinUI's highlighter works on text blocks alone.
/// What a setting is found by there is named under it instead (<see cref="SettingsCard.ShowFoundAs"/>).
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public static class SearchMarks
{
    /// <summary>
    /// Identifies the attached property <c>Highlight</c>: a <see cref="SearchHighlight"/>, or <see langword="null"/> for no marks.
    /// For a text block in a template, whose row says what was found; write it after <c>Text</c>, since the stretches belong to
    /// the text that is there when they are set.
    /// </summary>
    public static DependencyProperty HighlightProperty { get; } = DependencyProperty.RegisterAttached(
        "Highlight", typeof(object), typeof(SearchMarks), new PropertyMetadata(null, OnHighlightChanged));

    /// <summary>What is marked in a text block.</summary>
    /// <param name="block">The text block.</param>
    /// <returns>Its <see cref="SearchHighlight"/>, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static object? GetHighlight(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.GetValue(HighlightProperty);
    }

    /// <summary>Marks a text block, or takes its marks away.</summary>
    /// <param name="block">The text block.</param>
    /// <param name="value">A <see cref="SearchHighlight"/>; anything else, or <see langword="null"/>, marks nothing.</param>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static void SetHighlight(TextBlock block, object? value)
    {
        ArgumentNullException.ThrowIfNull(block);
        block.SetValue(HighlightProperty, value);
    }

    /// <summary>
    /// Replaces a text block's marks. Stretches past the end of the text are left out: a highlighter with a range beyond its text
    /// throws, and a status line may have changed since it was searched.
    /// </summary>
    /// <param name="block">The text block; nothing happens without one (a template that is not applied yet).</param>
    /// <param name="spans">The stretches; <see langword="null"/> or empty takes the marks away.</param>
    /// <param name="brush">The marks' background; <see langword="null"/> takes them away.</param>
    /// <param name="ink">The marked letters' color; <see langword="null"/> for the one the text has now.</param>
    /// <returns>Whether anything is marked now.</returns>
    public static bool Paint(TextBlock? block, IReadOnlyList<TextSpan>? spans, Brush? brush, Brush? ink = null)
    {
        if (block is null)
        {
            return false;
        }

        block.TextHighlighters.Clear();
        int length = block.Text?.Length ?? 0;
        if (spans is not { Count: > 0 } || brush is null || length == 0)
        {
            return false;
        }

        // The letters' color, said outright: WinUI's highlighter is a yellow marker, whose text its dark theme draws black
        // (TextControlHighlighterForeground). On our dark blue the matches could not be read; 0.2.10 to 0.2.15 have that. A
        // theme that changes under a search marks anew (SettingsWindow.Root_ActualThemeChanged).
        var highlighter = new TextHighlighter { Background = brush, Foreground = ink ?? block.Foreground };
        foreach (var span in spans)
        {
            if (span.Start >= 0 && span.Length > 0 && span.Start + span.Length <= length)
            {
                highlighter.Ranges.Add(new TextRange { StartIndex = span.Start, Length = span.Length });
            }
        }

        if (highlighter.Ranges.Count == 0)
        {
            return false;
        }

        block.TextHighlighters.Add(highlighter);
        return true;
    }

    /// <summary>
    /// The texts an element shows now, in the order they stand in it: also those a control draws inside its own template (a
    /// button's text, the choice in a closed list), which no name reaches.
    /// </summary>
    /// <param name="root">The element, laid out.</param>
    /// <returns>
    /// The text blocks that are not collapsed. Without the "On" and "Off" of a switch: the search does not read those either
    /// ("on" would find every card), so they never explain why a setting was found.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<TextBlock> TextsOf(DependencyObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var texts = new List<TextBlock>();
        Collect(root, texts);
        return texts;
    }

    /// <summary>Gathers the shown text blocks below an element, depth first.</summary>
    /// <param name="parent">The element.</param>
    /// <param name="into">Receives them.</param>
    private static void Collect(DependencyObject parent, List<TextBlock> into)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { Visibility: Visibility.Collapsed } or ToggleSwitch)
            {
                continue;
            }

            if (child is TextBlock block)
            {
                if (!string.IsNullOrEmpty(block.Text))
                {
                    into.Add(block);
                }

                continue; // a text block has no elements below it
            }

            Collect(child, into);
        }
    }

    /// <summary>A row says what was found in its title: draw it, now or as soon as the row is there.</summary>
    /// <param name="d">The text block.</param>
    /// <param name="e">The change.</param>
    private static void OnHighlightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block)
        {
            return;
        }

        // A template sets this while it is being made, and the text the stretches belong to may come after it.
        block.Loaded -= Block_Loaded;
        if (!block.IsLoaded)
        {
            block.Loaded += Block_Loaded;
            return;
        }

        var highlight = e.NewValue as SearchHighlight;
        Paint(block, highlight?.Spans, highlight?.Brush, highlight?.Ink);
    }

    /// <summary>The text block of a new row stands in the window now: draw what was found in it.</summary>
    /// <param name="sender">The text block.</param>
    /// <param name="e">Nothing.</param>
    private static void Block_Loaded(object sender, RoutedEventArgs e)
    {
        var block = (TextBlock)sender;
        block.Loaded -= Block_Loaded;
        var highlight = GetHighlight(block) as SearchHighlight;
        Paint(block, highlight?.Spans, highlight?.Brush, highlight?.Ink);
    }
}
