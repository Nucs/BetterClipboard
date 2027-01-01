using System.Text.RegularExpressions;
using System.Xml.Linq;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What a card draws and where once its parts are placed, hidden or wait for the mouse (CLAUDE.md §2.87): the rules of
/// <see cref="CardLayout"/> and <see cref="CardGeometry"/> for every combination of places there is, and, read from the app's
/// XAML, that the card template and Settings' sample cards put every element they draw under those rules.
/// </summary>
public sealed class CardLayoutTests
{
    /// <summary>The width the geometry is asked with: a card of the panel at its default width.</summary>
    private const double Width = 350;

    /// <summary>The widths of the words at the right edge of the line above the content and of the one below it.</summary>
    private const double AboveEdge = 90, BelowEdge = 110;

    /// <summary>The icons' widths: each a glyph, but two groups.</summary>
    private static readonly CardIconWidths Icons = new(12, 12, 28, 12);

    /// <summary>The four icons a layout places.</summary>
    private static readonly CardPart[] IconParts = [CardPart.TypeIcon, CardPart.UnsavedEdit, CardPart.Groups, CardPart.Pin];

    /// <summary>Every word a card can have, as pieces.</summary>
    private static readonly CaptionPiece[] Pieces =
    [
        new(CardPart.App, "Notepad++"), new(CardPart.Document, "new 3"), new(CardPart.Time, "5 min ago"),
        new(CardPart.Edited, "edited 2 min ago", "edited"), new(CardPart.Details, "formatted"),
    ];

    /// <summary><see cref="EveryPairOfLines"/>, composed once for all tests: more than two hundred thousand captions.</summary>
    private static readonly Lazy<IReadOnlyList<(LineFacts AtRest, LineFacts Held, CardArrangement Sides)>> everyPairOfLines = new(ComposeEveryPairOfLines);

    /// <summary>
    /// The lines of every arrangement of the words, with a title in each place, waiting for the mouse or not, and without one, on
    /// every side: as the caption composes them at rest and under the mouse, each pair that differs once per choice of sides.
    /// </summary>
    private static IReadOnlyList<(LineFacts AtRest, LineFacts Held, CardArrangement Sides)> EveryPairOfLines => everyPairOfLines.Value;

    // ---- As cards ship ----

    /// <summary>
    /// As cards ship, an element stands where the template's grid put it before parts could be placed, to the last DIP: the type
    /// icon, the words after it, the unsaved edit, the groups and the pin before the right edge, each with its gap whether it is
    /// there or not; the title's own line 3 under it; the content 6 under them, across the card. The mouse changes nothing.
    /// </summary>
    [Fact]
    public void AsShipped_NothingMoved()
    {
        foreach (var facts in EveryCard())
        {
            foreach (bool ownLine in new[] { false, true })
            {
                var lines = new LineFacts(true, false, ownLine, false, false, false);
                var layout = CardLayout.For(facts, CardArrangement.AsShipped, lines, lines, isHeld: false);
                Assert.Equal(layout, CardLayout.For(facts, CardArrangement.AsShipped, lines, lines, isHeld: true));

                Assert.Equal(new CardIcon(CardSpot.AboveLine, false), layout.TypeIcon);
                Assert.Equal(facts.HasDraft ? new CardIcon(CardSpot.AboveLine, false) : default, layout.UnsavedEdit);
                Assert.Equal(facts.HasGroups ? new CardIcon(CardSpot.AboveLine, false) : default, layout.Groups);
                Assert.Equal(facts.IsPinned ? new CardIcon(CardSpot.AboveLine, false) : default, layout.Pin);
                bool isText = facts.Kind is not (ClipKind.Image or ClipKind.Color);
                Assert.Equal((isText, isText && facts.IsCutOff, isText && facts.IsCutOff), (layout.Text, layout.MoreLine, layout.TextEye));
                Assert.Equal((facts.Kind == ClipKind.Image, facts.Kind == ClipKind.Image), (layout.Picture, layout.PictureEye));
                Assert.Equal((facts.Kind == ClipKind.Color, facts.Kind == ClipKind.Color), (layout.Color, layout.ColorCode));

                // The old grid: five columns, 6 DIPs between them, an absent mark's column empty but its gap still there.
                double pin = facts.IsPinned ? 12 : 0, groups = facts.HasGroups ? 28 : 0, draft = facts.HasDraft ? 12 : 0;
                double pinLeft = Width - pin, groupsLeft = pinLeft - 6 - groups, draftLeft = groupsLeft - 6 - draft;
                var columns = CardGeometry.Columns(layout, Width, new(12, draft, groups, pin), 0, 0);
                Assert.Equal((0, 18, draftLeft - 6 - 18), (columns.TypeIconLeft, columns.AboveLeft, columns.AboveWidth));
                Assert.Equal((0, Width), (columns.ContentLeft, columns.ContentWidth));
                Assert.True(!facts.IsPinned || columns.PinLeft == pinLeft);
                Assert.True(!facts.HasGroups || columns.GroupsLeft == groupsLeft);
                Assert.True(!facts.HasDraft || columns.UnsavedEditLeft == draftLeft);

                var rows = CardGeometry.Rows(layout, 16, 17, 50, 0, 0);
                Assert.Equal((0, 19, ownLine ? 42 : 22, ownLine ? 92 : 72), (rows.AboveTop, ownLine ? rows.TitleAboveTop : 19, rows.ContentTop, rows.Height));
            }
        }
    }

