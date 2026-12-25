using System.Text.RegularExpressions;
using System.Xml.Linq;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What a card draws and where once parts of it are hidden (CLAUDE.md §2.87): <see cref="CardLayout"/>'s rules for every
/// combination of parts and facts there is, and, read from the app's XAML, that the card template and Settings' sample cards
/// put every element they draw under those rules.
/// </summary>
public sealed class CardLayoutTests
{
    /// <summary>The parts the layout decides about; the others are words of the first line, which <see cref="CardFacts.HasCaption"/> sums up.</summary>
    private static readonly CardPart[] LayoutParts =
    [
        CardPart.TypeIcon, CardPart.UnsavedEdit, CardPart.Groups, CardPart.Pin, CardPart.Text, CardPart.MoreLine, CardPart.TextEye,
        CardPart.Picture, CardPart.PictureEye, CardPart.Color, CardPart.ColorCode,
    ];

    /// <summary>Every card there can be: six kinds, and each of the six facts true or false.</summary>
    private static IEnumerable<CardFacts> EveryCard =>
        from kind in Enum.GetValues<ClipKind>()
        from bits in Enumerable.Range(0, 64)
        select new CardFacts(kind, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0, (bits & 16) != 0, (bits & 32) != 0);

    /// <summary>
    /// With everything shown, a card with a first line is laid out as it was before parts could be hidden: icon, words, unsaved
    /// edit, groups and pin in the first row's five columns, the content below across all of them.
    /// </summary>
    [Fact]
    public void EverythingShown_NothingMoves()
    {
        foreach (var facts in EveryCard.Where(facts => facts.HasCaption))
        {
            var layout = CardLayout.For(facts, CardPartSet.Everything);
            Assert.False(layout.MarksBesideContent);
            Assert.True(layout.TypeIcon);
            Assert.True(layout.Caption);
            Assert.Equal((facts.HasSecondLine, facts.HasDraft, facts.HasGroups, facts.IsPinned), (layout.SecondLine, layout.UnsavedEdit, layout.Groups, layout.Pin));
            Assert.Equal((0, 1, 1), (layout.MarkRow, layout.CaptionColumn, layout.CaptionColumnSpan));
            Assert.Equal((2, 3, 4), (layout.UnsavedEditColumn, layout.GroupsColumn, layout.PinColumn));
            Assert.Equal((0, 5), (layout.ContentColumn, layout.ContentColumnSpan));
            bool isText = facts.Kind is not (ClipKind.Image or ClipKind.Color);
            Assert.Equal((isText, isText && facts.IsCutOff, isText && facts.IsCutOff), (layout.Text, layout.MoreLine, layout.TextEye));
            Assert.Equal((facts.Kind == ClipKind.Image, facts.Kind == ClipKind.Image), (layout.Picture, layout.PictureEye));
            Assert.Equal((facts.Kind == ClipKind.Color, facts.Kind == ClipKind.Color), (layout.Color, layout.ColorCode));
        }
    }

    /// <summary>
    /// All 786,432 combinations of 2,048 choices of parts and 384 cards: no card is ever blank; a hidden part never shows, but for
    /// the content of a card that would be blank; a shown one shows whenever the card has it; an eye and a dotted line stand only
    /// on the content they belong to; and nothing the layout places overlaps, leaves the grid or leaves a gap at the right.
    /// </summary>
    [Fact]
    public void EveryCombination_KeepsEveryRule()
    {
        var cards = EveryCard.ToArray();
        int checkedCount = 0;
        for (int bits = 0; bits < 1 << LayoutParts.Length; bits++)
        {
            var parts = CardPartSet.Everything;
            for (int i = 0; i < LayoutParts.Length; i++)
            {
                parts = parts.With(LayoutParts[i], (bits & (1 << i)) == 0);
            }

            foreach (var facts in cards)
            {
                // Named only when something is wrong: building a message for each of them would take most of the test's time.
                if (Problem(facts, parts) is { } problem)
                {
                    Assert.Fail($"{problem}: {facts}, hidden: {string.Join(", ", CardParts.ToHidden(parts))}");
                }

                checkedCount++;
            }
        }

        Assert.Equal(2048 * 384, checkedCount);
    }

