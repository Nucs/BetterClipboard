using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for <see cref="UpdateTipNotes"/>: the part of a release's notes the panel's update tip shows under "What is new"
/// (CLAUDE.md §2.30) — the language line, then the notes from their first lead-in up to the downloads table.
/// </summary>
public sealed class UpdateTipNotesTests
{
    /// <summary>The release page of the sample release, as GitHub's API names it.</summary>
    private static readonly Uri ReleasePage = new("https://github.com/Nucs/BetterClipboard/releases/tag/v9.9.9");

    /// <summary>The Chinese page of the sample release.</summary>
    private static readonly Uri ChinesePage = new("https://github.com/Nucs/BetterClipboard/blob/v9.9.9/docs/release-notes/9.9.9/zh-Hans.md");

    /// <summary>The downloads table, as every release since 0.2.12 ends with it: each name links its asset.</summary>
    private const string DownloadsTable =
        "| Download | For |\n" +
        "|---|---|\n" +
        "| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | Windows 10 and 11 |\n" +
        "| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v9.9.9/BetterClipboard-9.9.9-win-x64.zip) | Portable |";

    /// <summary>The English part of the sample: language line, title, install command, two lead-ins with a content table between, the downloads table and the note after it.</summary>
    private static readonly string EnglishPart = string.Join('\n',
        $"**ENG** / [简体中文]({ChinesePage})",
        string.Empty,
        "BetterClipboard 9.9.9",
        string.Empty,
        "```powershell",
        "irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex",
        "```",
        string.Empty,
        "**Titles come first.** A search whose words are in a card's title lists the titled cards alone.",
        string.Empty,
        "| Before | After |",
        "|---|---|",
        "| texts | titles |",
        string.Empty,
        "**Fixed**",
        "- A thing that was broken.",
        string.Empty,
        DownloadsTable,
        string.Empty,
        "Not code-signed yet: Windows may warn the first time.");

    /// <summary>The Chinese translation: its own language line first, then the notes and the same downloads table.</summary>
    private static readonly string ChinesePart = string.Join('\n',
        $"[ENG]({ReleasePage}) / **简体中文**",
        string.Empty,
        "BetterClipboard 9.9.9",
        string.Empty,
        "```powershell",
        "irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex",
        "```",
        string.Empty,
        "**标题优先。** 搜索词出现在卡片标题中时，只列出这些卡片。",
        string.Empty,
        "**修复**",
        "- 修好了一处问题。",
        string.Empty,
        DownloadsTable,
        string.Empty,
        "尚未进行代码签名。");

    /// <summary>The whole sample body, as the release job composes it.</summary>
    private static readonly string Body = EnglishPart + "\n\n<!-- release-notes zh-Hans\n" + ChinesePart + "\n-->\n";

    /// <summary>The index of the first paragraph whose text starts with the given words.</summary>
    /// <param name="blocks">The parsed notes.</param>
    /// <param name="start">The words.</param>
    /// <returns>The index; -1 when none.</returns>
    private static int IndexOfParagraph(IReadOnlyList<MarkdownBlock> blocks, string start) =>
        blocks.ToList().FindIndex(b => b is MarkdownParagraph p && string.Concat(p.Inlines.Select(i => i.Text)).StartsWith(start, StringComparison.Ordinal));

    /// <summary>
    /// The English notes keep their language line, then start at the first lead-in and stop before the downloads table:
    /// no title, no install command, no table of assets, no note after it; a table that is part of the notes stays.
    /// </summary>
    [Fact]
    public void English_KeepsTheLanguageLine_ThenTheLeadInsUpToTheDownloads()
    {
        var variants = ReleaseNotesLanguages.Split(Body);
        var all = MarkdownParser.Parse(ReleaseNotesLanguages.TextFor(variants, "en"));
        var selected = UpdateTipNotes.Select(all, variants, ReleasePage);

        int leadIn = IndexOfParagraph(all, "Titles come first.");
        int downloads = all.ToList().FindLastIndex(b => b is MarkdownTable table && UpdateTipNotes.LinksReleaseAsset(table));
        Assert.True(leadIn > 0 && downloads > leadIn);
        Assert.Equal([all[0], .. all.Skip(leadIn).Take(downloads - leadIn)], selected);

        Assert.DoesNotContain(selected, b => b is MarkdownCodeBlock);
        Assert.Equal(-1, IndexOfParagraph(selected, "BetterClipboard 9.9.9"));
        Assert.Equal(-1, IndexOfParagraph(selected, "Not code-signed"));
        Assert.Single(selected, b => b is MarkdownTable);
        Assert.Contains(selected, b => b is MarkdownListItem);
    }