    // ---- Every arrangement ----

    /// <summary>
    /// Every combination of places for the words, the title and the icons, with content and without: a card is never blank; an
    /// icon shows exactly when its place says so, always where there is a line or a content to stand at; no words are indented for
    /// a type icon that is not there yet; the content follows its circles. A mark the card does not have is laid out like a hidden
    /// one.
    /// </summary>
    [Fact]
    public void EveryArrangement_KeepsEveryRule()
    {
        int layouts = 0;
        foreach (var (rest, held) in EveryPairOfLines.Select(pair => (pair.AtRest, pair.Held)).Distinct())
        {
            foreach (var arrangement in EveryIconPlacing(CardArrangement.AsShipped))
            {
                foreach (var kind in new[] { ClipKind.Text, ClipKind.Image, ClipKind.Color })
                {
                    var facts = new CardFacts(kind, HasDraft: true, HasGroups: true, IsPinned: true, IsCutOff: true);
                    foreach (bool isHeld in new[] { false, true })
                    {
                        layouts++;
                        if (Problem(facts, arrangement, CardLayout.For(facts, arrangement, rest, held, isHeld), rest, isHeld) is { } problem)
                        {
                            Assert.Fail($"{problem}: {facts}, held {isHeld}, {Said(arrangement)}, {rest} > {held}");
                        }
                    }
                }
            }
        }

        Assert.True(layouts > 100_000, $"Only {layouts:N0} layouts were tried.");

        // A card without a mark and one that hides it: one layout.
        var words = new LineFacts(true, false, false, false, true, false);
        foreach (var arrangement in EveryIconPlacing(CardArrangement.AsShipped))
        {
            foreach (var (part, facts) in new[]
            {
                (CardPart.UnsavedEdit, new CardFacts(ClipKind.Text, false, true, true, true)),
                (CardPart.Groups, new CardFacts(ClipKind.Text, true, false, true, true)),
                (CardPart.Pin, new CardFacts(ClipKind.Text, true, true, false, true)),
            })
            {
                var hiding = arrangement with { Places = arrangement.Places.With(part, CardPlace.Hidden) };
                Assert.Equal(
                    CardLayout.For(new CardFacts(ClipKind.Text, true, true, true, true), hiding, words, words, false),
                    CardLayout.For(facts, arrangement, words, words, false));
            }
        }
    }

