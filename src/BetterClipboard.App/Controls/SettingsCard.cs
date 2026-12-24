using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace BetterClipboard.App.Controls;

/// <summary>
/// A settings row in the style of the Windows 11 Settings app: glyph, title, description, an action
/// control on the right (<see cref="ContentControl.Content"/>) and an optional full-width <see cref="Footer"/>.
/// </summary>
/// <remarks>
/// Templated control; its look lives in the implicit style in <c>App.xaml</c> (no <c>DefaultStyleKey</c>,
/// so there is no Generic.xaml dependency). The description and footer collapse when empty so short
/// cards keep a tidy single-line height.
/// </remarks>
public sealed partial class SettingsCard : ContentControl
{
    /// <summary>Identifies <see cref="Header"/>.</summary>
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty));

    /// <summary>Identifies <see cref="Description"/>.</summary>
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty, OnPartsChanged));

    /// <summary>Identifies <see cref="Glyph"/>.</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty));

    /// <summary>Identifies <see cref="Footer"/>.</summary>
    public static readonly DependencyProperty FooterProperty =
        DependencyProperty.Register(nameof(Footer), typeof(object), typeof(SettingsCard), new PropertyMetadata(null, OnPartsChanged));

    /// <summary>Identifies <see cref="Keywords"/>.</summary>
    public static readonly DependencyProperty KeywordsProperty =
        DependencyProperty.Register(nameof(Keywords), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty));

    /// <summary>Identifies <see cref="Mark"/>.</summary>
    public static readonly DependencyProperty MarkProperty =
        DependencyProperty.Register(nameof(Mark), typeof(SettingsMark), typeof(SettingsCard), new PropertyMetadata(SettingsMark.None));

    /// <summary>Identifies <see cref="MarkText"/>.</summary>
    public static readonly DependencyProperty MarkTextProperty =
        DependencyProperty.Register(nameof(MarkText), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty));

    /// <summary>How long the ring of <see cref="ShowArrival"/> stays before it fades.</summary>
    private static readonly TimeSpan ArrivalHold = TimeSpan.FromSeconds(0.8);

    /// <summary>When that ring is gone, counted from its start.</summary>
    private static readonly TimeSpan ArrivalEnd = TimeSpan.FromSeconds(1.5);

    private FrameworkElement? descriptionText;
    private FrameworkElement? footerPresenter;

    /// <summary>
    /// The template's line for what a search found the setting by without it showing (<see cref="ShowFoundAs"/>);
    /// <see langword="null"/> until the card first needs it, since asking the template for it is what makes it.
    /// </summary>
    private TextBlock? foundAsText;

    /// <summary>
    /// The template's ring around the card, transparent but for the moment after a click in the menu (<see cref="ShowArrival"/>);
    /// <see langword="null"/> until the first one, like <see cref="foundAsText"/>.
    /// </summary>
    private UIElement? arrivalRing;

    /// <summary>The ring's animation while it runs, stopped when another click starts it again.</summary>
    private Storyboard? arrival;

    /// <summary>
    /// The line asked for last (its text, what to mark in it, the color), kept like <see cref="highlights"/> for a template that
    /// is applied later. <see langword="null"/> when there is none.
    /// </summary>
    private (string Text, IReadOnlyList<TextSpan> Spans, Brush Brush)? foundAs;

    /// <summary>The template's title text, highlighted by the search (<see cref="ApplySearchHighlights"/>).</summary>
    private TextBlock? headerText;

    /// <summary>
    /// The highlights asked for last (title, description, color), kept so a card whose template is applied later — or
    /// again, after a theme change — shows them too. <see langword="null"/> when nothing is highlighted.
    /// </summary>
    private (IReadOnlyList<TextSpan> Header, IReadOnlyList<TextSpan> Description, Brush Brush)? highlights;

    /// <summary>Card title.</summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Secondary explanation under the title; say what the setting changes and its tradeoff.</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>Segoe Fluent Icons glyph (e.g. <c>&amp;#xE713;</c>).</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Optional full-width content below the header row (wide inputs, extra buttons).</summary>
    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    /// <summary>
    /// Words people may type to find this setting that its own texts lack ("hotkey" for a shortcut), comma-separated, in
    /// the interface language (a catalog string, so each language brings its own synonyms). Never shown: only Settings'
    /// search reads them.
    /// </summary>
    public string Keywords
    {
        get => (string)GetValue(KeywordsProperty);
        set => SetValue(KeywordsProperty, value);
    }

    /// <summary>
    /// What the setting asks the user to look at, marked in the side menu on its title and its section's, so that it is seen from
    /// anywhere on a long page (CLAUDE.md §2.93; the owner's choice of 2026-12-24). For what the card itself already warns of: a
    /// limit that deletes when Settings closes, a shortcut that does not work, an update that waits. The card does not draw it.
    /// </summary>
    public SettingsMark Mark
    {
        get => (SettingsMark)GetValue(MarkProperty);
        set => SetValue(MarkProperty, value);
    }

    /// <summary>
    /// The mark in words, for the menu's tooltip and screen readers: bind the text the card shows about it. Without one the mark
    /// is a colored dot nobody can ask about.
    /// </summary>
    public string MarkText
    {
        get => (string)GetValue(MarkTextProperty);
        set => SetValue(MarkTextProperty, value);
    }

    /// <summary>Grabs template parts and applies initial visibility.</summary>
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        descriptionText = GetTemplateChild("DescriptionText") as FrameworkElement;
        footerPresenter = GetTemplateChild("FooterPresenter") as FrameworkElement;
        headerText = GetTemplateChild("HeaderText") as TextBlock;

        // Those of the template before, if any; the new one makes its own when they are asked for.
        foundAsText = null;
        arrivalRing = null;
        UpdateParts();
        NameContent();
        PaintHighlights();
        PaintFoundAs();
    }

    /// <summary>
    /// Says under the description by which word a search found this setting when it does not show that word anywhere: one of its
    /// search words, an option of a closed list ("Also found as: screenshot"; the owner's choice of 2026-12-24, "Say why it
    /// matched"). Without it such a card stands among the results with nothing marked.
    /// </summary>
    /// <param name="text">The whole line in the interface language; empty takes it away.</param>
    /// <param name="spans">What to mark in it: the found word, not the line's own words.</param>
    /// <param name="brush">The marks' background; <see langword="null"/> takes the line away.</param>
    public void ShowFoundAs(string text, IReadOnlyList<TextSpan> spans, Brush? brush)
    {
        foundAs = brush is null || string.IsNullOrEmpty(text) ? null : (text, spans, brush);
        PaintFoundAs();
    }

    /// <summary>
    /// Rings the card for a moment: the user picked it in the side menu, and this is the one. Needed because the page cannot
    /// always bring it to the same place (near the page's end it stands wherever the end leaves it).
    /// </summary>
    /// <param name="fades">
    /// Whether the ring fades out. <see langword="false"/> where Windows' animations are off: it then goes at once when its time
    /// is up.
    /// </param>
    public void ShowArrival(bool fades)
    {
        arrivalRing ??= GetTemplateChild("ArrivalRing") as UIElement;
        if (arrivalRing is null)
        {
            return; // no template yet: the card is not to be seen either
        }

        arrival?.Stop();
        var opacity = new DoubleAnimationUsingKeyFrames();
        opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = 1 });
        opacity.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(ArrivalHold), Value = 1 });
        opacity.KeyFrames.Add(fades
            ? new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(ArrivalEnd), Value = 0 }
            : new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(ArrivalEnd), Value = 0 });
        Storyboard.SetTarget(opacity, arrivalRing);
        Storyboard.SetTargetProperty(opacity, "Opacity");

        // Back to the template's own value (transparent) at its end: nothing stays set on a card that is searched, hidden and
        // shown again.
        arrival = new Storyboard { FillBehavior = FillBehavior.Stop };
        arrival.Children.Add(opacity);
        arrival.Begin();
    }

    /// <summary>
    /// Shows what Settings' search matched in the card's title and description (the owner's choice, 2026-11-09: matches
    /// highlighted), or removes the highlights.
    /// </summary>
    /// <remarks>
    /// The stretches are offsets into the texts as they are now (<see cref="SettingsSearch.Match"/> over
    /// <see cref="Header"/> and <see cref="Description"/>); the window searches again whenever a status changes, so a
    /// description that changed meanwhile gets new stretches. Stretches past the end of the text are dropped: a highlighter
    /// with a range beyond its text throws.
    /// </remarks>
    /// <param name="header">Stretches of the title; empty for none.</param>
    /// <param name="description">Stretches of the description; empty for none.</param>
    /// <param name="brush">The highlight's background (a translucent accent, legible under text in both themes); <see langword="null"/> removes all highlights.</param>
    public void ApplySearchHighlights(IReadOnlyList<TextSpan> header, IReadOnlyList<TextSpan> description, Brush? brush)
    {
        highlights = brush is null || (header.Count == 0 && description.Count == 0) ? null : (header, description, brush);
        PaintHighlights();
    }

    /// <summary>Puts <see cref="highlights"/> on the template's text blocks (or clears them).</summary>
    private void PaintHighlights()
    {
        SearchMarks.Paint(headerText, highlights?.Header, highlights?.Brush);
        SearchMarks.Paint(descriptionText as TextBlock, highlights?.Description, highlights?.Brush);
    }

    /// <summary>Puts <see cref="foundAs"/> into the template's line, or folds the line away.</summary>
    private void PaintFoundAs()
    {
        if (foundAs is not null)
        {
            foundAsText ??= GetTemplateChild("FoundAsText") as TextBlock;
        }

        if (foundAsText is null)
        {
            return; // never needed so far, or no template yet
        }

        foundAsText.Text = foundAs?.Text ?? string.Empty;
        foundAsText.Visibility = foundAs is null ? Visibility.Collapsed : Visibility.Visible;
        SearchMarks.Paint(foundAsText, foundAs?.Spans, foundAs?.Brush);
    }

    /// <summary>
    /// Whether a text block is one of the card's own three lines (title, description, found-as), which the card marks itself; the
    /// window marks every other text on it.
    /// </summary>
    /// <param name="block">A text block on this card.</param>
    /// <returns><see langword="true"/> for one of the three.</returns>
    public bool MarksItself(TextBlock block) =>
        ReferenceEquals(block, headerText) || ReferenceEquals(block, descriptionText) || ReferenceEquals(block, foundAsText);

    /// <summary>The card's action control was set or replaced: give it the card's title as its accessible name when it has none.</summary>
    /// <param name="oldContent">The previous content.</param>
    /// <param name="newContent">The new content.</param>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameContent();
    }

    /// <summary>
    /// Names an unnamed switch, combo box, number box or slider after the card's <see cref="Header"/>, so a screen reader says
    /// "Pause capturing, toggle switch, on" instead of an anonymous "toggle switch, on".
    /// </summary>
    /// <remarks>
    /// Found in a QA pass on 2026-10-09: UI Automation reported every Settings switch with an empty name, because the card's
    /// title is a separate text block the switch knows nothing about. Only these control types are named: a button names
    /// itself from its text ("Add bclip to PATH"), which a card title would wrongly replace, and a panel holding several
    /// controls (the shortcut box's row) names each of them itself. A name set in XAML always wins.
    /// </remarks>
    private void NameContent()
    {
        if (Content is ToggleSwitch or ComboBox or NumberBox or Slider &&
            Content is UIElement control &&
            !string.IsNullOrEmpty(Header) &&
            string.IsNullOrEmpty(AutomationProperties.GetName(control)))
        {
            AutomationProperties.SetName(control, Header);
        }
    }

    /// <summary>Re-evaluates part visibility when description/footer change.</summary>
    /// <param name="d">The card.</param>
    /// <param name="e">Change data.</param>
    private static void OnPartsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((SettingsCard)d).UpdateParts();

    /// <summary>Collapses empty description/footer so they take no space.</summary>
    private void UpdateParts()
    {
        if (descriptionText is not null)
        {
            descriptionText.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (footerPresenter is not null)
        {
            footerPresenter.Visibility = Footer is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
