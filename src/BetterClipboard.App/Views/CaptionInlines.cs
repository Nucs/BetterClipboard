using BetterClipboard.Core.Presentation;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using FontWeight = global::Windows.UI.Text.FontWeight;

namespace BetterClipboard.App.Views;

/// <summary>
/// Draws a card's first row (a <see cref="CaptionLine"/>, CLAUDE.md §2.73) into a text block as runs: the text before the
/// title, the title in its weight and the primary text color, and the text after it — one line, laid out as one paragraph
/// (a right-to-left language's embedding spans the runs) and cut with … at its end. Used by the panel's card template and
/// by the title dialog's live preview.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why code, not three bound runs in the template.</b> The first version declared the three runs in the card template
/// with x:Bind. WinUI's generated binding code then failed to take the runs ("Unable to cast object of type
/// 'WinRT.IInspectable' to type 'Microsoft.UI.Xaml.Documents.Run'" in the template's bindings' <c>Connect</c>, seen
/// 2026-11-27 in a test desktop): the first card the panel drew ended the app (a WinUI fail-fast, 0xC000027B). Runs made
/// here are this process's own objects, and the template binds only the text block, which the generated code takes fine.
/// </para>
/// <para>
/// <b>The title's color follows the panel's theme.</b> Set the text block's <c>Tag</c> to
/// <c>{ThemeResource TextFillColorPrimaryBrush}</c> in XAML: the title run's <see cref="TextElement.Foreground"/> is bound
/// to it, so it changes with the theme. A brush looked up in code would follow Windows' theme instead of the panel's own
/// (CLAUDE.md §4).
/// </para>
/// <para>UI thread only, like the text block it draws into.</para>
/// </remarks>
public static class CaptionInlines
{
    /// <summary>The row to draw: a <see cref="CaptionLine"/> (anything else, and null, draw nothing).</summary>
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(object), typeof(CaptionInlines), new PropertyMetadata(null, OnChanged));

    /// <summary>The title's weight: bold unless Settings › Panel › Card titles' <i>Bold titles</i> is off.</summary>
    public static readonly DependencyProperty TitleWeightProperty = DependencyProperty.RegisterAttached(
        "TitleWeight", typeof(FontWeight), typeof(CaptionInlines), new PropertyMetadata(FontWeights.Bold, OnChanged));

    /// <summary>The row a text block draws.</summary>
    /// <param name="block">The text block.</param>
    /// <returns>Its <see cref="CaptionLine"/>, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static object? GetLine(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.GetValue(LineProperty);
    }

    /// <summary>Sets the row a text block draws; its runs are made again at once.</summary>
    /// <param name="block">The text block.</param>
    /// <param name="value">A <see cref="CaptionLine"/>; anything else, or <see langword="null"/>, draws an empty row.</param>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static void SetLine(TextBlock block, object? value)
    {
        ArgumentNullException.ThrowIfNull(block);
        block.SetValue(LineProperty, value);
    }

    /// <summary>The weight a text block's title is drawn in.</summary>
    /// <param name="block">The text block.</param>
    /// <returns>The weight (bold by default).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static FontWeight GetTitleWeight(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.GetValue(TitleWeightProperty) is FontWeight weight ? weight : FontWeights.Bold;
    }

    /// <summary>Sets the weight a text block's title is drawn in; its runs are made again at once.</summary>
    /// <param name="block">The text block.</param>
    /// <param name="value">The weight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static void SetTitleWeight(TextBlock block, FontWeight value)
    {
        ArgumentNullException.ThrowIfNull(block);
        block.SetValue(TitleWeightProperty, value);
    }

    /// <summary>Makes a text block's runs again when its row or its title's weight changed.</summary>
    /// <param name="target">The text block (the properties attach to text blocks only).</param>
    /// <param name="e">The change (unused: both properties are read again).</param>
    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is TextBlock block)
        {
            Draw(block);
        }
    }

    /// <summary>
    /// Replaces a text block's runs with its row's: one run without a title (the row as it always was), else up to three.
    /// </summary>
    /// <param name="block">The text block.</param>
    private static void Draw(TextBlock block)
    {
        var line = block.GetValue(LineProperty) as CaptionLine ?? CaptionLine.Empty;
        block.Inlines.Clear();
        if (line.Title.Length == 0)
        {
            block.Inlines.Add(new Run { Text = line.Text });
            return;
        }

        if (line.Before.Length > 0)
        {
            block.Inlines.Add(new Run { Text = line.Before });
        }

        var title = new Run { Text = line.Title, FontWeight = GetTitleWeight(block) };

        // The color the template resolved for the panel's theme, kept current through the binding (see the remarks).
        BindingOperations.SetBinding(title, TextElement.ForegroundProperty, new Binding
        {
            Source = block,
            Path = new PropertyPath(nameof(FrameworkElement.Tag)),
        });
        block.Inlines.Add(title);

        if (line.After.Length > 0)
        {
            block.Inlines.Add(new Run { Text = line.After });
        }
    }
}