    /// <summary>
    /// The promise of <i>On hover</i>, in numbers, for every combination of places: when the user comes to a card, the content
    /// keeps its spot and its width, every line and every icon that showed stays where it was, and the card only ever grows at
    /// its end. The words of a line that others join are the one thing that makes room.
    /// </summary>
    /// <remarks>
    /// The preview's measurements (2026-12-24) found four ways to break it: a waiting title that opened a line above the content;
    /// icons beside the text that jumped to a line the mouse brought; a title pushed out of the row it had taken; and group icons
    /// a pin that arrives with the mouse shifted along their line. Each fails here again without its rule.
    /// </remarks>
    [Fact]
    public void UnderTheMouse_NothingThatShowsMoves()
    {
        var facts = new CardFacts(ClipKind.Text, HasDraft: true, HasGroups: true, IsPinned: true, IsCutOff: true);
        int compared = 0;
        foreach (var (rest, held, sides) in EveryPairOfLines)
        {
            foreach (var arrangement in EveryIconPlacing(sides))
            {
                compared++;
                if (Moved(Place(CardLayout.For(facts, arrangement, rest, held, isHeld: false)), Place(CardLayout.For(facts, arrangement, rest, held, isHeld: true))) is { } moved)
                {
                    Assert.Fail($"{moved}: {Said(arrangement)}, {rest} > {held}");
                }
            }
        }

        Assert.True(compared > 100_000, $"Only {compared:N0} cards were compared.");

        static (CardLayout Layout, CardColumns Columns, CardRows Rows) Place(CardLayout layout) =>
            (layout, ColumnsOf(layout), CardGeometry.Rows(layout, 16, 17, 50, 17, 16));

        static string? Moved((CardLayout Layout, CardColumns Columns, CardRows Rows) rest, (CardLayout Layout, CardColumns Columns, CardRows Rows) held)
        {
            if (rest.Layout.HasContent != held.Layout.HasContent
                || (rest.Layout.HasContent && (rest.Rows.ContentTop, rest.Columns.ContentLeft, rest.Columns.ContentWidth) != (held.Rows.ContentTop, held.Columns.ContentLeft, held.Columns.ContentWidth)))
            {
                return "The content moved";
            }

            var (before, now) = (rest.Layout.Lines, held.Layout.Lines);
            foreach (var (line, was, stays, from, to) in new[]
            {
                ("line above", before.HasAbove, now.HasAbove, rest.Rows.AboveTop, held.Rows.AboveTop),
                ("title above", before.TitleAbove, now.TitleAbove, rest.Rows.TitleAboveTop, held.Rows.TitleAboveTop),
                ("title below", before.TitleBelow, now.TitleBelow, rest.Rows.TitleBelowTop, held.Rows.TitleBelowTop),
                ("line below", before.HasBelow, now.HasBelow, rest.Rows.BelowTop, held.Rows.BelowTop),
            })
            {
                if (was && (!stays || from != to))
                {
                    return $"The {line} went from {from} to {(stays ? to : "nowhere")}";
                }
            }

            foreach (var (part, was, now2, from, to) in new[]
            {
                (CardPart.TypeIcon, rest.Layout.TypeIcon, held.Layout.TypeIcon, rest.Columns.TypeIconLeft, held.Columns.TypeIconLeft),
                (CardPart.UnsavedEdit, rest.Layout.UnsavedEdit, held.Layout.UnsavedEdit, rest.Columns.UnsavedEditLeft, held.Columns.UnsavedEditLeft),
                (CardPart.Groups, rest.Layout.Groups, held.Layout.Groups, rest.Columns.GroupsLeft, held.Columns.GroupsLeft),
                (CardPart.Pin, rest.Layout.Pin, held.Layout.Pin, rest.Columns.PinLeft, held.Columns.PinLeft),
            })
            {
                if (was.Shows && (was != now2 || from != to))
                {
                    return $"{part} went from {was} at {from} to {now2} at {to}";
                }
            }

            return held.Rows.Height < rest.Rows.Height ? "The card shrank" : null;
        }
    }

