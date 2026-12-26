using System.Text.Json;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The areas of Settings › Panel with examples beside their choices (CLAUDE.md §2.87, §2.92): what each holds, that Reset and
/// Shuffle change that alone, that Undo takes any mix of changes back, and the two settings of the panel itself, the search box's
/// place and the bottom bar.
/// </summary>
public sealed class PanelAreasTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    // ---- What an area holds ----

    /// <summary>
    /// 3,000 pairs of random looks: taking one area over makes that area the same and leaves every other as it was, but for the
    /// title's place, which <i>What you added</i> and <i>Card titles</i> both hold; no other setting changes.
    /// </summary>
    [Fact]
    public void Take_ChangesOneAreaAlone()
    {
        var random = new Random(2092);
        for (int run = 0; run < 3_000; run++)
        {
            var (into, from) = (RandomLook(random), RandomLook(random));
            foreach (var area in PanelAreas.All)
            {
                var taken = PanelAreas.Take(into, from, area);
                Assert.True(PanelAreas.Same(taken, from, area), $"{area} was not taken over.");
                foreach (var other in PanelAreas.All.Where(other => other != area && !(HoldsTheTitle(area) && HoldsTheTitle(other))))
                {
                    Assert.True(PanelAreas.Same(taken, into, other), $"Taking {area} over changed {other}.");
                }

                if (HoldsTheTitle(area))
                {
                    // The other of the two areas gets the title's place and nothing else.
                    Assert.Equal((from.CardTitlePlaceValue, from.CardPlaces.Of(CardPart.Title)), (taken.CardTitlePlaceValue, taken.CardPlaces.Of(CardPart.Title)));
                    var marks = CardParts.In(CardPartGroup.Added).Where(part => part != CardPart.Title);
                    Assert.True(area == PanelArea.Added || marks.All(mark => taken.CardPlaces.Of(mark) == into.CardPlaces.Of(mark)));
                    Assert.True(area == PanelArea.Titles || (taken.BoldCardTitles, taken.CardTitleHidesSource) == (into.BoldCardTitles, into.CardTitleHidesSource));
                }

                Assert.Equal(WithoutLook(into), WithoutLook(taken));
            }
        }

        static bool HoldsTheTitle(PanelArea area) => area is PanelArea.Added or PanelArea.Titles;
    }

    /// <summary>
    /// Every part and every choice is in an area: a look taken over area by area is the whole look. So nothing Settings lists is
    /// out of Reset's or Undo's reach.
    /// </summary>
    [Fact]
    public void Areas_HoldTheWholeLook()
    {
        var random = new Random(2093);
        for (int run = 0; run < 500; run++)
        {
            var (into, from) = (RandomLook(random), RandomLook(random));
            var taken = PanelAreas.All.Aggregate(into, (settings, area) => PanelAreas.Take(settings, from, area));
            Assert.Equal(from.CardArrangement, taken.CardArrangement);
            Assert.Equal((from.BoldCardTitles, from.CardTitleHidesSource, from.SearchBoxPlaceValue, from.ShowBottomBar), (taken.BoldCardTitles, taken.CardTitleHidesSource, taken.SearchBoxPlaceValue, taken.ShowBottomBar));
        }

        Assert.Equal([PanelArea.Copy, PanelArea.Added, PanelArea.Content], CardParts.Groups.Select(PanelAreas.Of));
        Assert.Equal([PanelArea.Titles, PanelArea.SearchBox, PanelArea.BottomBar], PanelAreas.All.Except(PanelAreas.OfCards));
    }

    /// <summary>However a list is spelled, an area that does the same is the same: Reset has nothing to do then.</summary>
    [Fact]
    public void Same_ComparesWhatIsDone()
    {
        var shipped = new AppSettings();
        var spelled = new AppSettings
        {
            HiddenCardParts = ["Clock"], CardPartsBelow = ["Text"], CardWordOrder = ["app", "DOCUMENT"], CardLineAbove = "middle", CardLineBelow = " left ",
            CardTitlePlace = "nowhere", SearchBoxPlace = "somewhere",
        };
        Assert.All(PanelAreas.All, area => Assert.True(PanelAreas.Same(shipped, spelled, area)));

        // Everything off how it ships: every area says so, and Reset brings each back alone.
        var changed = shipped with
        {
            HiddenCardParts = ["App", "Pin", "Text"], CardLineAbove = "Right", CardTitlePlace = "End", BoldCardTitles = false, SearchBoxPlace = "Always", ShowBottomBar = false,
        };
        Assert.All(PanelAreas.All, area => Assert.False(PanelAreas.Same(shipped, changed, area)));
        foreach (var area in PanelAreas.All)
        {
            var reset = PanelAreas.Reset(changed, area);
            Assert.True(PanelAreas.Same(shipped, reset, area));
            Assert.True(PanelAreas.All.Count(other => !PanelAreas.Same(shipped, reset, other)) >= PanelAreas.All.Count - 2);
        }

        var all = PanelAreas.All.Aggregate(changed, PanelAreas.Reset);
        Assert.Equal(CardArrangement.AsShipped, all.CardArrangement);
        Assert.All(new Action[]
        {
            () => PanelAreas.Take(null!, shipped, PanelArea.Copy), () => PanelAreas.Take(shipped, null!, PanelArea.Copy), () => PanelAreas.Same(null!, shipped, PanelArea.Copy),
            () => PanelAreas.Same(shipped, null!, PanelArea.Copy), () => PanelAreas.Move(null!, CardPart.App, CardPlace.Below), () => PanelAreas.Shuffle(null!, PanelArea.Copy, new Random(1)),
            () => PanelAreas.Shuffle(shipped, PanelArea.Copy, null!),
        }, call => Assert.Throws<ArgumentNullException>(call));
    }

    // ---- Shuffle ----

    /// <summary>
    /// 4,000 rolls: a Shuffle always gives another look, in its own area alone (the title's place aside), and never hides what
    /// was copied; over the rolls every part comes up in every place it can have, and every order starts with every word. The
    /// titles, the search box and the bottom bar have none (the owner's "No shuffle here").
    /// </summary>
    [Fact]
    public void Shuffle_RollsItsAreaAlone()
    {
        var random = new Random(2094);
        var settings = new AppSettings { MaxItems = 77 };
        var seen = new HashSet<(CardPart, CardPlace)>();
        var firsts = new HashSet<CardPart>();
        int atRest = 0, rolls = 0;
        for (int run = 0; run < 1_000; run++)
        {
            foreach (var area in PanelAreas.OfCards)
            {
                var rolled = PanelAreas.Shuffle(settings, area, random);
                Assert.False(PanelAreas.Same(settings, rolled, area), $"{area} was rolled to what it was.");
                Assert.All(PanelAreas.All.Where(other => other != area && !(area == PanelArea.Added && other == PanelArea.Titles)), other => Assert.True(PanelAreas.Same(settings, rolled, other)));
                Assert.Equal((settings.BoldCardTitles, settings.CardTitleHidesSource), (rolled.BoldCardTitles, rolled.CardTitleHidesSource));
                Assert.Equal(WithoutLook(settings), WithoutLook(rolled));
                settings = rolled;
            }

            var arrangement = settings.CardArrangement;
            Assert.All(new[] { CardPart.Text, CardPart.Picture, CardPart.Color, CardPart.ColorCode }, part => Assert.Equal(CardPlace.Above, arrangement.PlaceOf(part)));
            seen.UnionWith(CardParts.All.Select(part => (part, arrangement.PlaceOf(part))));
            firsts.Add(arrangement.Order.Parts[0]);
            atRest += CardParts.In(CardPartGroup.Copy).Count(arrangement.Places.ShowsAtRest);
            rolls++;
        }

        CardPart[] fixedOnes = [CardPart.Text, CardPart.Picture, CardPart.Color, CardPart.ColorCode];
        var expected = from part in CardParts.All
            from place in Enum.GetValues<CardPlace>()
            where CardParts.CanStand(part, place) && (place == CardPlace.Above || !fixedOnes.Contains(part))
            select (part, place);
        Assert.Equal(expected.Order(), seen.Order());
        Assert.Equal(CardWordOrder.Words, firsts.Order());

        // Weighted for a look someone could want: about three of four parts stay in sight.
        Assert.InRange(atRest / (double)(rolls * CardParts.In(CardPartGroup.Copy).Count), 0.7, 0.82);
        Assert.All(new[] { PanelArea.Titles, PanelArea.SearchBox, PanelArea.BottomBar }, area => Assert.Same(settings, PanelAreas.Shuffle(settings, area, random)));
    }

    // ---- Undo ----

    /// <summary>
    /// Undo under an area takes back that area's last change; at the top of <i>What cards show</i>, the last change in any of its
    /// areas; a change of nothing is no step, and with nothing left the buttons are off.
    /// </summary>
    [Fact]
    public void Undo_TakesTheLastChangeBack()
    {
        var history = new PanelLookHistory();
        var start = new AppSettings { MaxItems = 77 };
        Assert.False(history.CanUndo([.. PanelAreas.All]));
        Assert.Same(start, history.Undo(start, PanelArea.Copy));
        Assert.False(history.Note(start, start with { LinesPerCard = 9 }));
        Assert.False(history.Note(start, start with { HiddenCardParts = ["Clock"] }));

        var one = PanelAreas.Move(start, CardPart.App, CardPlace.Below);
        var two = PanelAreas.Move(one, CardPart.Pin, CardPlace.Hidden);
        var three = two with { SearchBoxPlace = "Always" };
        Assert.True(history.Note(start, one) && history.Note(one, two) && history.Note(two, three));
        Assert.True(history.CanUndo(PanelArea.Copy) && history.CanUndo(PanelArea.Added) && history.CanUndo(PanelArea.SearchBox) && !history.CanUndo(PanelArea.Lines));

        // The first area alone: the pin and the search box stay as they are.
        var undone = history.Undo(three, PanelArea.Copy);
        Assert.Equal((CardPlace.Above, CardPlace.Hidden, "Always"), (undone.CardPlaces.Of(CardPart.App), undone.CardPlaces.Of(CardPart.Pin), undone.SearchBoxPlace));
        Assert.False(history.CanUndo(PanelArea.Copy));

        // The button at the top does not reach the search box's change, though it was the last.
        undone = history.Undo(undone, [.. PanelAreas.OfCards]);
        Assert.Equal((CardPlace.Above, "Always"), (undone.CardPlaces.Of(CardPart.Pin), undone.SearchBoxPlace));
        Assert.False(history.CanUndo([.. PanelAreas.OfCards]));
        undone = history.Undo(undone, PanelArea.SearchBox);
        Assert.Equal(("InHeader", 77), (undone.SearchBoxPlace, undone.MaxItems));
        Assert.False(history.CanUndo([.. PanelAreas.All]));

        Assert.All(new Action[]
        {
            () => history.Note(null!, start), () => history.Note(start, null!), () => history.CanUndo(null!), () => history.Undo(null!, PanelArea.Copy), () => history.Undo(start, null!),
        }, call => Assert.Throws<ArgumentNullException>(call));
    }

    /// <summary>
    /// "Shuffle all" is one step: the button at the top takes it back whole, and one area of it can be taken back alone, with
    /// the rest of it still there to take back.
    /// </summary>
    [Fact]
    public void Undo_ShuffleAll_WholeOrAnAreaAtATime()
    {
        var random = new Random(2095);
        var start = new AppSettings();
        var shuffled = PanelAreas.OfCards.Aggregate(start, (settings, area) => PanelAreas.Shuffle(settings, area, random));

        var whole = new PanelLookHistory();
        Assert.True(whole.Note(start, shuffled));
        Assert.Equal(start.CardArrangement, whole.Undo(shuffled, [.. PanelAreas.OfCards]).CardArrangement);
        Assert.False(whole.CanUndo([.. PanelAreas.All]));

        var part = new PanelLookHistory();
        part.Note(start, shuffled);
        var kept = part.Undo(shuffled, PanelArea.Copy);
        Assert.True(PanelAreas.Same(kept, start, PanelArea.Copy));
        Assert.All(new[] { PanelArea.Added, PanelArea.Content, PanelArea.Lines }, area => Assert.True(PanelAreas.Same(kept, shuffled, area) && part.CanUndo(area)));
        Assert.Equal(start.CardArrangement, part.Undo(kept, [.. PanelAreas.OfCards]).CardArrangement);
        Assert.False(part.CanUndo([.. PanelAreas.All]));
    }

    /// <summary>
    /// The title's place is in two areas, and either's Undo takes a move of it back for both: what one took back, the other has
    /// nothing left of, and no older or newer step of the other brings it again.
    /// </summary>
    [Fact]
    public void Undo_TheTitlesPlace_IsTakenBackOnce()
    {
        var start = new AppSettings();
        var moved = PanelAreas.Move(start, CardPart.Title, CardPlace.Below);
        foreach (var (by, other) in new[] { (PanelArea.Added, PanelArea.Titles), (PanelArea.Titles, PanelArea.Added) })
        {
            var history = new PanelLookHistory();
            history.Note(start, moved);
            Assert.True(history.CanUndo(by) && history.CanUndo(other));
            Assert.Equal(TitlePlace.Start, history.Undo(moved, by).CardTitlePlaceValue);
            Assert.False(history.CanUndo(by) || history.CanUndo(other));
        }

        // Moved, then bold off and on again; the move taken back under the other area. Taking back the two that are left must
        // not bring the title below again.
        var later = new PanelLookHistory();
        var light = moved with { BoldCardTitles = false };
        later.Note(start, moved);
        later.Note(moved, light);
        later.Note(light, moved);
        var now = later.Undo(moved, PanelArea.Added);
        Assert.Equal((TitlePlace.Start, true), (now.CardTitlePlaceValue, now.BoldCardTitles));
        now = later.Undo(now, PanelArea.Titles);
        Assert.Equal((TitlePlace.Start, false), (now.CardTitlePlaceValue, now.BoldCardTitles));
        now = later.Undo(now, PanelArea.Titles);
        Assert.Equal((TitlePlace.Start, true), (now.CardTitlePlaceValue, now.BoldCardTitles));
        Assert.False(later.CanUndo([.. PanelAreas.All]));

        // An area that a later change set back by hand keeps its steps while another area of the same step is taken back.
        var both = new PanelLookHistory();
        var off = start with { SearchBoxPlace = "Always", ShowBottomBar = false };
        var on = off with { ShowBottomBar = true };
        both.Note(start, off);
        both.Note(off, on);
        now = both.Undo(on, PanelArea.SearchBox);
        now = both.Undo(now, PanelArea.BottomBar);
        Assert.Equal(("InHeader", false), (now.SearchBoxPlace, now.ShowBottomBar));
        Assert.True(both.Undo(now, PanelArea.BottomBar).ShowBottomBar);
        Assert.False(both.CanUndo([.. PanelAreas.All]));
    }

    /// <summary>
    /// 2,000 walks of random changes (one circle, a whole group, Reset, Shuffle, the panel's own choices) with every button's Undo
    /// pressed in between in any order: once every button is off, the panel looks as it did at the start; and an Undo at the end
    /// of a walk without others in between goes back step by step.
    /// </summary>
    [Fact]
    public void Undo_AnyOrder_EndsWhereItBegan()
    {
        var random = new Random(2096);
        PanelArea[][] buttons = [.. PanelAreas.All.Select(area => new[] { area }), [.. PanelAreas.OfCards]];
        for (int run = 0; run < 2_000; run++)
        {
            var start = RandomLook(random);
            var history = new PanelLookHistory();
            var now = start;
            bool mixed = run % 2 == 0;
            var states = new Stack<AppSettings>();
            for (int step = random.Next(1, 14); step > 0; step--)
            {
                if (mixed && random.Next(3) == 0)
                {
                    now = history.Undo(now, buttons[random.Next(buttons.Length)]);
                    continue;
                }

                var next = RandomChange(now, random);
                if (history.Note(now, next))
                {
                    states.Push(now);
                }

                now = next;
            }

            while (history.CanUndo([.. PanelAreas.All]))
            {
                now = mixed
                    ? history.Undo(now, buttons.Where(areas => history.CanUndo(areas)).OrderBy(_ => random.Next()).First())
                    : history.Undo(now, [.. PanelAreas.All]);
                if (!mixed)
                {
                    var before = states.Pop();
                    Assert.All(PanelAreas.All, area => Assert.True(PanelAreas.Same(before, now, area)));
                }
            }

            Assert.Equal(start.CardArrangement, now.CardArrangement);
            Assert.All(PanelAreas.All, area => Assert.True(PanelAreas.Same(start, now, area), $"Run {run}: {area} is not where it began."));
        }
    }

    // ---- The search box and the bottom bar ----

    /// <summary>
    /// The search box is behind the magnifying glass and opens in the header, for a new install and for a settings file from
    /// before the choice (the owner's "Make this the default"); the bottom bar shows. Every choice persists by its name, an
    /// unknown name reads as the default, and the glass counts as a button of the header.
    /// </summary>
    [Fact]
    public void SearchBoxAndBottomBar_DefaultAndPersist()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50 }");
        foreach (var settings in new[] { new AppSettings(), new SettingsStore(path).Load() })
        {
            Assert.Equal(("InHeader", SearchBoxPlace.InHeader, true), (settings.SearchBoxPlace, settings.SearchBoxPlaceValue, settings.ShowBottomBar));
        }

        foreach (var place in Enum.GetValues<SearchBoxPlace>())
        {
            var store = new SettingsStore(path);
            store.Load();
            store.Update(s => s with { SearchBoxPlace = SearchBoxPlaces.Name(place), ShowBottomBar = place == SearchBoxPlace.Always });
            using (var file = JsonDocument.Parse(File.ReadAllText(path)))
            {
                Assert.Equal(place.ToString(), file.RootElement.GetProperty(nameof(AppSettings.SearchBoxPlace)).GetString());
                Assert.False(file.RootElement.TryGetProperty(nameof(AppSettings.SearchBoxPlaceValue), out _));
            }

            var loaded = new SettingsStore(path).Load();
            Assert.Equal((place, place == SearchBoxPlace.Always), (loaded.SearchBoxPlaceValue, loaded.ShowBottomBar));
            Assert.Equal(place != SearchBoxPlace.Always, SearchBoxPlaces.HasGlass(place));
        }

        Assert.Equal(["InHeader", "UnderHeader", "Always"], Enum.GetValues<SearchBoxPlace>().Select(SearchBoxPlaces.Name));
        Assert.Equal(SearchBoxPlace.UnderHeader, SearchBoxPlaces.Parse(" underHEADER "));
        Assert.All(new[] { null, string.Empty, "box", "2", "InHeader, Always" }, name => Assert.Equal(SearchBoxPlace.InHeader, SearchBoxPlaces.Parse(name)));
        Assert.Equal("InHeader", SearchBoxPlaces.Name((SearchBoxPlace)7));
        Assert.Equal("Always", new AppSettings { SearchBoxPlace = " always " }.Normalize().SearchBoxPlace);
        Assert.Equal("InHeader", new AppSettings { SearchBoxPlace = null! }.Normalize().SearchBoxPlace);

        // The five buttons shown by default and the glass: the panel opens at least this wide (AppSettings.DefaultFlyoutWidth's remarks).
        Assert.Equal(432, AppSettings.MinFlyoutWidthFor(PanelButtons.CountShown(new AppSettings().HiddenPanelButtons, hasUpdateButton: true) + 1));
    }

    // ---- Random looks ----

    /// <summary>Settings with a random choice in every area.</summary>
    /// <param name="random">The seeded generator.</param>
    /// <returns>The settings.</returns>
    private static AppSettings RandomLook(Random random)
    {
        var settings = new AppSettings { MaxItems = random.Next(1, 100) };
        foreach (var part in CardParts.All)
        {
            settings = PanelAreas.Move(settings, part, Any<CardPlace>(random));
        }

        return PanelAreas.Shuffle(settings, PanelArea.Lines, random) with
        {
            CardTitlePlace = CardTitles.PlaceName(Any<TitlePlace>(random)),
            BoldCardTitles = random.Next(2) == 0,
            CardTitleHidesSource = random.Next(2) == 0,
            SearchBoxPlace = SearchBoxPlaces.Name(Any<SearchBoxPlace>(random)),
            ShowBottomBar = random.Next(2) == 0,
        };
    }

    /// <summary>One change a user can make in Settings › Panel, some of which change nothing.</summary>
    /// <param name="now">The settings before it.</param>
    /// <param name="random">The seeded generator.</param>
    /// <returns>The settings after it.</returns>
    private static AppSettings RandomChange(AppSettings now, Random random)
    {
        var area = Any<PanelArea>(random);
        return random.Next(9) switch
        {
            0 or 1 => PanelAreas.Move(now, Any<CardPart>(random), Any<CardPlace>(random)),
            2 => PanelAreas.Move(now, Any<CardPartGroup>(random), Any<CardPlace>(random)),
            3 => PanelAreas.Reset(now, area),
            4 => PanelAreas.Shuffle(now, area, random),
            5 => PanelAreas.OfCards.Aggregate(now, (settings, each) => PanelAreas.Shuffle(settings, each, random)),
            6 => now with { CardTitlePlace = CardTitles.PlaceName(Any<TitlePlace>(random)) },
            7 => now with { BoldCardTitles = !now.BoldCardTitles },
            _ => now with { SearchBoxPlace = SearchBoxPlaces.Name(Any<SearchBoxPlace>(random)), ShowBottomBar = random.Next(2) == 0 },
        };
    }

    /// <summary>One member of an enum, each as likely.</summary>
    /// <typeparam name="T">The enum.</typeparam>
    /// <param name="random">The seeded generator.</param>
    /// <returns>The member.</returns>
    private static T Any<T>(Random random) where T : struct, Enum => Enum.GetValues<T>()[random.Next(Enum.GetValues<T>().Length)];

    /// <summary>Settings with every area as it ships, in one spelling: what is left to compare is what no area holds.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>Their JSON.</returns>
    private static string WithoutLook(AppSettings settings) => JsonSerializer.Serialize(PanelAreas.All.Aggregate(settings, PanelAreas.Reset));
}