    /// <summary>The Chinese notes the same way: their own language line (whose first run is a link, not bold) stays first.</summary>
    [Fact]
    public void Chinese_KeepsItsOwnLanguageLine()
    {
        var variants = ReleaseNotesLanguages.Split(Body);
        var all = MarkdownParser.Parse(ReleaseNotesLanguages.TextFor(variants, "zh-Hans"));
        var selected = UpdateTipNotes.Select(all, variants, ReleasePage);

        int leadIn = IndexOfParagraph(all, "标题优先。");
        Assert.Equal(all[0], selected[0]);
        Assert.Equal(all[leadIn], selected[1]);
        Assert.Equal("修复", Assert.IsType<MarkdownParagraph>(selected[2]).Inlines[0].Text);
        Assert.IsType<MarkdownListItem>(selected[3]);
        Assert.Equal(4, selected.Count);
    }

    /// <summary>
    /// Notes without translations have no language line: their bold first lead-in is where they start. A rule and a
    /// footer after the downloads table (older pages carry one) go with it.
    /// </summary>
    [Fact]
    public void WithoutTranslations_StartsAtTheFirstLeadIn_AndDropsTheFooter()
    {
        string notes = string.Join('\n',
            "BetterClipboard 9.9.9",
            string.Empty,
            "```powershell",
            "irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex",
            "```",
            string.Empty,
            "**A new tab.** It lists what you asked for.",
            string.Empty,
            DownloadsTable,
            string.Empty,
            "---",
            string.Empty,
            "**Code signing policy:** see the README.");
        var variants = ReleaseNotesLanguages.Split(notes);
        Assert.False(variants.HasTranslations);

        var all = MarkdownParser.Parse(notes);
        var selected = UpdateTipNotes.Select(all, variants, ReleasePage);
        Assert.Equal([all[IndexOfParagraph(all, "A new tab.")]], selected);
    }

    /// <summary>Notes without a lead-in or a downloads table are drawn whole: nothing is taken that the rules cannot place.</summary>
    [Fact]
    public void WithNothingToPlace_ReturnsTheSameList()
    {
        var variants = ReleaseNotesLanguages.Split("Just a paragraph.\n\n- an item");
        var all = MarkdownParser.Parse("Just a paragraph.\n\n- an item");
        Assert.Same(all, UpdateTipNotes.Select(all, variants, ReleasePage));

        var empty = MarkdownParser.Parse(string.Empty);
        Assert.Empty(UpdateTipNotes.Select(empty, ReleaseNotesLanguages.Split(string.Empty), null));
    }

    /// <summary>Without a downloads table the notes keep their end, from the first lead-in on.</summary>
    [Fact]
    public void WithoutADownloadsTable_KeepsTheEnd()
    {
        const string notes = "Intro line.\n\n**Lead.** Some text.\n\nA closing line.";
        var all = MarkdownParser.Parse(notes);
        var selected = UpdateTipNotes.Select(all, ReleaseNotesLanguages.Split(notes), ReleasePage);
        Assert.Equal([all[1], all[2]], selected);
    }

    /// <summary>
    /// A link to a translation after the first lead-in is an ordinary link of the notes, not their language line: it stays
    /// in place, and no line is moved to the top.
    /// </summary>
    [Fact]
    public void ALinkToATranslationFurtherDown_StaysInPlace()
    {
        string english = string.Join('\n',
            "BetterClipboard 9.9.9",
            string.Empty,
            "**Lead.** The notes in Chinese:",
            string.Empty,
            $"[简体中文]({ChinesePage})");
        string body = english + "\n\n<!-- release-notes zh-Hans\n" + ChinesePart + "\n-->\n";
        var variants = ReleaseNotesLanguages.Split(body);
        var all = MarkdownParser.Parse(ReleaseNotesLanguages.TextFor(variants, "en"));
        var selected = UpdateTipNotes.Select(all, variants, ReleasePage);
        Assert.Equal([all[1], all[2]], selected);
    }