    /// <summary>
    /// The looks users will pick, spelled out: issue #20's cards without their first line, with and without a pin; the type icon
    /// alone beside the text; a list of names without its content; and a card with everything hidden, which keeps its content.
    /// </summary>
    [Fact]
    public void TheLooksUsersPick()
    {
        var noFirstLine = CardPartSet.FromHidden(CardParts.WithShown([], CardPartGroup.FirstLine, shown: false));
        var plain = CardLayout.For(new CardFacts(ClipKind.Text, false, false, false, false, false, false), noFirstLine);
        Assert.Equal((false, false, true, 0, 5), (plain.TypeIcon, plain.Caption, plain.Text, plain.ContentColumn, plain.ContentColumnSpan));

        var pinned = CardLayout.For(new CardFacts(ClipKind.Text, false, false, false, false, true, false), noFirstLine);
        Assert.Equal((true, CardLayout.ContentRow, 4, 0, 4), (pinned.Pin, pinned.MarkRow, pinned.PinColumn, pinned.ContentColumn, pinned.ContentColumnSpan));

        // A draft and a group without a pin close up to the right edge.
        var marked = CardLayout.For(new CardFacts(ClipKind.Image, false, false, true, true, false, false), noFirstLine);
        Assert.Equal((3, 4, 0, 3), (marked.UnsavedEditColumn, marked.GroupsColumn, marked.ContentColumn, marked.ContentColumnSpan));

        var iconOnly = CardLayout.For(new CardFacts(ClipKind.Text, false, false, false, false, false, false), noFirstLine.With(CardPart.TypeIcon, shown: true));
        Assert.Equal((true, CardLayout.ContentRow, 1, 4), (iconOnly.TypeIcon, iconOnly.MarkRow, iconOnly.ContentColumn, iconOnly.ContentColumnSpan));

        var noContent = CardPartSet.FromHidden(CardParts.WithShown([], CardPartGroup.Content, shown: false));
        var named = CardLayout.For(new CardFacts(ClipKind.Text, true, false, false, false, true, true), noContent);
        Assert.Equal((true, false, false, false, 0), (named.Caption, named.HasContent, named.MoreLine, named.TextEye, named.MarkRow));

        var nothing = CardPartSet.FromHidden(CardParts.All.Select(part => part.ToString()).ToArray());
        foreach (var kind in Enum.GetValues<ClipKind>())
        {
            var kept = CardLayout.For(new CardFacts(kind, false, false, true, true, true, true), nothing);
            Assert.True(kept.HasContent);
            Assert.Equal((kind == ClipKind.Color, kind == ClipKind.Color, kind == ClipKind.Image), (kept.Color, kept.ColorCode, kept.Picture));
            Assert.Equal((false, false, false, false, false, false, false),
                (kept.TypeIcon, kept.UnsavedEdit, kept.Groups, kept.Pin, kept.MoreLine, kept.TextEye, kept.PictureEye));
            Assert.Equal((0, 5), (kept.ContentColumn, kept.ContentColumnSpan));
        }
    }

    // ---- The templates ----

    /// <summary>
    /// "Coverage of all components" (the owner, 2026-12-22), held for the elements to come: every element the card template draws
    /// has its visibility bound to the look, itself or through the element around it, and the template binds every visibility
    /// the look has. An element added without a part of its own fails here.
    /// </summary>
    [Fact]
    public void CardTemplate_EveryElementCanBeHidden()
    {
        var root = CardTemplate();
        var drawn = root.Descendants()
            .Where(element => element.Name.LocalName is "TextBlock" or "FontIcon" or "PathIcon" or "Image" or "Button" or "Border" or "StackPanel" or "Grid" or "Ellipse" or "Rectangle" or "ProgressRing" or "HyperlinkButton")
            .ToArray();
        Assert.True(drawn.Length >= 14, $"Only {drawn.Length} elements found: the test no longer reads the card template.");
        foreach (var element in drawn)
        {
            Assert.True(element.AncestorsAndSelf().TakeWhile(e => e != root).Any(e => LookOf(e) is not null),
                $"<{element.Name.LocalName}> on the card has no part: no box in Settings hides it.");
        }

        Assert.Equal(LookVisibilities().Order(), root.Descendants().Select(LookOf).OfType<string>().Order());
    }

