using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// The panel's update tip's content (CLAUDE.md §2.30): the first button (<i>Update and restart</i>, or <i>Download
/// page</i> for a copy that does not replace itself), <i>What is new</i>, which unfolds the release notes in a box that
/// scrolls, and <i>Skip this version</i>. The tip's title, its line under the title and its X are the
/// <see cref="TeachingTip"/>'s own; the panel (<c>ClipboardFlyout.UpdateReminder.cs</c>) hosts this view and acts on its
/// events.
/// </summary>
/// <remarks>
/// <para>
/// <b>It shows, it does not act</b>, as the update dialog's view: every button raises an event, and the panel decides
/// what happens (install, skip, open a link), so this view needs neither the controller nor the network.
/// </para>
/// <para>
/// <b>The notes</b> (the owner, 2026-12-10: "Scrolling notes"): the notes of every release newer than this copy, drawn as
/// the update dialog draws them (<see cref="MarkdownRenderer"/>), from each release's first lead-in up to its downloads
/// table (<see cref="UpdateTipNotes.Select"/>), with the release's language line first. They are drawn when <i>What is
/// new</i> first unfolds them and again only when their text or language changed, as in the dialog
/// (<see cref="UpdateView.SameNotes"/>). A click on the language line switches every view of release notes in the process
/// to that language (<see cref="UpdateView.PickNotesLanguage"/>), this one at once.
/// </para>
/// <para>
/// <b>Nothing takes the keyboard.</b> The buttons, the notes' scroller and every link in the notes have
/// <c>AllowFocusOnInteraction</c> off: the search box keeps the keyboard while the tip shows (§2.66), so typing searches,
/// Enter pastes, and Esc closes the tip. The buttons are reached with the mouse, touch or UI Automation.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class UpdateTipView : UserControl
{
    /// <summary>Segoe Fluent Icons' ChevronDown.</summary>
    private const string ChevronDown = "\uE70D";

    /// <summary>Segoe Fluent Icons' ChevronUp.</summary>
    private const string ChevronUp = "\uE70E";

    /// <summary>
    /// What a button adds to its label's width: WinUI's button padding (11 on each side) and its 1-DIP border on each side
    /// (<c>ButtonPadding</c> and <c>ButtonBorderThemeThickness</c> in WinUI 2.3.9's generic.xaml).
    /// </summary>
    private const double ButtonChromeWidthDip = 11 + 11 + 1 + 1;

    /// <summary>What a button adds to its label's height: its padding (5 above, 6 below) and its border.</summary>
    private const double ButtonChromeHeightDip = 5 + 6 + 1 + 1;

    /// <summary>
    /// What <i>What is new</i> adds to its label's width: the gap before its chevron (the StackPanel's Spacing) and the
    /// chevron itself (a FontIcon of size 12).
    /// </summary>
    private const double NotesChevronWidthDip = 8 + 12;

    /// <summary>The last state rendered: the notes are drawn from it when they unfold.</summary>
    private UpdateSnapshot? lastSnapshot;

    /// <summary>The changelog whose notes are drawn in <see cref="NotesPanel"/>, or <see langword="null"/> before the first drawing.</summary>
    private Changelog? shownChangelog;

    /// <summary>The language the drawn notes were wanted in, so that a language switch redraws them although the changelog is the same.</summary>
    private string? shownNotesLanguage;

    /// <summary>Whether the notes open below the buttons (the tip opens downward) rather than above them.</summary>
    private bool notesBelow;

    /// <summary>Creates the view, folded; it shows nothing useful until <see cref="Render"/>.</summary>
    public UpdateTipView()
    {
        InitializeComponent();

        // Wired here rather than in the XAML: the event is a plain .NET event of a control of this app, and every way the
        // notes fold or unfold (a click, a screen reader's Expand, Collapse) arrives through it.
        NotesButton.ExpandedChanged += NotesButton_ExpandedChanged;
    }

    /// <summary>The user pressed the first button: install the update, or (a copy that does not replace itself) open its download page.</summary>
    public event EventHandler? ApproveRequested;

    /// <summary>The user pressed <i>Skip this version</i>.</summary>
    public event EventHandler? SkipRequested;

    /// <summary>
    /// The notes were shown, hidden, or drawn again while shown (another language, other releases): the tip's size changed,
    /// and the host places it again (<see cref="IsNotesExpanded"/> says which).
    /// </summary>
    public event EventHandler? NotesChanged;

    /// <summary>A web link in the notes was clicked (not a language line's): the host opens it in the browser.</summary>
    public event EventHandler<Uri>? LinkRequested;

    /// <summary>Whether <i>What is new</i> has the notes unfolded.</summary>
    public bool IsNotesExpanded => NotesButton.IsExpanded;

    /// <summary>
    /// Shows a state: the first button's words, whether there are notes to unfold, and the notes themselves when they are
    /// unfolded and changed. Cheap to call often: nothing is drawn again unless it differs.
    /// </summary>
    /// <param name="snapshot">The state; the tip is shown only while an update is offered.</param>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public void Render(UpdateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lastSnapshot = snapshot;
        ApproveButton.Content = UpdateText.TipApproveButton(snapshot);

        // Without notes there is nothing to unfold: the button goes rather than opening an empty box.
        bool hasNotes = snapshot.Changelog.Releases.Count > 0;
        NotesButton.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;
        if (!hasNotes)
        {
            NotesButton.IsExpanded = false;
        }
        else if (NotesButton.IsExpanded && RenderNotes(snapshot))
        {
            NotesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The height the content takes with its notes folded, in DIPs: its buttons, in as many rows as they wrap to at the
    /// content's width (<see cref="UpdateTipLayout.ContentWidthDip"/>), by the rule the button row itself follows
    /// (<see cref="RowWrap.Lay"/>). The host chooses the tip's side with it (<see cref="UpdateTipLayout.Choose"/>).
    /// </summary>
    /// <remarks>
    /// Computed from the buttons' words, measured in detached text blocks, rather than measured on the buttons: before the
    /// tip first opens, its content is not in the live tree and the buttons have no template, so a measure there answers
    /// nothing useful. The buttons' words are the ones <see cref="Render"/> set last; the font is the tip's (the buttons and
    /// the tip both take the theme's content font).
    /// </remarks>
    /// <param name="fontFamily">The font the buttons' words are drawn in: the tip's.</param>
    /// <param name="fontSize">Their size: the tip's. Not a positive finite number means the text block's own size.</param>
    /// <returns>The height in DIPs.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fontFamily"/> is <see langword="null"/>.</exception>
    public double FoldedHeightDip(FontFamily fontFamily, double fontSize)
    {
        ArgumentNullException.ThrowIfNull(fontFamily);
        var sizes = new List<(double Width, double Height)>(3)
        {
            EstimateButton(ApproveButton.Content as string, 0, fontFamily, fontSize),
        };

        // Without notes the button is collapsed and takes no room (Render).
        if (NotesButton.Visibility == Visibility.Visible)
        {
            sizes.Add(EstimateButton(NotesLabel.Text, NotesChevronWidthDip, fontFamily, fontSize));
        }

        sizes.Add(EstimateButton(SkipButton.Content as string, 0, fontFamily, fontSize));
        return RowWrap.Lay(sizes, UpdateTipLayout.ContentWidthDip, ButtonRow.Spacing, ButtonRow.RowSpacing).Height;
    }

    /// <summary>A button's size from its words: the words measured in a detached text block, plus the button's padding and border.</summary>
    /// <param name="label">The button's words; <see langword="null"/> counts as none.</param>
    /// <param name="extraWidthDip">What the button holds besides its words (a chevron), in DIPs.</param>
    /// <param name="fontFamily">The font.</param>
    /// <param name="fontSize">The font's size; not a positive finite number leaves the text block's own.</param>
    /// <returns>The button's width and height in DIPs.</returns>
    private static (double Width, double Height) EstimateButton(string? label, double extraWidthDip, FontFamily fontFamily, double fontSize)
    {
        var block = new TextBlock { Text = label ?? string.Empty, FontFamily = fontFamily };

        // A size that is no positive number would make the text block throw: it keeps its own then.
        if (double.IsFinite(fontSize) && fontSize > 0)
        {
            block.FontSize = fontSize;
        }

        block.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return (block.DesiredSize.Width + extraWidthDip + ButtonChromeWidthDip, block.DesiredSize.Height + ButtonChromeHeightDip);
    }

    /// <summary>Folds the notes away: every opening of the tip starts folded (the owner's tip is three buttons first).</summary>
    public void Collapse() => NotesButton.IsExpanded = false;

    /// <summary>
    /// Puts the notes on the side of the buttons away from the tip's tail, so they unfold away from the button the tip
    /// points at, and caps their box at the room the tip has (<see cref="UpdateTipLayout.Choose"/>).
    /// </summary>
    /// <param name="below">
    /// <see langword="true"/> when the tip opens downward (the notes go under the buttons); <see langword="false"/> when it
    /// opens upward (the notes go between the title and the buttons, and the tip grows upward).
    /// </param>
    /// <param name="maxHeight">The notes box's most height in DIPs; not a positive finite number means the default (<see cref="UpdateTipLayout.NotesMaxDip"/>).</param>
    public void SetNotesPlacement(bool below, double maxHeight)
    {
        notesBelow = below;
        Grid.SetRow(NotesBox, below ? 2 : 0);

        // The divider is the box's top edge in both places: above it lies the line under the title, or the buttons.
        NotesBox.Margin = below ? new Thickness(0, 12, 0, 0) : new Thickness(0, 2, 0, 12);
        NotesScroller.MaxHeight = double.IsFinite(maxHeight) && maxHeight > 0 ? maxHeight : UpdateTipLayout.NotesMaxDip;
        UpdateChevron();
    }

    /// <summary>
    /// The notes folded or unfolded (a click, or a screen reader's Expand or Collapse): the box shows or hides, the notes
    /// are drawn when they first unfold, the chevron turns, and the host hears it.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="expanded">The new state.</param>
    private void NotesButton_ExpandedChanged(object? sender, bool expanded)
    {
        NotesBox.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (expanded && lastSnapshot is { } snapshot)
        {
            RenderNotes(snapshot);
        }

        UpdateChevron();
        NotesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Turns the chevron: folded, it points where the notes will open; unfolded, back toward the buttons they fold into.
    /// </summary>
    private void UpdateChevron()
    {
        bool pointsDown = NotesButton.IsExpanded ? !notesBelow : notesBelow;
        NotesChevron.Glyph = pointsDown ? ChevronDown : ChevronUp;
    }

    /// <summary>
    /// Draws the notes of the state's changelog, as the update dialog does, each release cut to its part for the tip
    /// (<see cref="UpdateTipNotes.Select"/>). Does nothing when the notes on screen are the same text in the same language.
    /// </summary>
    /// <param name="snapshot">The state.</param>
    /// <returns><see langword="true"/> when the notes were drawn (again); <see langword="false"/> when they were already on screen.</returns>
    private bool RenderNotes(UpdateSnapshot snapshot)
    {
        var changelog = snapshot.Changelog;
        string wanted = UpdateView.WantedNotesLanguage;
        if (shownChangelog is not null && UpdateView.SameNotes(shownChangelog, changelog) &&
            string.Equals(shownNotesLanguage, wanted, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        shownChangelog = changelog;
        shownNotesLanguage = wanted;
        NotesPanel.Children.Clear();
        var styles = new MarkdownStyles(
            (Style)Resources["NotesTextStyle"],
            (Style)Resources["NotesCodeBorderStyle"],
            (Style)Resources["NotesQuoteBorderStyle"],
            (Style)Resources["NotesRuleStyle"],
            (Style)Resources["NotesTableCellStyle"],
            (FontFamily)Application.Current.Resources["MonoFontFamily"]);

        // As in the dialog: one release needs no line naming it, the tip's title does; several do.
        bool several = changelog.Releases.Count > 1 || changelog.Kind != ChangelogKind.NewerReleases;
        foreach (var release in changelog.Releases)
        {
            if (several)
            {
                NotesPanel.Children.Add(new TextBlock
                {
                    Text = UpdateText.ReleaseHeading(release),
                    Style = (Style)Resources["NotesReleaseHeadingStyle"],
                    Margin = new Thickness(0, NotesPanel.Children.Count == 0 ? 0 : 10, 0, 0),
                });
            }

            var variants = UpdateView.SplitNotes(release.Notes);
            string language = ReleaseNotesLanguages.ShownLanguage(variants, wanted);
            var blocks = UpdateTipNotes.Select(MarkdownParser.Parse(ReleaseNotesLanguages.TextFor(variants, language)), variants, release.PageUrl);
            if (blocks.Count == 0)
            {
                NotesPanel.Children.Add(SecondaryLine(UiText.Translate("This release has no notes.")));
                continue;
            }

            int leftOut = MarkdownRenderer.Append(NotesPanel, blocks, styles, link => OpenNotesLink(release, variants, link), UpdateView.MaxBlocksPerRelease);
            if (leftOut > 0)
            {
                NotesPanel.Children.Add(SecondaryLine(UiText.Translate("These notes are long: the rest is on GitHub.")));
            }
        }

        if (changelog.OlderReleasesLeftOut > 0)
        {
            int older = changelog.OlderReleasesLeftOut;
            NotesPanel.Children.Add(SecondaryLine(UiText.Plural(older, $"{older} older release in between: see GitHub.", $"{older} older releases in between: see GitHub.")));
        }

        foreach (var child in NotesPanel.Children)
        {
            KeepLinksFromTakingTheKeyboard(child);
        }

        // New notes start at their top. Queued: a scroller whose content was just replaced (or that was just shown) is laid
        // out after this call, and a ChangeView before that is dropped (CLAUDE.md §4).
        DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Low, () => NotesScroller.ChangeView(null, 0, null, disableAnimation: true));
        return true;
    }

    /// <summary>
    /// A link in the notes was clicked. A release's language line (<c>简体中文</c>, or <c>ENG</c> in a translation) switches
    /// the notes to that language, in place; any other link goes to the host, which opens the browser.
    /// </summary>
    /// <param name="release">The release whose notes hold the link.</param>
    /// <param name="variants">Those notes, split into their languages.</param>
    /// <param name="link">The address.</param>
    private void OpenNotesLink(ReleaseInfo release, ReleaseNotesVariants variants, Uri link)
    {
        if (ReleaseNotesLanguages.LanguageOfLink(link, variants, release.PageUrl) is not { } language)
        {
            LinkRequested?.Invoke(this, link);
            return;
        }

        UpdateView.PickNotesLanguage(language);

        // Queued, not run inside the click: the redraw removes the very text block whose link raised it.
        DispatcherQueue.TryEnqueueGuarded(() =>
        {
            if (NotesButton.IsExpanded && lastSnapshot is { } snapshot && RenderNotes(snapshot))
            {
                NotesChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    /// <summary>
    /// Keeps every link inside an element of the notes from taking the keyboard when clicked (class remarks), walking the
    /// kinds of element the renderer makes: panels, borders and text blocks.
    /// </summary>
    /// <param name="element">An element of the notes.</param>
    private static void KeepLinksFromTakingTheKeyboard(UIElement element)
    {
        switch (element)
        {
            case TextBlock text:
                KeepLinksFromTakingTheKeyboard(text.Inlines);
                break;
            case Border { Child: { } child }:
                KeepLinksFromTakingTheKeyboard(child);
                break;
            case Panel panel:
                foreach (var child in panel.Children)
                {
                    KeepLinksFromTakingTheKeyboard(child);
                }

                break;
        }
    }

    /// <summary>The links among inlines, nested spans included: none takes the keyboard when clicked or tabbed to.</summary>
    /// <param name="inlines">The inlines of a text block or a span.</param>
    private static void KeepLinksFromTakingTheKeyboard(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Hyperlink link)
            {
                link.AllowFocusOnInteraction = false;
                link.IsTabStop = false;
            }

            // A link is a span too: whatever it nests is walked as well.
            if (inline is Span span)
            {
                KeepLinksFromTakingTheKeyboard(span.Inlines);
            }
        }
    }

    /// <summary>Creates a line of secondary text for the notes area.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text block.</returns>
    private TextBlock SecondaryLine(string text) => new() { Text = text, Style = (Style)Resources["NotesSecondaryTextStyle"] };

    /// <summary>The first button was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Event data.</param>
    private void ApproveButton_Click(object sender, RoutedEventArgs e) => ApproveRequested?.Invoke(this, EventArgs.Empty);

    /// <summary><i>Skip this version</i> was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Event data.</param>
    private void SkipButton_Click(object sender, RoutedEventArgs e) => SkipRequested?.Invoke(this, EventArgs.Empty);
}