    /// <summary>What counts as a lead-in: a paragraph or list item whose first run that is not white space is bold.</summary>
    [Fact]
    public void IsLeadIn_NeedsABoldFirstRun()
    {
        Assert.True(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("Fixed", MarkdownStyle.Bold)])));
        Assert.True(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("  "), new MarkdownInline("Lead.", MarkdownStyle.Bold), new MarkdownInline(" text")])));
        Assert.True(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("Both", MarkdownStyle.Bold | MarkdownStyle.Italic)])));
        Assert.True(UpdateTipNotes.IsLeadIn(new MarkdownListItem(0, "-", [new MarkdownInline("Item", MarkdownStyle.Bold)])));

        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("Plain "), new MarkdownInline("bold", MarkdownStyle.Bold)])));
        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("Italic", MarkdownStyle.Italic)])));
        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownHeading(2, [new MarkdownInline("Heading", MarkdownStyle.Bold)])));
        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownCodeBlock("**x**")));
        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([])));
        Assert.False(UpdateTipNotes.IsLeadIn(new MarkdownParagraph([new MarkdownInline("   ")])));
        Assert.Throws<ArgumentNullException>(() => UpdateTipNotes.IsLeadIn(null!));
    }

    /// <summary>A table is the downloads table only when a cell links a release asset; links elsewhere, and no links, are content.</summary>
    [Fact]
    public void LinksReleaseAsset_LooksForAnAssetLink()
    {
        static MarkdownTable Table(params MarkdownInline[] cell) =>
            new([new MarkdownTableRow([[new MarkdownInline("Name")], cell])]);

        Assert.True(UpdateTipNotes.LinksReleaseAsset(Table(new MarkdownInline("zip", Link: new Uri("https://github.com/Nucs/BetterClipboard/releases/download/v9.9.9/a.zip")))));
        Assert.True(UpdateTipNotes.LinksReleaseAsset(Table(new MarkdownInline("zip", Link: new Uri("https://github.com/Nucs/BetterClipboard/RELEASES/DOWNLOAD/v9.9.9/a.zip")))));
        Assert.False(UpdateTipNotes.LinksReleaseAsset(Table(new MarkdownInline("page", Link: new Uri("https://github.com/Nucs/BetterClipboard/releases/tag/v9.9.9")))));
        Assert.False(UpdateTipNotes.LinksReleaseAsset(Table(new MarkdownInline("plain text"))));
        Assert.Throws<ArgumentNullException>(() => UpdateTipNotes.LinksReleaseAsset(null!));
    }

    /// <summary>The arguments that must be given are checked.</summary>
    [Fact]
    public void Select_ChecksItsArguments()
    {
        var variants = ReleaseNotesLanguages.Split(Body);
        Assert.Throws<ArgumentNullException>(() => UpdateTipNotes.Select(null!, variants, ReleasePage));
        Assert.Throws<ArgumentNullException>(() => UpdateTipNotes.Select([], null!, ReleasePage));
    }
}

/// <summary>
/// Tests for <see cref="UpdateTipLayout"/>: on which side of its button the update tip opens, and how tall its notes box
/// may grow there (CLAUDE.md §2.30).
/// </summary>
public sealed class UpdateTipLayoutTests
{
    /// <summary>A collapsed body as tall as the English tip measures: title, one line under it, the buttons in one row.</summary>
    private const double Body = 130;

    /// <summary>The room around a header button of 36 by 32 DIPs, the panel's center to its left.</summary>
    /// <param name="above">Room above the button.</param>
    /// <param name="below">Room below it.</param>
    /// <param name="left">Room left of it.</param>
    /// <param name="right">Room right of it.</param>
    /// <param name="panelLeft">Whether the panel's center lies left of the button.</param>
    /// <returns>The room.</returns>
    private static UpdateTipRoom Room(double above = 800, double below = 300, double left = 1200, double right = 100, bool panelLeft = true) =>
        new(above, below, left, right, 36, 32, panelLeft);

    /// <summary>The geometry the app relies on adds up: the tip's widths and the notes box's limits.</summary>
    [Fact]
    public void Geometry_AddsUp()
    {
        Assert.Equal(400d, UpdateTipLayout.BodyWidthDip);
        Assert.Equal(374d, UpdateTipLayout.ContentWidthDip);
        Assert.Equal(346d, UpdateTipLayout.TitleWidthDip);
        Assert.True(UpdateTipLayout.NotesMinDip < UpdateTipLayout.NotesMaxDip);
        Assert.True(UpdateTipLayout.TailInsetDip > UpdateTipLayout.EdgeDip);
    }

    /// <summary>
    /// The rooms above the button of <see cref="Above_WhenTheLeastUnfoldedTipFits"/> and the notes box each gives: room for
    /// the full box, less room, and exactly the least.
    /// </summary>
    public static TheoryData<double, double> RoomsAbove => new()
    {
        { 800, 260 },
        { 500, 260 },
        // 300 - 8 (the tail's band) - 4 (the margin) - 130 (the body) - 23 (the notes' frame) = 135.
        { 300, 135 },
        // Exactly the least: 285 - 12 = 273 = 130 + 23 + 120.
        { 285, 120 },
    };

    /// <summary>With room above for the body and the least notes box, the tip opens above, and the notes take the room up to their full height.</summary>
    /// <param name="above">Room above the button.</param>
    /// <param name="notes">The notes box's height.</param>
    [Theory]
    [MemberData(nameof(RoomsAbove))]
    public void Above_WhenTheLeastUnfoldedTipFits(double above, double notes)
    {
        var placement = UpdateTipLayout.Choose(Room(above: above), Body);
        Assert.Equal(UpdateTipSide.TopLeft, placement.Side);
        Assert.Equal(notes, placement.NotesHeightDip);
        Assert.False(placement.OpensDownward);
    }