    /// <summary>
    /// On no card do two elements lie on each other: the type icon, the words, those at the edge and the marks of a line follow
    /// each other from left to right inside the card, and so do the icons beside the content and the content.
    /// </summary>
    [Fact]
    public void EveryArrangement_NothingOverlaps()
    {
        var facts = new CardFacts(ClipKind.Text, HasDraft: true, HasGroups: true, IsPinned: true, IsCutOff: true);
        foreach (var (rest, held, sides) in EveryPairOfLines)
        {
            foreach (var arrangement in EveryIconPlacing(sides))
            {
                foreach (bool isHeld in new[] { false, true })
                {
                    var layout = CardLayout.For(facts, arrangement, rest, held, isHeld);
                    if (Overlap(layout, ColumnsOf(layout)) is { } problem)
                    {
                        Assert.Fail($"{problem}: {Said(arrangement)}, held {isHeld}, {rest} > {held}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Every choice of the content's circles, for every kind: each of its parts follows its own; an eye and the dotted line stand
    /// only on content that shows, and only on a text that is cut; an eye that waits comes with the mouse; and a card without
    /// words whose content is hidden shows it whole after all, without what is hidden of its extras.
    /// </summary>
    [Fact]
    public void EveryChoiceOfContent_FollowsItsCircles()
    {
        CardPart[] whole = [CardPart.Text, CardPart.MoreLine, CardPart.Picture, CardPart.Color, CardPart.ColorCode];
        CardPlace[] eyes = [CardPlace.Above, CardPlace.OnHover, CardPlace.Hidden];
        int cards = 0;
        foreach (var facts in EveryCard())
        {
            for (int bits = 0; bits < 1 << whole.Length; bits++)
            {
                var chosen = whole.Where((_, i) => (bits & (1 << i)) != 0).Aggregate(CardPlaces.AsShipped, (all, part) => all.With(part, CardPlace.Hidden));
                foreach (var (textEye, pictureEye) in from text in eyes from picture in eyes select (text, picture))
                {
                    var places = chosen.With(CardPart.TextEye, textEye).With(CardPart.PictureEye, pictureEye);
                    foreach (var (words, isHeld) in new[] { (true, false), (true, true), (false, false), (false, true) })
                    {
                        var lines = new LineFacts(words, false, false, false, false, false);
                        var layout = CardLayout.For(facts, CardArrangement.AsShipped with { Places = places }, lines, lines, isHeld);
                        bool isPicture = facts.Kind == ClipKind.Image, isColor = facts.Kind == ClipKind.Color, isText = !isPicture && !isColor;
                        bool rescued = !words && !(isText ? Shows(CardPart.Text) : isPicture ? Shows(CardPart.Picture) : Shows(CardPart.Color) || Shows(CardPart.ColorCode));
                        bool text2 = isText && (rescued || Shows(CardPart.Text)), picture2 = isPicture && (rescued || Shows(CardPart.Picture));
                        Assert.Equal((text2, picture2), (layout.Text, layout.Picture));
                        Assert.Equal((isColor && (rescued || Shows(CardPart.Color)), isColor && (rescued || Shows(CardPart.ColorCode))), (layout.Color, layout.ColorCode));
                        Assert.Equal((text2 && facts.IsCutOff && Shows(CardPart.MoreLine), text2 && facts.IsCutOff && Now(textEye), picture2 && Now(pictureEye)), (layout.MoreLine, layout.TextEye, layout.PictureEye));
                        Assert.True(words || layout.HasContent);
                        cards++;

                        bool Now(CardPlace place) => place == CardPlace.Above || (place == CardPlace.OnHover && isHeld);
                    }

                    bool Shows(CardPart part) => places.ShowsAtRest(part);
                }
            }
        }

        Assert.Equal(6 * 16 * 32 * 9 * 4, cards);
    }

    /// <summary>
    /// The looks the owner asked for, by name: the app and the time below the content, the pin beside it, or on the title's line
    /// when there is one; nothing but the copy (issue #20), with the marks beside it; the details on hover inside the card, on
    /// one line below; and a card with everything hidden, which keeps its content.
    /// </summary>
    [Fact]
    public void Looks_TheOwnerAskedFor()
    {
        var below = Arranged(CardPlace.Below, CardParts.In(CardPartGroup.Copy));
        var card = Look(ClipKind.Text, below, title: null, pinned: true);
        Assert.Equal((false, true, CardSpot.BelowLine, CardSpot.RightOfContent), (card.Lines.HasAbove, card.Lines.HasBelow, card.TypeIcon.Spot, card.Pin.Spot));
        var titled = Look(ClipKind.Text, below, new CardTitle("Work", null, false), pinned: true);
        Assert.Equal((true, true, CardSpot.BelowLine, CardSpot.AboveLine), (titled.Lines.HasAbove, titled.Lines.HasBelow, titled.TypeIcon.Spot, titled.Pin.Spot));

        var nothing = Arranged(CardPlace.Hidden, CardParts.In(CardPartGroup.Copy));
        var plain = Look(ClipKind.Text, nothing, title: null, pinned: true);
        Assert.Equal((default, true, CardSpot.None, CardSpot.RightOfContent), (plain.Lines, plain.Text, plain.TypeIcon.Spot, plain.Pin.Spot));

        var onHover = Arranged(CardPlace.OnHover, CardParts.In(CardPartGroup.Copy));
        var rest = Look(ClipKind.Image, onHover, title: null, pinned: false);
        var held = Look(ClipKind.Image, onHover, title: null, pinned: false, isHeld: true);
        Assert.Equal((default, CardSpot.None), (rest.Lines, rest.TypeIcon.Spot));
        Assert.Equal((false, true, new CardIcon(CardSpot.BelowLine, false)), (held.Lines.HasAbove, held.Lines.HasBelow, held.TypeIcon));

        var everything = Arranged(CardPlace.Hidden, CardParts.All);
        foreach (var kind in Enum.GetValues<ClipKind>())
        {
            foreach (bool isHeld in new[] { false, true })
            {
                var kept = Look(kind, everything, new CardTitle("Work", null, false), pinned: true, isHeld);
                Assert.Equal((kind is not (ClipKind.Image or ClipKind.Color), kind == ClipKind.Image, kind == ClipKind.Color, kind == ClipKind.Color), (kept.Text, kept.Picture, kept.Color, kept.ColorCode));
                Assert.Equal((default, default, default, false, false), (kept.Pin, kept.TypeIcon, kept.Lines, kept.TextEye, kept.PictureEye));
            }
        }

        Assert.Throws<ArgumentNullException>(() => CardLayout.For(default, null!, default, default, false));
        Assert.Throws<ArgumentNullException>(() => LineFacts.Of(null!));

        static CardLayout Look(ClipKind kind, CardArrangement arrangement, CardTitle? title, bool pinned, bool isHeld = false) => CardLayout.For(
            new CardFacts(kind, false, false, pinned, false),
            arrangement,
            LineFacts.Of(CardCaption.Compose(title, Pieces, arrangement, held: false, UiText.English)),
            LineFacts.Of(CardCaption.Compose(title, Pieces, arrangement, held: true, UiText.English)),
            isHeld);
    }

    /// <summary>
    /// Words against the right edge, and a split line's time, end at the card's very edge when no mark stands there; from the left
    /// the words keep the room of the old grid; and a card too narrow for what it holds gives it no room instead of a negative
    /// one.
    /// </summary>
    [Fact]
    public void Sides_ReachTheEdge()
    {
        foreach (var side in Enum.GetValues<LineSide>())
        {
            foreach (bool below in new[] { false, true })
            {
                var arrangement = Arranged(below ? CardPlace.Below : CardPlace.Above, CardParts.In(CardPartGroup.Copy)) with { AboveSide = side, BelowSide = side };
                var lines = LineFacts.Of(CardCaption.Compose(null, Pieces, arrangement, held: false, UiText.English));
                Assert.Equal((below, !below), (lines.HasBelow, lines.HasAbove));
                Assert.Equal(side == LineSide.Split, below ? lines.BelowEdge : lines.AboveEdge);

                var layout = CardLayout.For(new CardFacts(ClipKind.Text, false, false, false, false), arrangement, lines, lines, false);
                Assert.Equal((below ? LineSide.Left : side, below ? side : LineSide.Left), (layout.AboveSide, layout.BelowSide));
                var columns = ColumnsOf(layout);
                var (end, edgeEnd) = below ? (columns.BelowLeft + columns.BelowWidth, columns.BelowEdgeLeft + BelowEdge) : (columns.AboveLeft + columns.AboveWidth, columns.AboveEdgeLeft + AboveEdge);
                Assert.Equal(side switch { LineSide.Left => Width - 18, LineSide.Right => Width, _ => Width - (below ? BelowEdge : AboveEdge) - CardGeometry.EdgeGap }, end);
                Assert.True(side != LineSide.Split || edgeEnd == Width);

                var narrow = CardGeometry.Columns(layout, 20, Icons, layout.Lines.AboveEdge ? AboveEdge : 0, layout.Lines.BelowEdge ? BelowEdge : 0);
                Assert.All(new[] { narrow.AboveWidth, narrow.BelowWidth, narrow.ContentWidth, narrow.AboveEdgeLeft, narrow.BelowEdgeLeft }, room => Assert.True(room >= 0));
            }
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
        Assert.True(drawn.Length >= 18, $"Only {drawn.Length} elements found: the test no longer reads the card template.");
        foreach (var element in drawn)
        {
            Assert.True(element.AncestorsAndSelf().TakeWhile(e => e != root).Any(e => LookOf(e) is not null),
                $"<{element.Name.LocalName}> on the card has no part: no circle in Settings places it.");
        }

        Assert.Equal(LookVisibilities().Order(), root.Descendants().Select(LookOf).OfType<string>().Order());
    }

    /// <summary>
    /// The card panel places its children by their role: every child has one, and each role is there, the content's once per kind of
    /// content. A child without one would be laid over the whole card.
    /// </summary>
    [Fact]
    public void Templates_EveryElementHasItsRole()
    {
        foreach (var root in new[] { CardTemplate(), SampleTemplate() })
        {
            var roles = root.Elements().Where(element => !element.Name.LocalName.Contains('.')).Select(RoleOf).ToArray();
            Assert.All(roles, role => Assert.NotNull(role));
            Assert.Equal(PanelRoles().Order(), roles.OfType<string>().Distinct().Order());
            Assert.Equal(3, roles.Count(role => role == "Content"));
            Assert.All(roles.Where(role => role != "Content").GroupBy(role => role), role => Assert.Single(role));
        }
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

    // ---- Every combination ----

    /// <summary>Every card there can be, by its facts.</summary>
    /// <returns>Six kinds, and each of the four facts true or false.</returns>
    private static IEnumerable<CardFacts> EveryCard() =>
        from kind in Enum.GetValues<ClipKind>()
        from bits in Enumerable.Range(0, 1 << 4)
        select new CardFacts(kind, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0);

    /// <summary>Composes <see cref="EveryPairOfLines"/>.</summary>
    /// <returns>The pairs, each with an arrangement that has their sides and is otherwise as cards ship.</returns>
    private static IReadOnlyList<(LineFacts AtRest, LineFacts Held, CardArrangement Sides)> ComposeEveryPairOfLines()
    {
        CardTitle?[] titles = [null, .. Enum.GetValues<TitlePlace>().Select(place => new CardTitle("Work", place, false))];
        var pairs = new HashSet<(LineFacts, LineFacts, CardArrangement)>();
        foreach (var (above, below) in from above in Enum.GetValues<LineSide>() from below in Enum.GetValues<LineSide>() select (above, below))
        {
            var sides = CardArrangement.AsShipped with { AboveSide = above, BelowSide = below };
            for (int code = 0; code < 1 << (2 * Pieces.Length); code++)
            {
                var words = PlacesOf(Pieces.Select(piece => piece.Part).ToArray(), code, CardPlaces.AsShipped);
                foreach (var title in titles)
                {
                    foreach (var titlePlace in title is null ? [CardPlace.Above] : new[] { CardPlace.Above, CardPlace.OnHover })
                    {
                        var arrangement = sides with { Places = words.With(CardPart.Title, titlePlace) };
                        pairs.Add((
                            LineFacts.Of(CardCaption.Compose(title, Pieces, arrangement, held: false, UiText.English)),
                            LineFacts.Of(CardCaption.Compose(title, Pieces, arrangement, held: true, UiText.English)),
                            sides));
                    }
                }
            }
        }

        return [.. pairs];
    }

    /// <summary>Every choice of places for the four icons, with the content shown and hidden.</summary>
    /// <param name="sides">The arrangement whose sides they get.</param>
    /// <returns>Two times 256 arrangements.</returns>
    private static IEnumerable<CardArrangement> EveryIconPlacing(CardArrangement sides)
    {
        CardPart[] content = [CardPart.Text, CardPart.Picture, CardPart.Color, CardPart.ColorCode];
        foreach (var shown in new[] { CardPlace.Above, CardPlace.Hidden })
        {
            var places = content.Aggregate(CardPlaces.AsShipped, (all, part) => all.With(part, shown));
            for (int code = 0; code < 1 << (2 * IconParts.Length); code++)
            {
                yield return sides with { Places = PlacesOf(IconParts, code, places) };
            }
        }
    }

    /// <summary>Gives each of some parts a place out of a number.</summary>
    /// <param name="parts">The parts.</param>
    /// <param name="code">Two bits per part, its place.</param>
    /// <param name="others">Where every other part stands.</param>
    /// <returns>The places.</returns>
    private static CardPlaces PlacesOf(CardPart[] parts, int code, CardPlaces others)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            others = others.With(parts[i], (CardPlace)((code >> (2 * i)) & 3));
        }

        return others;
    }

    /// <summary>An arrangement with some parts elsewhere, and everything else as it ships.</summary>
    /// <param name="place">Their place.</param>
    /// <param name="parts">The parts.</param>
    /// <returns>The arrangement.</returns>
    private static CardArrangement Arranged(CardPlace place, IEnumerable<CardPart> parts) =>
        CardArrangement.AsShipped with { Places = parts.Aggregate(CardPlaces.AsShipped, (all, part) => all.With(part, place)) };

    /// <summary>A layout's columns, with the tests' widths.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>Where each element goes from left to right.</returns>
    private static CardColumns ColumnsOf(CardLayout layout) =>
        CardGeometry.Columns(layout, Width, Icons, layout.Lines.AboveEdge ? AboveEdge : 0, layout.Lines.BelowEdge ? BelowEdge : 0);

    /// <summary>An arrangement in words, for a failure's message.</summary>
    /// <param name="arrangement">The arrangement.</param>
    /// <returns>Its lists and its sides.</returns>
    private static string Said(CardArrangement arrangement) =>
        string.Join(", ", new[] { CardPlace.Below, CardPlace.OnHover, CardPlace.Hidden }.Select(place => $"{place} [{string.Join(' ', arrangement.Places.NamesAt(place))}]"))
        + $", sides {arrangement.AboveSide} and {arrangement.BelowSide}";

    /// <summary>What is wrong with a card's layout, or <see langword="null"/>: the rules <see cref="EveryArrangement_KeepsEveryRule"/> names.</summary>
    /// <param name="facts">The card; it has every mark.</param>
    /// <param name="arrangement">The places.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="rest">The card's lines at rest.</param>
    /// <param name="isHeld">Whether the user is on the card.</param>
    /// <returns>The first broken rule, in words.</returns>
    private static string? Problem(CardFacts facts, CardArrangement arrangement, CardLayout layout, LineFacts rest, bool isHeld)
    {
        var places = arrangement.Places;
        if (!layout.HasContent && !rest.HasAbove && !rest.HasBelow)
        {
            return "The card is blank at rest";
        }

        foreach (var (part, icon) in new[]
        {
            (CardPart.TypeIcon, layout.TypeIcon), (CardPart.UnsavedEdit, layout.UnsavedEdit), (CardPart.Groups, layout.Groups), (CardPart.Pin, layout.Pin),
        })
        {
            bool waits = places.Of(part) == CardPlace.OnHover;
            if (icon.Shows != (places.ShowsAtRest(part) || (isHeld && waits)) || (icon.Waits && (isHeld || !waits)))
            {
                return $"{part} does not follow its circle ({icon})";
            }

            bool stands = icon.Spot switch
            {
                CardSpot.None => true,
                CardSpot.AboveLine => layout.Lines.HasAbove,
                CardSpot.BelowLine => layout.Lines.HasBelow,
                CardSpot.LeftOfContent => layout.HasContent && part == CardPart.TypeIcon && !waits,
                _ => layout.HasContent,
            };
            if (!stands)
            {
                return $"{part} stands where nothing is ({icon.Spot})";
            }

            if (part == CardPart.TypeIcon && icon.Waits && icon.Spot is CardSpot.AboveLine or CardSpot.BelowLine)
            {
                return "The words are indented for a type icon nobody sees";
            }

            // On its own side, wherever that side has words.
            if (places.Of(part) is CardPlace.Above && rest.HasAbove && icon.Spot != CardSpot.AboveLine
                || places.Of(part) is CardPlace.Below && rest.HasBelow && icon.Spot != CardSpot.BelowLine)
            {
                return $"{part} left its side ({icon.Spot})";
            }
        }

        // Without words at rest and with no content chosen, the content comes back whole; else it follows its circles.
        bool isPicture = facts.Kind == ClipKind.Image, isColor = facts.Kind == ClipKind.Color, isText = !isPicture && !isColor;
        bool shows = places.ShowsAtRest(CardPart.Text) || (!rest.HasAbove && !rest.HasBelow);
        return (layout.Text, layout.Picture, layout.Color, layout.ColorCode) == (isText && shows, isPicture && shows, isColor && shows, isColor && shows)
            ? null : "The content does not follow its circles";
    }

    /// <summary>What lies on what in a layout, or <see langword="null"/>: see <see cref="EveryArrangement_NothingOverlaps"/>.</summary>
    /// <param name="layout">The layout; the card has every mark.</param>
    /// <param name="columns">Its columns.</param>
    /// <returns>The first overlap, in words.</returns>
    private static string? Overlap(CardLayout layout, CardColumns columns)
    {
        foreach (var (spot, isThere, left, width, edgeLeft, edge) in new[]
        {
            (CardSpot.AboveLine, layout.Lines.HasAbove, columns.AboveLeft, columns.AboveWidth, columns.AboveEdgeLeft, layout.Lines.AboveEdge ? AboveEdge : 0),
            (CardSpot.BelowLine, layout.Lines.HasBelow, columns.BelowLeft, columns.BelowWidth, columns.BelowEdgeLeft, layout.Lines.BelowEdge ? BelowEdge : 0),
            (CardSpot.RightOfContent, layout.HasContent, columns.ContentLeft, columns.ContentWidth, 0, 0),
        })
        {
            if (!isThere)
            {
                continue;
            }

            bool isContent = spot == CardSpot.RightOfContent;
            bool iconFirst = layout.TypeIcon.Spot == (isContent ? CardSpot.LeftOfContent : spot);
            if (width <= 0 || left < (iconFirst ? Icons.TypeIcon + CardGeometry.Gap : 0) || (iconFirst && columns.TypeIconLeft != 0))
            {
                return $"No room for what stands at {spot}";
            }

            double end = left + width;
            if (edge > 0)
            {
                if (edgeLeft < end + CardGeometry.EdgeGap)
                {
                    return $"The words at the edge of {spot} touch the others";
                }

                end = edgeLeft + edge;
            }

            foreach (var (icon, at, iconWidth) in new[]
            {
                (isContent ? layout.TypeIcon : default, columns.TypeIconLeft, Icons.TypeIcon), (layout.UnsavedEdit, columns.UnsavedEditLeft, Icons.UnsavedEdit),
                (layout.Groups, columns.GroupsLeft, Icons.Groups), (layout.Pin, columns.PinLeft, Icons.Pin),
            })
            {
                if (icon.Spot != spot)
                {
                    continue;
                }

                if (at < end + CardGeometry.Gap)
                {
                    return $"An icon at {spot} touches what stands before it";
                }

                end = at + iconWidth;
            }

            if (end > Width)
            {
                return $"What stands at {spot} reaches past the card";
            }
        }

        return null;
    }

    // ---- Reading the app's XAML ----

    /// <summary>The panel's card template: the card panel at the root of the item template of its list.</summary>
    /// <returns>The element.</returns>
    private static XElement CardTemplate() => XDocument.Load(AppFile("Views", "ClipboardFlyout.xaml")).Descendants()
        .Single(e => e.Name.LocalName == "ListView.ItemTemplate").Elements().Single().Elements().Single(e => e.Name.LocalName == "CardPanel");

    /// <summary>The sample cards' template: its card panel.</summary>
    /// <returns>The element.</returns>
    private static XElement SampleTemplate()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(AppFile("Controls", "SampleCard.xaml")).Descendants()
            .Single(e => e.Attribute(x + "Key")?.Value == "SampleTemplate").Descendants().Single(e => e.Name.LocalName == "CardPanel");
    }

    /// <summary>The look an element's visibility is bound to: "Pin" for <c>{x:Bind Look.Pin, Mode=OneWay}</c>.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The look's property, or <see langword="null"/>.</returns>
    private static string? LookOf(XElement element) =>
        element.Attribute("Visibility") is { } visibility && Regex.Match(visibility.Value, @"^\{x:Bind Look\.(\w+), Mode=OneWay\}$") is { Success: true } match
            ? match.Groups[1].Value
            : null;

    /// <summary>The role the card panel places an element by.</summary>
    /// <param name="element">A child of the card panel.</param>
    /// <returns>The role's name, or <see langword="null"/>.</returns>
    private static string? RoleOf(XElement element) => element.Attributes().SingleOrDefault(attribute => attribute.Name.LocalName == "CardPanel.Role")?.Value;

    /// <summary>Every visibility the app's look has (<c>CardLook</c>, read from its source: the app is not referenced here).</summary>
    /// <returns>The property names.</returns>
    private static string[] LookVisibilities() => Regex
        .Matches(File.ReadAllText(AppFile("ViewModels", "CardLook.cs")), @"public Visibility (\w+) \{ get; \}")
        .Select(match => match.Groups[1].Value)
        .ToArray();

    /// <summary>Every role the app's card panel knows (<c>CardRole</c>, read from its source).</summary>
    /// <returns>The member names, without the first, which stands for none.</returns>
    private static string[] PanelRoles()
    {
        var members = Regex.Match(File.ReadAllText(AppFile("Controls", "CardPanel.cs")), @"public enum CardRole\s*\{(.*?)\n\}", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(members, @"^    (\w+),", RegexOptions.Multiline).Select(match => match.Groups[1].Value).Skip(1).ToArray();
    }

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