    /// <summary>
    /// Settings' sample cards draw what the cards draw: the same elements for the same parts, and the same inside them, alike in
    /// everything but what only the panel needs (the mouse, tooltips, screen-reader names, trimming reports) and the picture,
    /// which a sample draws itself in a lower box.
    /// </summary>
    [Fact]
    public void SampleTemplate_DrawsWhatTheCardsDraw()
    {
        string[] panelOnly =
        [
            "ToolTipService.ToolTip", "AutomationProperties.Name", "AutomationProperties.AccessibilityView", "Click", "PointerEntered", "PointerExited", "PointerMoved",
            "DataContextChanged", "IsTextTrimmedChanged",
        ];
        var card = CardTemplate();
        var sample = SampleTemplate();
        Assert.Equal((card.Attribute("ColumnSpacing")?.Value, card.Attribute("RowSpacing")?.Value), (sample.Attribute("ColumnSpacing")?.Value, sample.Attribute("RowSpacing")?.Value));
        var samples = sample.Descendants().Where(e => LookOf(e) is not null).ToDictionary(e => LookOf(e)!);
        foreach (var element in card.Descendants().Where(e => LookOf(e) is not null))
        {
            string look = LookOf(element)!;
            Assert.True(samples.Remove(look, out var twin), $"The sample cards do not draw Look.{look}.");
            Assert.Equal(element.Name.LocalName, twin!.Name.LocalName);
            Assert.Equal(Attributes(element, look), Attributes(twin, look));
            if (look != "Picture")
            {
                Assert.Equal(Inside(element), Inside(twin));
            }
        }

        Assert.Empty(samples);

        // What an element holds that has no part of its own (the text in its area, the area's rows), in order.
        string[] Inside(XElement element) => element.Descendants()
            .Where(inner => inner.AncestorsAndSelf().TakeWhile(e => e != element).All(e => LookOf(e) is null))
            .Select(inner => $"{inner.Name.LocalName}: {string.Join(' ', Attributes(inner, string.Empty))}")
            .ToArray();

        string[] Attributes(XElement element, string look) => element.Attributes()
            .Where(attribute => !panelOnly.Contains(attribute.Name.LocalName) && !(look == "Picture" && attribute.Name.LocalName == "Height"))
            .Select(attribute => $"{attribute.Name.LocalName}={attribute.Value}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The samples' view has a place for each sample card, no more and no fewer, and one half as wide as the view for each whose
    /// first line ends with details: on a third of it, "1920 × 1080" and "formatted" were cut off, and the Details box showed
    /// nothing (seen in the test desktop, 2026-12-22).
    /// </summary>
    [Fact]
    public void SamplesView_HasAPlaceForEverySample()
    {
        var samples = CardSamples.All(TestData.Now);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var grid = XDocument.Load(AppFile("Controls", "CardSamplesView.xaml")).Descendants().Single(e => e.Attribute(x + "Name")?.Value == "SampleGrid");
        var places = grid.Elements().Where(e => e.Name.LocalName == "ContentControl")
            .Select(e => (Row: Number(e, "Grid.Row", 0), Column: Number(e, "Grid.Column", 0), Span: Number(e, "Grid.ColumnSpan", 1)))
            .ToArray();
        Assert.Equal(samples.Count, places.Length);
        for (int i = 0; i < samples.Count; i++)
        {
            Assert.True(places[i].Span >= 3 || samples[i].Pieces(TestData.Now).All(piece => piece.Part != CardPart.Details), $"Sample {i} has details and too little room for them.");
        }

        // Four rows of six columns, all of them taken, and no two cards share one.
        var cells = places.SelectMany(place => Enumerable.Range(place.Column, place.Span).Select(column => (place.Row, column))).ToArray();
        Assert.Equal(4 * 6, cells.Distinct().Count());
        Assert.Equal(cells.Length, cells.Distinct().Count());

        static int Number(XElement element, string name, int none) => element.Attribute(name) is { } attribute ? int.Parse(attribute.Value, System.Globalization.CultureInfo.InvariantCulture) : none;
    }

    /// <summary>
    /// What is wrong with a card's layout, or <see langword="null"/>: the rules <see cref="EveryCombination_KeepsEveryRule"/> names.
    /// </summary>
    /// <param name="facts">The card.</param>
    /// <param name="parts">The parts shown.</param>
    /// <returns>The first broken rule, in words.</returns>
    private static string? Problem(CardFacts facts, CardPartSet parts)
    {
        var layout = CardLayout.For(facts, parts);
        bool words = facts.HasCaption || facts.HasSecondLine;
        bool isPicture = facts.Kind == ClipKind.Image;
        bool isColor = facts.Kind == ClipKind.Color;
        bool isText = !isPicture && !isColor;
        bool contentChosen = isText ? parts.Shows(CardPart.Text)
            : isPicture ? parts.Shows(CardPart.Picture)
            : parts.Shows(CardPart.Color) || parts.Shows(CardPart.ColorCode);

        if (!layout.HasWords && !layout.HasContent)
        {
            return "The card is blank";
        }

        if ((layout.Caption, layout.SecondLine) != (facts.HasCaption, facts.HasSecondLine))
        {
            return "The words changed";
        }

        if (layout.TypeIcon != parts.Shows(CardPart.TypeIcon)
            || layout.UnsavedEdit != (facts.HasDraft && parts.Shows(CardPart.UnsavedEdit))
            || layout.Groups != (facts.HasGroups && parts.Shows(CardPart.Groups))
            || layout.Pin != (facts.IsPinned && parts.Shows(CardPart.Pin)))
        {
            return "An icon or a mark does not follow its box";
        }

        // Without words and with no content chosen, the content comes back whole; else it follows its boxes to the letter.
        bool rescued = !words && !contentChosen;
        if (layout.Text != (isText && (rescued || parts.Shows(CardPart.Text)))
            || layout.Picture != (isPicture && (rescued || parts.Shows(CardPart.Picture)))
            || layout.Color != (isColor && (rescued || parts.Shows(CardPart.Color)))
            || layout.ColorCode != (isColor && (rescued || parts.Shows(CardPart.ColorCode))))
        {
            return "The content does not follow its boxes";
        }

        if (layout.MoreLine != (layout.Text && facts.IsCutOff && parts.Shows(CardPart.MoreLine))
            || layout.TextEye != (layout.Text && facts.IsCutOff && parts.Shows(CardPart.TextEye))
            || layout.PictureEye != (layout.Picture && parts.Shows(CardPart.PictureEye)))
        {
            return "A dotted line or an eye does not follow its content or its box";
        }

        return PlacingProblem(layout);
    }

    /// <summary>What is wrong with where a layout puts things, or <see langword="null"/>.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The broken rule, in words.</returns>
    private static string? PlacingProblem(CardLayout layout)
    {
        // The words' cells never cover the icon's, and start at the card's edge without it.
        if (layout.CaptionColumn != (layout.TypeIcon ? 1 : 0) || layout.CaptionColumn + layout.CaptionColumnSpan != 2)
        {
            return "The words are misplaced";
        }

        if (!layout.MarksBesideContent)
        {
            return layout.HasWords && layout.MarkRow == 0
                && (layout.UnsavedEditColumn, layout.GroupsColumn, layout.PinColumn) == (2, 3, 4)
                && (layout.ContentColumn, layout.ContentColumnSpan) == (0, 5)
                ? null : "The first line or the content below it moved";
        }

        if (layout.HasWords || layout.MarkRow != CardLayout.ContentRow)
        {
            return "The marks stand beside a content they should stand over";
        }

        // From left to right without a hole: the icon, the content (which holds the star column, 1), the marks to the last column.
        int next = layout.TypeIcon ? 1 : 0;
        if (layout.ContentColumn != next || layout.ContentColumnSpan < 1 || layout.ContentColumn > 1 || layout.ContentColumn + layout.ContentColumnSpan < 2)
        {
            return "The content is misplaced";
        }

        next += layout.ContentColumnSpan;
        foreach (var (shown, column) in new[] { (layout.UnsavedEdit, layout.UnsavedEditColumn), (layout.Groups, layout.GroupsColumn), (layout.Pin, layout.PinColumn) })
        {
            if (shown && column != next++)
            {
                return "The marks overlap or leave a gap";
            }
        }

        return next == 5 ? null : "The card's right edge is left empty";
    }

    /// <summary>The panel's card template: the root grid of the item template of its list.</summary>
    /// <returns>The grid.</returns>
    private static XElement CardTemplate() => XDocument.Load(AppFile("Views", "ClipboardFlyout.xaml")).Descendants()
        .Single(e => e.Name.LocalName == "ListView.ItemTemplate").Elements().Single().Elements().Single(e => e.Name.LocalName == "Grid");

    /// <summary>The sample cards' template: its root grid.</summary>
    /// <returns>The grid.</returns>
    private static XElement SampleTemplate()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(AppFile("Controls", "CardSamplesView.xaml")).Descendants()
            .Single(e => e.Attribute(x + "Key")?.Value == "SampleTemplate").Elements().Single(e => e.Name.LocalName == "Grid");
    }

    /// <summary>The look an element's visibility is bound to: "Pin" for <c>{x:Bind Look.Pin, Mode=OneWay}</c>.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The look's property, or <see langword="null"/>.</returns>
    private static string? LookOf(XElement element) =>
        element.Attribute("Visibility") is { } visibility && Regex.Match(visibility.Value, @"^\{x:Bind Look\.(\w+), Mode=OneWay\}$") is { Success: true } match
            ? match.Groups[1].Value
            : null;

    /// <summary>Every visibility the app's look has (<c>CardLook</c>, read from its source: the app is not referenced here).</summary>
    /// <returns>The property names.</returns>
    private static string[] LookVisibilities() => Regex
        .Matches(File.ReadAllText(AppFile("ViewModels", "CardLook.cs")), @"public Visibility (\w+) \{ get; \}")
        .Select(match => match.Groups[1].Value)
        .ToArray();

    /// <summary>A file of the app project.</summary>
    /// <param name="path">Its path inside the project.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="InvalidOperationException">The repository's root was not found above the test's folder.</exception>
    private static string AppFile(params string[] path)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine([folder.FullName, "src", "BetterClipboard.App", .. path]);
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