    /// <summary>
    /// One DIP short above: left of the button, hanging down over the list, when the room left of it holds the body;
    /// the notes take the room below the tail.
    /// </summary>
    [Fact]
    public void NoRoomAbove_OpensLeftAndDown()
    {
        var placement = UpdateTipLayout.Choose(Room(above: 284, below: 600), Body);
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.LeftBottom, 260), placement);
        Assert.True(placement.OpensDownward);

        // The body's top lies 18 DIPs above the button's center: 250 below the button + 16 + 18 - 4 = 280 for the body.
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.LeftBottom, 127), UpdateTipLayout.Choose(Room(above: 0, below: 250), Body));
    }

    /// <summary>
    /// Beside the button needs the body's width there (400 + the tail's band of 8 + the margin of 4 = 412): left first;
    /// one DIP short on the left, right of the button; one DIP short on both sides, below the button.
    /// </summary>
    [Fact]
    public void Beside_NeedsTheBodysWidth_LeftFirst()
    {
        Assert.Equal(UpdateTipSide.LeftBottom, UpdateTipLayout.Choose(Room(above: 0, below: 600, left: 412, right: 1000), Body).Side);

        var right = UpdateTipLayout.Choose(Room(above: 0, below: 600, left: 411, right: 412), Body);
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.RightBottom, 260), right);
        Assert.True(right.OpensDownward);

        var below = UpdateTipLayout.Choose(Room(above: 0, below: 600, left: 411, right: 411), Body);
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.BottomLeft, 260), below);
        Assert.True(below.OpensDownward);
    }

    /// <summary>
    /// The live check's case (2026-12-10): a panel in the top-left corner of a 1920 by 1032 work area, its update button
    /// 238 DIPs from the left edge and 19 from the top: right of the button, hanging down, with the full notes box (the
    /// first build opened it below the button, over the search box).
    /// </summary>
    [Fact]
    public void PanelInTheTopLeftCorner_OpensRightOfTheButton()
    {
        var room = new UpdateTipRoom(AboveDip: 19, BelowDip: 981, LeftDip: 238, RightDip: 1648, TargetWidthDip: 34, TargetHeightDip: 32, PanelCenterIsLeft: true);
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.RightBottom, 260), UpdateTipLayout.Choose(room, Body));
    }

    /// <summary>
    /// Beside the button also needs the room down from the tail for the least unfolded body; without it the tip does not
    /// go right of the button either, but below it, or to the side with more room.
    /// </summary>
    [Fact]
    public void Beside_NeedsTheRoomDownFromTheTail()
    {
        // Down from the tail: 120 + 16 + 18 - 4 = 150, less than 130 + 23 + 120 = 273.
        var placement = UpdateTipLayout.Choose(Room(above: 100, below: 120, left: 100, right: 1600), Body);
        Assert.NotEqual(UpdateTipSide.RightBottom, placement.Side);
        Assert.NotEqual(UpdateTipSide.LeftBottom, placement.Side);
        Assert.Equal(UpdateTipLayout.NotesMinDip, placement.NotesHeightDip);
    }

    /// <summary>Nowhere holds the least notes box: the side with more room, with the least notes box.</summary>
    [Fact]
    public void NothingFits_TakesTheLargerSide()
    {
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.TopLeft, 120), UpdateTipLayout.Choose(Room(above: 150, below: 100, left: 1000), Body));
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.BottomLeft, 120), UpdateTipLayout.Choose(Room(above: 100, below: 150, left: 300), Body));
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.TopLeft, 120), UpdateTipLayout.Choose(Room(above: 100, below: 100, left: 300), Body));
    }

    /// <summary>
    /// The rooms beside the button of <see cref="AlongTheRow_TowardThePanelFirst"/> and the side each takes: every way the
    /// rule can go, each at its edge.
    /// </summary>
    public static TheoryData<double, double, bool, UpdateTipSide> RoomsAlongTheRow => new()
    {
        // Exactly enough: 368 + 18 = 386 left, 4 + 18 = 22 right.
        { 368, 4, true, UpdateTipSide.TopLeft },
        // A DIP short leftward: centered, 204 each way.
        { 367, 186, true, UpdateTipSide.Top },
        // Not centered either, and too little rightward: the side with more room.
        { 367, 185, true, UpdateTipSide.TopLeft },
        // Neither leftward nor centered: rightward.
        { 82, 1000, true, UpdateTipSide.TopRight },
        // The panel lies right: rightward first.
        { 1000, 1000, false, UpdateTipSide.TopRight },
        // No room rightward or centered: leftward.
        { 1000, 100, false, UpdateTipSide.TopLeft },
        // A screen too narrow: the side with more room (a tie: leftward).
        { 50, 50, true, UpdateTipSide.TopLeft },
        { 40, 60, true, UpdateTipSide.TopRight },
    };

    /// <summary>
    /// Along the row the tip extends toward the panel's center when that side has the width, else it centers on the
    /// button, else it extends the other way; when nothing has the width, toward the side with more room.
    /// </summary>
    /// <param name="left">Room left of the button.</param>
    /// <param name="right">Room right of it.</param>
    /// <param name="panelLeft">Whether the panel's center lies left of the button.</param>
    /// <param name="side">The side expected.</param>
    [Theory]
    [MemberData(nameof(RoomsAlongTheRow))]
    public void AlongTheRow_TowardThePanelFirst(double left, double right, bool panelLeft, UpdateTipSide side)
    {
        Assert.Equal(side, UpdateTipLayout.Choose(Room(left: left, right: right, panelLeft: panelLeft), Body).Side);
    }

    /// <summary>
    /// Below the button (too little room beside it on either side for the body: less than 412) the row follows the same
    /// rule.
    /// </summary>
    [Fact]
    public void BelowTheButton_TheRowFollowsTheSameRule()
    {
        Assert.Equal(UpdateTipSide.Bottom, UpdateTipLayout.Choose(Room(above: 0, below: 900, left: 300, right: 300), Body).Side);
        Assert.Equal(UpdateTipSide.BottomRight, UpdateTipLayout.Choose(Room(above: 0, below: 900, left: 100, right: 400), Body).Side);
    }

    /// <summary>Measurements that are not finite count as no room instead of poisoning the result.</summary>
    [Fact]
    public void ValuesThatAreNotFinite_CountAsNoRoom()
    {
        var nothing = new UpdateTipRoom(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, true);
        Assert.Equal(new UpdateTipPlacement(UpdateTipSide.TopLeft, UpdateTipLayout.NotesMinDip), UpdateTipLayout.Choose(nothing, double.NaN));
        Assert.Equal(UpdateTipSide.LeftBottom, UpdateTipLayout.Choose(Room(above: double.PositiveInfinity, below: 600), Body).Side);
        Assert.Equal(UpdateTipSide.TopLeft, UpdateTipLayout.Choose(Room(), double.NegativeInfinity).Side);
    }

    /// <summary>Which sides hang down from the tail (their notes unfold below the buttons) and which grow up from it.</summary>
    [Fact]
    public void OpensDownward_ForTheSidesBelowTheTail()
    {
        foreach (var side in Enum.GetValues<UpdateTipSide>())
        {
            bool down = side is UpdateTipSide.LeftBottom or UpdateTipSide.RightBottom or UpdateTipSide.Bottom or UpdateTipSide.BottomLeft or UpdateTipSide.BottomRight;
            Assert.Equal(down, new UpdateTipPlacement(side, 200).OpensDownward);
        }
    }

    /// <summary>
    /// For random rooms and bodies: the notes box stays within its limits, a side that is chosen because it fits holds
    /// the body with the notes box at the height chosen (so unfolding never reaches past the screen), the order of the
    /// sides is kept, and along the row a placement that fits is taken whenever one does.
    /// </summary>
    [Fact]
    public void RandomRooms_KeepEveryRule()
    {
        var random = new Random(20261210);
        for (int round = 0; round < 5000; round++)
        {
            var room = new UpdateTipRoom(
                random.Next(-50, 1500), random.Next(-50, 1500), random.Next(-50, 2000), random.Next(-50, 2000),
                random.Next(20, 60), random.Next(20, 60), random.Next(2) == 0);
            double body = random.Next(60, 320);
            var placement = UpdateTipLayout.Choose(room, body);
            double notes = placement.NotesHeightDip;
            Assert.InRange(notes, UpdateTipLayout.NotesMinDip, UpdateTipLayout.NotesMaxDip);

            double least = body + UpdateTipLayout.NotesChromeDip + UpdateTipLayout.NotesMinDip;
            double unfolded = body + UpdateTipLayout.NotesChromeDip + notes;
            double usableAbove = room.AboveDip - UpdateTipLayout.EdgeDip - UpdateTipLayout.MarginDip;
            double usableBelow = room.BelowDip - UpdateTipLayout.EdgeDip - UpdateTipLayout.MarginDip;
            double downFromTail = room.BelowDip + (room.TargetHeightDip / 2) + 18 - UpdateTipLayout.MarginDip;
            bool leftHasWidth = room.LeftDip - UpdateTipLayout.EdgeDip - UpdateTipLayout.MarginDip >= UpdateTipLayout.BodyWidthDip;
            bool rightHasWidth = room.RightDip - UpdateTipLayout.EdgeDip - UpdateTipLayout.MarginDip >= UpdateTipLayout.BodyWidthDip;
            bool isTop = placement.Side is UpdateTipSide.Top or UpdateTipSide.TopLeft or UpdateTipSide.TopRight;
            bool isBottom = placement.Side is UpdateTipSide.Bottom or UpdateTipSide.BottomLeft or UpdateTipSide.BottomRight;

            if (usableAbove >= least)
            {
                Assert.True(isTop);
                Assert.True(usableAbove >= unfolded);
            }
            else if (leftHasWidth && downFromTail >= least)
            {
                Assert.Equal(UpdateTipSide.LeftBottom, placement.Side);
                Assert.True(downFromTail >= unfolded);
            }
            else if (rightHasWidth && downFromTail >= least)
            {
                Assert.Equal(UpdateTipSide.RightBottom, placement.Side);
                Assert.True(downFromTail >= unfolded);
            }
            else if (usableBelow >= least)
            {
                Assert.True(isBottom);
                Assert.True(usableBelow >= unfolded);
            }
            else
            {
                Assert.Equal(UpdateTipLayout.NotesMinDip, notes);
                Assert.Equal(usableAbove >= usableBelow, isTop);
            }

            if (placement.Side is not (UpdateTipSide.LeftBottom or UpdateTipSide.RightBottom))
            {
                double leftOfCenter = room.LeftDip + (room.TargetWidthDip / 2);
                double rightOfCenter = room.RightDip + (room.TargetWidthDip / 2);
                bool leftwardFits = leftOfCenter >= 386 && rightOfCenter >= 22;
                bool centeredFits = leftOfCenter >= 204 && rightOfCenter >= 204;
                bool rightwardFits = rightOfCenter >= 386 && leftOfCenter >= 22;
                bool chosenFits = placement.Side switch
                {
                    UpdateTipSide.TopLeft or UpdateTipSide.BottomLeft => leftwardFits,
                    UpdateTipSide.Top or UpdateTipSide.Bottom => centeredFits,
                    _ => rightwardFits,
                };
                if (leftwardFits || centeredFits || rightwardFits)
                {
                    Assert.True(chosenFits);
                }

                // Toward the panel whenever that fits: over the panel's own header, not over a window beside it.
                bool towardPanel = room.PanelCenterIsLeft
                    ? placement.Side is UpdateTipSide.TopLeft or UpdateTipSide.BottomLeft
                    : placement.Side is UpdateTipSide.TopRight or UpdateTipSide.BottomRight;
                if (room.PanelCenterIsLeft ? leftwardFits : rightwardFits)
                {
                    Assert.True(towardPanel);
                }
            }
        }
    }
}

/// <summary>Tests for the update tip's words in <see cref="UpdateText"/>: the line under its title and its first button.</summary>
public sealed class UpdateTipTextTests
{
    /// <summary>A copy running 0.2.6, offered a release.</summary>
    /// <param name="kind">How it was installed.</param>
    /// <param name="version">The offered version.</param>
    /// <param name="writable">For a portable copy: whether it may write its folder.</param>
    /// <returns>The snapshot.</returns>
    private static UpdateSnapshot Offered(UpdateInstallKind kind = UpdateInstallKind.Installer, string version = "0.2.12", bool writable = false)
    {
        var release = UpdateTestData.Release(version);
        return new UpdateSnapshot
        {
            CurrentVersion = UpdateTestData.Version("0.2.6"),
            InstallKind = kind,
            AutomaticChecks = true,
            PortableInPlace = writable,
            Latest = release,
            Offer = new UpdateOffer(release, release.FindAsset($"BetterClipboard-{version}-win-x64.zip")!, release.FindAsset(UpdateCatalog.ChecksumsFileName)!),
        };
    }

    /// <summary>A copy that installs updates itself is told what updating does, and its first button updates.</summary>
    [Fact]
    public void ACopyThatUpdatesItself()
    {
        var installer = Offered();
        Assert.Equal("You have 0.2.6. Updating restarts BetterClipboard and keeps your history.", UpdateText.TipDetail(installer));
        Assert.Equal("Update and restart", UpdateText.TipApproveButton(installer));

        var portable = Offered(UpdateInstallKind.Portable, "0.2.12", writable: true);
        Assert.True(portable.CanInstall);
        Assert.Equal("Update and restart", UpdateText.TipApproveButton(portable));
    }

    /// <summary>A copy that cannot replace itself is sent to the download page, by its line and its first button.</summary>
    [Fact]
    public void ACopyThatCannotReplaceItself()
    {
        var portable = Offered(UpdateInstallKind.Portable, "0.2.12", writable: false);
        Assert.False(portable.CanInstall);
        Assert.Equal("You have 0.2.6. This copy does not replace itself: get the new version from the download page.", UpdateText.TipDetail(portable));
        Assert.Equal("Download page", UpdateText.TipApproveButton(portable));

        var tooOld = Offered(UpdateInstallKind.Portable, "0.2.7", writable: true);
        Assert.False(tooOld.CanInstall);
        Assert.Equal("Download page", UpdateText.TipApproveButton(tooOld));
    }

    /// <summary>
    /// The tip's name for screen readers is its title, made a sentence, then the line under it: both kinds of copy.
    /// </summary>
    [Fact]
    public void TipName_IsTheTitleThenTheLine()
    {
        Assert.Equal(
            "BetterClipboard 0.2.12 is available. You have 0.2.6. Updating restarts BetterClipboard and keeps your history.",
            UpdateText.TipName(Offered()));
        Assert.Equal(
            "BetterClipboard 0.2.12 is available. You have 0.2.6. This copy does not replace itself: get the new version from the download page.",
            UpdateText.TipName(Offered(UpdateInstallKind.Portable, "0.2.12", writable: false)));
    }

    /// <summary>The arguments that must be given are checked.</summary>
    [Fact]
    public void Arguments_AreChecked()
    {
        Assert.Throws<ArgumentNullException>(() => UpdateText.TipDetail(null!));
        Assert.Throws<ArgumentNullException>(() => UpdateText.TipApproveButton(null!));
        Assert.Throws<ArgumentNullException>(() => UpdateText.TipName(null!));
    }
}

/// <summary>
/// Tests for <see cref="RowWrap"/>: the rule by which the update tip's buttons wrap (WrapRowPanel) and by which the tip's
/// height is estimated before it opens (CLAUDE.md §2.30). Both must break rows at the same items, or the tip is placed
/// for one row and drawn with two.
/// </summary>
public sealed class RowWrapTests
{
    /// <summary>Items that fit share one row, a spacing apart; the row is as tall as its tallest item.</summary>
    [Fact]
    public void ItemsThatFit_ShareARow()
    {
        var layout = RowWrap.Lay([(100, 32), (80, 40), (60, 30)], width: 300, spacing: 8, rowSpacing: 6);

        Assert.Equal([new RowWrapSlot(0, 0, 40), new RowWrapSlot(108, 0, 40), new RowWrapSlot(196, 0, 40)], layout.Slots);
        Assert.Equal(256, layout.Width);
        Assert.Equal(40, layout.Height);
    }

    /// <summary>
    /// An item that would end past the width starts the next row, a row spacing below; the rows keep their own heights,
    /// and no gap follows the last row.
    /// </summary>
    [Fact]
    public void AnItemThatWouldEndPastTheWidth_StartsTheNextRow()
    {
        var layout = RowWrap.Lay([(150, 32), (150, 32), (100, 28)], width: 300, spacing: 8, rowSpacing: 6);

        // 150 + 8 + 150 = 308 > 300: the second item goes down; the third fits beside it (150 + 8 + 100 = 258).
        Assert.Equal([new RowWrapSlot(0, 0, 32), new RowWrapSlot(0, 38, 32), new RowWrapSlot(158, 38, 32)], layout.Slots);
        Assert.Equal(258, layout.Width);
        Assert.Equal(32 + 6 + 32, layout.Height);
    }

    /// <summary>An item that ends exactly at the width stays on its row: only past the width starts a new one.</summary>
    [Fact]
    public void AnItemEndingAtTheWidth_StaysOnTheRow()
    {
        var layout = RowWrap.Lay([(146, 32), (146, 32)], width: 300, spacing: 8, rowSpacing: 6);

        Assert.Equal(0, layout.Slots[1].Top);
        Assert.Equal(300, layout.Width);
        Assert.Equal(32, layout.Height);
    }

    /// <summary>
    /// A row that is not stretched is given exactly the width it asked for, which WinUI hands over as a 32-bit number: it breaks
    /// where it did when it was measured, on a screen at any scale.
    /// </summary>
    /// <param name="scale">The screen's scale: sizes are whole pixels of it.</param>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.25)]
    public void ARowGivenItsOwnWidth_BreaksWhereItDid(double scale)
    {
        var chance = new Random(5);
        for (int run = 0; run < 500; run++)
        {
            var items = Enumerable.Range(0, chance.Next(2, 7)).Select(_ => ((double)(float)(chance.Next(40, 160) / scale), 32.0)).ToArray();
            var measured = RowWrap.Lay(items, width: 343, spacing: 6, rowSpacing: 6);

            Assert.Equal(measured.Slots, RowWrap.Lay(items, (float)measured.Width, spacing: 6, rowSpacing: 6).Slots);
        }
    }

    /// <summary>
    /// The update tip's own case: three buttons that need about 406 DIPs in English against the content's 374 wrap the
    /// third to a second row, and the estimate's height is both rows (CLAUDE.md §2.30).
    /// </summary>
    [Fact]
    public void TheTipsButtons_WrapTheThirdBelowTheFirst()
    {
        var layout = RowWrap.Lay([(146, 32), (122, 32), (138, 32)], UpdateTipLayout.ContentWidthDip, spacing: 8, rowSpacing: 8);

        Assert.Equal(0, layout.Slots[0].Top);
        Assert.Equal(0, layout.Slots[1].Top);
        Assert.Equal(new RowWrapSlot(0, 40, 32), layout.Slots[2]);
        Assert.Equal(72, layout.Height);
    }

    /// <summary>An item wider than the width gets a row of its own and keeps its width; the items after it start a new row.</summary>
    [Fact]
    public void AnItemWiderThanTheWidth_GetsARowOfItsOwn()
    {
        var layout = RowWrap.Lay([(50, 20), (400, 30), (50, 20)], width: 300, spacing: 8, rowSpacing: 4);

        Assert.Equal([new RowWrapSlot(0, 0, 20), new RowWrapSlot(0, 24, 30), new RowWrapSlot(0, 58, 20)], layout.Slots);
        Assert.Equal(400, layout.Width);
        Assert.Equal(78, layout.Height);
    }

    /// <summary>A single item wider than the width stays where it is: a row never starts empty.</summary>
    [Fact]
    public void ASingleWideItem_StaysOnTheFirstRow()
    {
        var layout = RowWrap.Lay([(500, 30)], width: 300, spacing: 8, rowSpacing: 4);

        Assert.Equal([new RowWrapSlot(0, 0, 30)], layout.Slots);
        Assert.Equal(500, layout.Width);
        Assert.Equal(30, layout.Height);
    }

    /// <summary>No items take no room.</summary>
    [Fact]
    public void NoItems_TakeNoRoom()
    {
        var layout = RowWrap.Lay([], width: 300, spacing: 8, rowSpacing: 6);

        Assert.Empty(layout.Slots);
        Assert.Equal(0, layout.Width);
        Assert.Equal(0, layout.Height);
    }

    /// <summary>A width that is no usable limit (an unconstrained measure) keeps every item on one row.</summary>
    /// <param name="width">The width.</param>
    [Theory]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    [InlineData(-1)]
    [InlineData(double.NegativeInfinity)]
    public void AWidthThatIsNoLimit_KeepsOneRow(double width)
    {
        var layout = RowWrap.Lay([(300, 20), (300, 20), (300, 20)], width, spacing: 10, rowSpacing: 6);

        Assert.All(layout.Slots, slot => Assert.Equal(0, slot.Top));
        Assert.Equal(920, layout.Width);
        Assert.Equal(20, layout.Height);
    }

    /// <summary>A width of 0 is a limit: every item gets a row of its own.</summary>
    [Fact]
    public void AWidthOfZero_GivesEveryItemARow()
    {
        var layout = RowWrap.Lay([(10, 20), (10, 20)], width: 0, spacing: 0, rowSpacing: 0);

        Assert.Equal([new RowWrapSlot(0, 0, 20), new RowWrapSlot(0, 20, 20)], layout.Slots);
        Assert.Equal(40, layout.Height);
    }

    /// <summary>Sizes and gaps that are negative or not finite count as 0, so no extent is negative or NaN.</summary>
    [Fact]
    public void ValuesThatAreNotUsable_CountAsZero()
    {
        var layout = RowWrap.Lay([(double.NaN, -5), (-20, double.PositiveInfinity), (40, 10)], width: 100, spacing: double.NaN, rowSpacing: -3);

        Assert.Equal([new RowWrapSlot(0, 0, 10), new RowWrapSlot(0, 0, 10), new RowWrapSlot(0, 0, 10)], layout.Slots);
        Assert.Equal(40, layout.Width);
        Assert.Equal(10, layout.Height);
    }

    /// <summary>The items are required.</summary>
    [Fact]
    public void Items_AreRequired()
    {
        Assert.Throws<ArgumentNullException>(() => RowWrap.Lay(null!, 100, 8, 8));
    }

    /// <summary>
    /// For random items and widths: every row fits the width unless it holds one item; items keep their order, left to
    /// right and row after row, a spacing apart, never overlapping; each row breaks only for an item that did not fit;
    /// each slot carries its row's tallest height; and the whole is as wide as its widest row and as tall as its rows.
    /// </summary>
    [Fact]
    public void RandomItems_KeepEveryRule()
    {
        var random = new Random(20261210);
        for (int round = 0; round < 2000; round++)
        {
            int count = random.Next(0, 9);
            var items = new List<(double Width, double Height)>(count);
            for (int i = 0; i < count; i++)
            {
                // At least 1 DIP tall: every row then starts below the last, which is how the check below tells rows
                // apart (two rows 0 tall with no spacing would share a top).
                items.Add((random.Next(0, 250), random.Next(1, 60)));
            }

            double width = random.Next(0, 500);
            double spacing = random.Next(0, 16);
            double rowSpacing = random.Next(0, 16);
            var layout = RowWrap.Lay(items, width, spacing, rowSpacing);
            Assert.Equal(count, layout.Slots.Count);

            // Group the slots into rows by their tops, in order.
            var rows = new List<List<int>>();
            for (int i = 0; i < count; i++)
            {
                if (i == 0 || layout.Slots[i].Top != layout.Slots[i - 1].Top)
                {
                    Assert.True(i == 0 || layout.Slots[i].Top > layout.Slots[i - 1].Top);
                    rows.Add([i]);
                }
                else
                {
                    rows[^1].Add(i);
                }
            }

            double expectedTop = 0;
            double widest = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                double rowHeight = row.Max(i => items[i].Height);
                double rowWidth = 0;
                for (int k = 0; k < row.Count; k++)
                {
                    var slot = layout.Slots[row[k]];
                    Assert.Equal(expectedTop, slot.Top);
                    Assert.Equal(rowHeight, slot.RowHeight);
                    Assert.Equal(k == 0 ? 0 : rowWidth + spacing, slot.Left);
                    rowWidth = slot.Left + items[row[k]].Width;
                }

                Assert.True(row.Count == 1 || rowWidth <= width, $"round {round}: a row of {row.Count} items is {rowWidth} wide in {width}");

                // A row ends only because the next item would not have fit beside it.
                if (r + 1 < rows.Count)
                {
                    Assert.True(rowWidth + spacing + items[rows[r + 1][0]].Width > width);
                }

                widest = Math.Max(widest, rowWidth);
                expectedTop += rowHeight + rowSpacing;
            }

            Assert.Equal(widest, layout.Width);
            Assert.Equal(rows.Count == 0 ? 0 : expectedTop - rowSpacing, layout.Height, 9);
        }
    }
}
