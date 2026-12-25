using System.Text.Json;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Settings › Panel › What cards show (CLAUDE.md §2.87; issue #20): the stored lists of the parts' places, the groups, the words
/// of every kind of card on the line their part stands on, at rest and under the mouse, their order and sides, and the examples
/// Settings draws. What a card then draws and where is <see cref="CardLayoutTests"/>'; Reset, Shuffle and Undo are
/// <see cref="PanelAreasTests"/>'.
/// </summary>
public sealed class CardPartsTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>The Hebrew catalog, for the right-to-left rows.</summary>
    private static UiLanguage Hebrew => UiText.AllShipped.Single(language => language.Tag == "he");

    /// <summary>The parts that are words of a card's lines, in the order they ship in.</summary>
    private static readonly CardPart[] LineParts = [CardPart.App, CardPart.Document, CardPart.Time, CardPart.Edited, CardPart.Details];

    // ---- The settings ----

    /// <summary>
    /// A new install shows every part above the content, in the order and on the side they always had, and so does a settings file
    /// written before any of it could be chosen, which loads without being set aside; places nobody filled change nothing.
    /// </summary>
    [Fact]
    public void Defaults_EveryPartStandsAbove()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50, \"LinesPerCard\": 7 }");
        var loaded = new SettingsStore(path).Load();
        foreach (var settings in new[] { new AppSettings(), loaded, new AppSettings().Normalize() })
        {
            Assert.Empty(settings.HiddenCardParts.Concat(settings.CardPartsBelow).Concat(settings.CardPartsOnHover).Concat(settings.CardWordOrder));
            Assert.Equal(("Left", "Left"), (settings.CardLineAbove, settings.CardLineBelow));
            Assert.Equal(CardPlaces.AsShipped, settings.CardPlaces);
            Assert.Equal(CardArrangement.AsShipped, settings.CardArrangement);
        }

        Assert.Equal(7, loaded.LinesPerCard);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));

        Assert.Equal(default, CardPlaces.AsShipped);
        Assert.False(CardPlaces.AsShipped.AnyOnHover);
        Assert.All(CardParts.All, part => Assert.Equal((CardPlace.Above, true), (CardPlaces.AsShipped.Of(part), CardPlaces.AsShipped.ShowsAtRest(part))));
    }

    /// <summary>
    /// Each part alone in each place it can have, and all parts in one place, survive a save and a load by name; the derived
    /// values are never written, and moving parts touches no other setting.
    /// </summary>
    [Fact]
    public void Settings_RoundTripEveryPlace()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        foreach (var part in CardParts.All)
        {
            foreach (var place in Enum.GetValues<CardPlace>().Where(place => CardParts.CanStand(part, place)))
            {
                var store = new SettingsStore(path);
                store.Load();
                store.Update(s => PanelAreas.Move(s with { LinesPerCard = 9 }, part, place));
                var loaded = new SettingsStore(path).Load();
                Assert.Equal(place, loaded.CardArrangement.PlaceOf(part));
                Assert.All(CardParts.All.Where(other => other != part), other => Assert.Equal(CardPlace.Above, loaded.CardArrangement.PlaceOf(other)));
                Assert.Equal(9, loaded.LinesPerCard);

                // One name in one list; a title below the content has its side in its own place.
                var names = loaded.HiddenCardParts.Concat(loaded.CardPartsBelow).Concat(loaded.CardPartsOnHover).ToArray();
                Assert.Equal(place == CardPlace.Above || (part == CardPart.Title && place == CardPlace.Below) ? [] : [part.ToString()], names);
                File.Delete(path);
            }
        }

        var all = new SettingsStore(path);
        all.Load();
        all.Update(s => s with { CardWordOrder = ["Details", "Time"], CardLineAbove = "Split", CardLineBelow = "Right", HiddenCardParts = CardParts.All.Select(part => part.ToString()).ToArray() });
        var json = File.ReadAllText(path);
        using (var file = JsonDocument.Parse(json))
        {
            Assert.Equal(CardParts.All.Count, file.RootElement.GetProperty(nameof(AppSettings.HiddenCardParts)).GetArrayLength());
            Assert.False(file.RootElement.TryGetProperty(nameof(AppSettings.CardPlaces), out _));
            Assert.False(file.RootElement.TryGetProperty(nameof(AppSettings.CardArrangement), out _));
        }

        var arrangement = new SettingsStore(path).Load().CardArrangement;
        Assert.All(CardParts.All, part => Assert.Equal(CardPlace.Hidden, arrangement.PlaceOf(part)));
        Assert.Equal([CardPart.Details, CardPart.Time, CardPart.App, CardPart.Document, CardPart.Edited], arrangement.Order.Parts);
        Assert.Equal((LineSide.Split, LineSide.Right), (arrangement.AboveSide, arrangement.BelowSide));
    }

    /// <summary>
    /// Hand-edited lists become canonical: any letter case, spaces, repeats and any order read as the parts they name; a typo, a
    /// number, a blank, a list in one string, a newer version's part and a place its part cannot have are dropped; a part in
    /// several lists is hidden before it waits for the mouse, and that before it stands below. Nothing throws or sets the file
    /// aside.
    /// </summary>
    [Fact]
    public void Settings_HandEditedNames_AreReadLeniently()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, """
            {
              "MaxItems": 50,
              "HiddenCardParts": [ "time", null, "Newer", " APP ", "time", "3", "99", "", "Time, Pin" ],
              "CardPartsBelow": [ "Details", "app", "DOCUMENT", "Text", "Picture", "TextEye", "Title" ],
              "CardPartsOnHover": [ "document", "Time", "textEYE", "MoreLine", "Color", "pin" ],
              "CardWordOrder": [ "edited", "Pin", "Clock", null, "EDITED", "app" ],
              "CardLineAbove": " split ",
              "CardLineBelow": "middle"
            }
            """);
        var loaded = new SettingsStore(path).Load();
        Assert.Equal(["App", "Time"], loaded.HiddenCardParts);
        Assert.Equal(["Document", "Pin", "TextEye"], loaded.CardPartsOnHover);
        Assert.Equal(["Details"], loaded.CardPartsBelow);
        Assert.Equal(["Edited", "App", "Document", "Time", "Details"], loaded.CardWordOrder);
        Assert.Equal(("Split", "Left"), (loaded.CardLineAbove, loaded.CardLineBelow));
        Assert.Equal(50, loaded.MaxItems);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));

        File.WriteAllText(path, "{ \"MaxItems\": 51, \"HiddenCardParts\": null, \"CardPartsBelow\": null, \"CardPartsOnHover\": null, \"CardWordOrder\": null, \"CardLineAbove\": null }");
        loaded = new SettingsStore(path).Load();
        Assert.Equal((51, CardArrangement.AsShipped), (loaded.MaxItems, loaded.CardArrangement));

        Assert.False(CardParts.TryParse("7", out _));
        Assert.False(CardParts.TryParse(null, out _));
        Assert.True(CardParts.TryParse(" moreLINE ", out var line));
        Assert.Equal(CardPart.MoreLine, line);
        Assert.Equal(CardPlaces.AsShipped, CardPlaces.From(null));
    }

    /// <summary>
    /// Random lists of names, known and not: normalizing keeps what every part and word does, spells it in one way, and does so
    /// once.
    /// </summary>
    [Fact]
    public void Normalize_RandomLists_IsCanonicalAndIdempotent()
    {
        var random = new Random(2087);
        string[] pool = [.. CardParts.All.Select(part => part.ToString()), "pin", "TEXT", "nope", "", " Color ", "12", " time", "DETAILS"];
        for (int run = 0; run < 5_000; run++)
        {
            var settings = new AppSettings
            {
                HiddenCardParts = Some(), CardPartsBelow = Some(), CardPartsOnHover = Some(), CardWordOrder = Some(),
                CardLineAbove = pool[random.Next(pool.Length)], CardLineBelow = random.Next(2) == 0 ? "RIGHT" : "split",
            };
            var once = settings.Normalize();
            Assert.Equal(settings.CardArrangement, once.CardArrangement);
            var twice = once.Normalize();
            foreach (var list in new Func<AppSettings, IReadOnlyList<string>>[] { s => s.HiddenCardParts, s => s.CardPartsBelow, s => s.CardPartsOnHover, s => s.CardWordOrder })
            {
                Assert.Equal(list(once), list(twice));
                Assert.All(list(once), name => Assert.Contains(name, Enum.GetNames<CardPart>()));
                Assert.Equal(list(once).Distinct(), list(once));
            }

            // Hidden wins, whatever the other lists say of the part.
            Assert.Equal(CardParts.All.Where(part => settings.HiddenCardParts.Any(name => Is(name, part))), CardParts.All.Where(part => once.CardPlaces.Of(part) == CardPlace.Hidden));
            Assert.Empty(once.HiddenCardParts.Intersect(once.CardPartsOnHover).Concat(once.CardPartsOnHover.Intersect(once.CardPartsBelow)));
        }

        string[] Some() => Enumerable.Range(0, random.Next(0, 14)).Select(_ => pool[random.Next(pool.Length)]).ToArray();
        static bool Is(string name, CardPart part) => string.Equals(name.Trim(), part.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The names are stored: renaming or removing one would undo it for everyone who chose it. The places hold two bits per part,
    /// so there is room for thirty-two.
    /// </summary>
    [Fact]
    public void StoredNames_NeverChange()
    {
        Assert.Equal(
            [
                "TypeIcon", "App", "Document", "Time", "Edited", "Details", "Title", "UnsavedEdit", "Groups", "Pin",
                "Text", "MoreLine", "TextEye", "Picture", "PictureEye", "Color", "ColorCode",
            ],
            CardParts.All.Select(part => part.ToString()));
        Assert.All(CardParts.All, part => Assert.InRange((int)part, 0, 31));
        Assert.Equal(["Left", "Right", "Split"], Enum.GetValues<LineSide>().Select(LineSides.Name));
        Assert.Equal(["Above", "Below", "OnHover", "Hidden"], Enum.GetNames<CardPlace>());
    }

    /// <summary>
    /// Moving one part leaves every other where it is, for every pair of parts and places; a place a part cannot have leaves it
    /// too. Only words, icons and titles stand below; of the content only the two eyes wait for the mouse.
    /// </summary>
    [Fact]
    public void Places_MoveOnePartAlone()
    {
        foreach (var part in CardParts.All)
        {
            foreach (var other in CardParts.All.Where(other => other != part))
            {
                foreach (var (place, elsewhere) in from place in Enum.GetValues<CardPlace>() from elsewhere in Enum.GetValues<CardPlace>() select (place, elsewhere))
                {
                    var before = CardPlaces.AsShipped.With(other, elsewhere);
                    var after = before.With(part, place);
                    Assert.Equal(before.Of(other), after.Of(other));
                    Assert.Equal(!CardParts.CanStand(part, place) || (part == CardPart.Title && place == CardPlace.Below) ? CardPlace.Above : place, after.Of(part));
                    Assert.Equal(CardParts.All.Any(p => after.Of(p) == CardPlace.OnHover), after.AnyOnHover);
                    Assert.Equal(after, CardPlaces.From(after.NamesAt(CardPlace.Hidden), after.NamesAt(CardPlace.Below), after.NamesAt(CardPlace.OnHover)));
                }
            }
        }

        Assert.Equal(CardParts.In(CardPartGroup.Copy).Concat(CardParts.In(CardPartGroup.Added)), CardParts.All.Where(part => CardParts.CanStand(part, CardPlace.Below)));
        Assert.Equal([CardPart.TextEye, CardPart.PictureEye], CardParts.In(CardPartGroup.Content).Where(part => CardParts.CanStand(part, CardPlace.OnHover)));
        Assert.All(CardParts.All, part => Assert.True(CardParts.CanStand(part, CardPlace.Above) && CardParts.CanStand(part, CardPlace.Hidden)));
        Assert.False(CardParts.CanStand(CardPart.App, (CardPlace)9));
    }

    // ---- The order of the words, and the sides ----

    /// <summary>
    /// The order's chips: each arrow swaps a word with its neighbor, the two at the ends stay, and an order that is the shipped
    /// one again is stored as nothing. Orders compare by their words.
    /// </summary>
    [Fact]
    public void WordOrder_MovesAndCompares()
    {
        Assert.Equal(LineParts, CardWordOrder.AsShipped.Parts);
        Assert.Empty(CardWordOrder.AsShipped.ToNames());

        var order = CardWordOrder.AsShipped.Move(CardPart.Time, later: false);
        Assert.Equal([CardPart.App, CardPart.Time, CardPart.Document, CardPart.Edited, CardPart.Details], order.Parts);
        Assert.Equal(["App", "Time", "Document", "Edited", "Details"], order.ToNames());
        Assert.Equal((1, 2, 5), (order.RankOf(CardPart.Time), order.RankOf(CardPart.Document), order.RankOf(CardPart.Pin)));
        Assert.Same(CardWordOrder.AsShipped, order.Move(CardPart.Time, later: true));
        Assert.Same(order, order.Move(CardPart.App, later: false));
        Assert.Same(order, order.Move(CardPart.Details, later: true));
        Assert.Same(order, order.Move(CardPart.Title, later: true));

        var again = CardWordOrder.From(["App", "Time"]);
        Assert.True(again.Equals(order) && again.Equals((object)order) && again.GetHashCode() == order.GetHashCode());
        Assert.False(order.Equals(CardWordOrder.AsShipped) || order.Equals(null) || order.Equals("Time"));
        Assert.Equal(CardArrangement.AsShipped with { Order = order }, CardArrangement.AsShipped with { Order = again });
        Assert.Same(CardWordOrder.AsShipped, CardWordOrder.From(["App", "Document", "Time"]));
        Assert.Same(CardWordOrder.AsShipped, CardWordOrder.Of([.. LineParts]));
        Assert.Equal(["Details", "Edited", "Time", "Document", "App"], CardWordOrder.Of([.. LineParts.Reverse()]).ToNames());
        Assert.Throws<ArgumentException>(() => CardWordOrder.Of([CardPart.App]));
        Assert.Throws<ArgumentException>(() => CardWordOrder.Of([CardPart.App, CardPart.App, CardPart.Time, CardPart.Edited, CardPart.Details]));
        Assert.Throws<ArgumentNullException>(() => CardWordOrder.Of(null!));

        // Every order can be reached by the arrows, and reads back from its names.
        var seen = new HashSet<CardWordOrder> { CardWordOrder.AsShipped };
        var next = new Queue<CardWordOrder>(seen);
        while (next.TryDequeue(out var from))
        {
            Assert.Equal(from, CardWordOrder.From(from.ToNames()));
            foreach (var moved in LineParts.SelectMany(word => new[] { from.Move(word, false), from.Move(word, true) }).Where(seen.Add))
            {
                next.Enqueue(moved);
            }
        }

        Assert.Equal(120, seen.Count);
    }

    /// <summary>A side's name reads leniently, and anything unknown as the left, where every line stood before the choice.</summary>
    [Fact]
    public void Sides_ReadLeniently()
    {
        Assert.Equal(LineSide.Right, LineSides.Parse(" right "));
        Assert.Equal(LineSide.Split, LineSides.Parse("SPLIT"));
        Assert.All(new[] { null, string.Empty, "middle", "1", "Left, Split" }, name => Assert.Equal(LineSide.Left, LineSides.Parse(name)));
        Assert.Equal("Left", LineSides.Name((LineSide)7));
        var arrangement = CardArrangement.AsShipped with { AboveSide = LineSide.Right, BelowSide = LineSide.Split };
        Assert.Equal((LineSide.Right, LineSide.Split), (arrangement.SideOf(below: false), arrangement.SideOf(below: true)));
    }

    // ---- The groups ----

    /// <summary>
    /// Settings' three groups hold every part once, each group's parts together in the stored order; a value that is no part has
    /// no group.
    /// </summary>
    [Fact]
    public void Groups_HoldEveryPartOnce()
    {
        Assert.Equal(CardParts.All, CardParts.Groups.SelectMany(CardParts.In));
        Assert.All(CardParts.Groups, group => Assert.NotEmpty(CardParts.In(group)));
        Assert.Equal([CardPart.Title, CardPart.UnsavedEdit, CardPart.Groups, CardPart.Pin], CardParts.In(CardPartGroup.Added));
        Assert.Empty(CardParts.In((CardPartGroup)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardParts.GroupOf((CardPart)99));
    }

    /// <summary>
    /// A group's row of circles moves all of its parts and none of the others, whatever was chosen before; it shows the place
    /// its parts share and none for a mix. A content's text or picture, which cannot wait for the mouse, stays shown when its
    /// group is told to: then only the eyes wait.
    /// </summary>
    [Fact]
    public void GroupRow_MovesItsPartsAlone()
    {
        var before = new AppSettings { HiddenCardParts = ["Time", "Picture"], CardPartsOnHover = ["Pin"], CardPartsBelow = ["App"], CardTitlePlace = "End" };
        Assert.All(CardParts.Groups, group => Assert.Null(before.CardArrangement.PlaceOf(group)));
        foreach (var group in CardParts.Groups)
        {
            foreach (var place in Enum.GetValues<CardPlace>())
            {
                var after = PanelAreas.Move(before, group, place);
                foreach (var part in CardParts.All)
                {
                    bool moves = CardParts.GroupOf(part) == group && CardParts.CanStand(part, place);
                    Assert.Equal(moves ? place : before.CardArrangement.PlaceOf(part), after.CardArrangement.PlaceOf(part));
                }

                bool whole = CardParts.In(group).All(part => CardParts.CanStand(part, place));
                Assert.Equal(whole ? place : null, after.CardArrangement.PlaceOf(group));
            }
        }

        // Issue #20's request in one click: what the copy is, hidden, and nothing the user put on the cards; and the owner's.
        Assert.Equal(["TypeIcon", "App", "Document", "Time", "Edited", "Details"], PanelAreas.Move(new AppSettings(), CardPartGroup.Copy, CardPlace.Hidden).HiddenCardParts);
        Assert.Equal(["TypeIcon", "App", "Document", "Time", "Edited", "Details"], PanelAreas.Move(new AppSettings(), CardPartGroup.Copy, CardPlace.Below).CardPartsBelow);
        Assert.Equal(["TextEye", "PictureEye"], PanelAreas.Move(new AppSettings(), CardPartGroup.Content, CardPlace.OnHover).CardPartsOnHover);
    }

    /// <summary>
    /// A title's row of circles tells its side by its own place: moved below, it goes to the twin of where it stood, and back;
    /// hidden or waiting, it keeps its place for when it shows again.
    /// </summary>
    [Fact]
    public void TitleRow_MovesTheTitlesPlace()
    {
        foreach (var place in Enum.GetValues<TitlePlace>())
        {
            var settings = new AppSettings { CardTitlePlace = CardTitles.PlaceName(place) };
            Assert.Equal(CardTitles.IsBelow(place) ? CardPlace.Below : CardPlace.Above, settings.CardArrangement.PlaceOf(CardPart.Title));

            var below = PanelAreas.Move(settings, CardPart.Title, CardPlace.Below);
            Assert.Equal((CardPlace.Below, CardTitles.OnSide(place, below: true)), (below.CardArrangement.PlaceOf(CardPart.Title), below.CardTitlePlaceValue));
            var above = PanelAreas.Move(below, CardPart.Title, CardPlace.Above);
            Assert.Equal((CardPlace.Above, CardTitles.OnSide(place, below: false)), (above.CardArrangement.PlaceOf(CardPart.Title), above.CardTitlePlaceValue));
            Assert.Empty(below.CardPartsBelow.Concat(above.CardPartsBelow));

            foreach (var away in new[] { CardPlace.OnHover, CardPlace.Hidden })
            {
                var moved = PanelAreas.Move(settings, CardPart.Title, away);
                Assert.Equal((away, place), (moved.CardArrangement.PlaceOf(CardPart.Title), moved.CardTitlePlaceValue));

                // A place picked in Card titles: hidden titles show there, waiting ones wait for the mouse there.
                foreach (var picked in Enum.GetValues<TitlePlace>())
                {
                    var there = PanelAreas.PlaceTitles(moved, picked);
                    Assert.Equal(picked, there.CardTitlePlaceValue);
                    Assert.Equal(away == CardPlace.OnHover ? CardPlace.OnHover : CardTitles.IsBelow(picked) ? CardPlace.Below : CardPlace.Above, there.CardArrangement.PlaceOf(CardPart.Title));
                }
            }
        }

        Assert.Throws<ArgumentNullException>(() => PanelAreas.PlaceTitles(null!, TitlePlace.End));
    }

    // ---- The words of every kind of card ----

    /// <summary>
    /// The words of each kind of card with everything shown — as before the parts could be hidden — and with each single part
    /// hidden: exactly that piece goes.
    /// </summary>
    [Fact]
    public void Pieces_EveryKindOfCard_LosesOnlyTheHiddenOne()
    {
        var now = TestData.Now;
        var edited = Entry(ClipKind.RichText, "a", "Notepad++", title: "new 3", edited: now.AddMinutes(-2), formats: [ClipFormatNames.Html]);
        Check(CaptionPieces.ForEntry(edited, null, now), "Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted",
            (CardPart.App, "new 3 · 5 min ago · edited 2 min ago · formatted"),
            (CardPart.Document, "Notepad++ · 5 min ago · edited 2 min ago · formatted"),
            (CardPart.Time, "Notepad++ · new 3 · edited · formatted"),
            (CardPart.Edited, "Notepad++ · new 3 · 5 min ago · formatted"),
            (CardPart.Details, "Notepad++ · new 3 · 5 min ago · edited 2 min ago"));

        Check(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", app: null), null, now), "Unknown app · 5 min ago",
            (CardPart.App, "5 min ago"), (CardPart.Time, "Unknown app"));
        Check(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", app: null, origin: ClipOrigin.WindowsHistory), null, now), "5 min ago",
            (CardPart.Time, string.Empty), (CardPart.App, "5 min ago"));
        Check(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", "Notepad", origin: ClipOrigin.Edited), null, now), "Notepad · 5 min ago · edited",
            (CardPart.Edited, "Notepad · 5 min ago"), (CardPart.Time, "Notepad · edited"));
        Check(CaptionPieces.ForEntry(Entry(ClipKind.Image, "Image", "Snipping Tool", size: (1920, 1080)), null, now), "Snipping Tool · 5 min ago · 1920 × 1080",
            (CardPart.Details, "Snipping Tool · 5 min ago"));
        Check(CaptionPieces.ForEntry(Entry(ClipKind.Files, "a.txt\nb.txt", "Explorer"), null, now), "Explorer · 5 min ago · 2 files",
            (CardPart.Details, "Explorer · 5 min ago"));
        // Only the line that says the list was cut counts, not a name with the word in it.
        foreach (var (preview, words) in new (string, string)[]
        {
            ("BC-TEST one more.txt", "1 file"),
            ("one more\nb", "2 files"),
            ("a\nno more", "2 files"),
            ("a\n+3 more.txt", "2 files"),
            ("a\n+x more", "2 files"),
            ("+3 more", "1 file"),
            ("a\n+3 more\nb", "3 files"),
            ("a\nb\n+3 more", "3 files"),
            ("a\nb\nc\nd\ne\nno more", "6 files"),
            ("a\nb\nc\nd\ne\n+1 more", "many files"),
            ("one more\nb\nc\nd\ne\n+12 more", "many files"),
            (ContentClassifier.DescribeFiles([.. Enumerable.Range(1, 40).Select(i => $"{i} more")]), "40 files"),
            (ContentClassifier.DescribeFiles([.. Enumerable.Range(1, 41).Select(i => $"{i} more")]), "many files"),
        })
        {
            Assert.Equal(words, CaptionPieces.ForEntry(Entry(ClipKind.Files, preview, "Explorer"), null, now)[^1].Text);
        }

        Check(CaptionPieces.ForEntry(Entry(ClipKind.Files, "a\nb\nc\nd\ne\n+3 more", "Explorer"), null, now), "Explorer · 5 min ago · many files",
            (CardPart.Details, "Explorer · 5 min ago"));
        Check(CaptionPieces.ForEntry(Entry(ClipKind.Text, "C:\\a", "Explorer", paths: 1), null, now), "Explorer · 5 min ago · path",
            (CardPart.Details, "Explorer · 5 min ago"));

        // A merged tab's newer time stands for the last use, and an older one changes nothing.
        Assert.Equal("Notepad · 1 min ago", Line(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", "Notepad"), now.AddMinutes(-1), now), CardPlaces.AsShipped));
        Assert.Equal("Notepad · 5 min ago", Line(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", "Notepad"), now.AddMinutes(-9), now), CardPlaces.AsShipped));

        Check(CaptionPieces.ForPick(new EverythingPick(@"C:\a.txt", false, null, null, 3, now.AddMinutes(-5)), now), "Everything · 5 min ago · opened 3 times",
            (CardPart.App, "5 min ago · opened 3 times"), (CardPart.Time, "Everything · opened 3 times"), (CardPart.Details, "Everything · 5 min ago"));
        Check(CaptionPieces.ForPick(new EverythingPick(@"C:\a.txt", false, null, null, 1, null), now), "Everything · opened once",
            (CardPart.Time, "Everything · opened once"));

        var prompt = new PromptSummary
        {
            Id = 1, Agent = PromptAgent.ClaudeCode, TextHash = "x", Preview = "BC-TEST", Project = @"K:\source\website\", Sends = 3, ImageCount = 1,
            FirstSentUtc = now.AddDays(-1), LastSentUtc = now.AddMinutes(-5),
        };
        Check(CaptionPieces.ForPrompt(prompt, now), "Claude Code · website · 5 min ago · sent 3 times · 1 image",
            (CardPart.App, "website · 5 min ago · sent 3 times · 1 image"),
            (CardPart.Document, "Claude Code · 5 min ago · sent 3 times · 1 image"),
            (CardPart.Time, "Claude Code · website · sent 3 times · 1 image"),
            (CardPart.Details, "Claude Code · website · 5 min ago"));
        Check(CaptionPieces.ForPrompt(prompt with { Agent = PromptAgent.Codex, Project = "/home/me/site", Sends = 1, ImageCount = 0 }, now), "Codex · site · 5 min ago",
            (CardPart.Details, "Codex · site · 5 min ago"));
        Check(CaptionPieces.ForPrompt(prompt with { Project = null, Sends = 1, ImageCount = 0 }, now), "Claude Code · 5 min ago",
            (CardPart.Document, "Claude Code · 5 min ago"));

        Check(CaptionPieces.ForCommand(new ShellCommand(ShellKind.Cmd, "BC-TEST", 2, now.AddMinutes(-5), ShellSources.CmdName), now), "Command Prompt · 5 min ago · typed 2 times",
            (CardPart.App, "5 min ago · typed 2 times"), (CardPart.Time, "Command Prompt · typed 2 times"), (CardPart.Details, "Command Prompt · 5 min ago"));
        Check(CaptionPieces.ForCommand(new ShellCommand(ShellKind.PowerShell, "BC-TEST", 1, null, ShellSources.PowerShellName), now), "PowerShell · typed once",
            (CardPart.Time, "PowerShell · typed once"));

        Assert.Throws<ArgumentNullException>(() => CaptionPieces.ForEntry(null!, null, now));
        Assert.Throws<ArgumentNullException>(() => CaptionPieces.ForPick(null!, now));
        Assert.Throws<ArgumentNullException>(() => CaptionPieces.ForPrompt(null!, now));
        Assert.Throws<ArgumentNullException>(() => CaptionPieces.ForCommand(null!, now));

        static void Check(IReadOnlyList<CaptionPiece> pieces, string whole, params (CardPart Hidden, string Line)[] without)
        {
            Assert.Equal(whole, Line(pieces, CardPlaces.AsShipped));
            foreach (var (hidden, line) in without)
            {
                Assert.Equal(line, Line(pieces, CardPlaces.AsShipped.With(hidden, CardPlace.Hidden)));
            }
        }
    }

    // ---- The lines, at rest and under the mouse ----

    /// <summary>
    /// Every place of every word, with no title and with one in each of its places, shown, waiting or hidden, beside the app or
    /// instead of it, in two orders and with split lines: at rest each line holds exactly the words that stand there, in order,
    /// with the title where it belongs.
    /// </summary>
    [Fact]
    public void Compose_AtRest_EveryWordWhereItStands()
    {
        int cards = 0;
        foreach (var (title, arrangement) in EveryArrangementOfWords())
        {
            var shownTitle = arrangement.Places.ShowsAtRest(CardPart.Title) ? title : null;
            var place = shownTitle?.Place ?? arrangement.TitlePlace;
            var lines = CardCaption.Compose(title, Words, arrangement, held: false, UiText.English);
            foreach (bool below in new[] { false, true })
            {
                var line = below ? lines.Below : lines.Above;
                var expected = Words.OrderBy(piece => arrangement.Order.RankOf(piece.Part))
                    .Where(piece => arrangement.Places.Of(piece.Part) == (below ? CardPlace.Below : CardPlace.Above) && (shownTitle is not { HidesSource: true } || !piece.IsSource))
                    .Select(piece => (piece.Part, Text: arrangement.Places.ShowsAtRest(CardPart.Time) ? piece.Text : piece.TextWithoutTime ?? piece.Text))
                    .ToList();

                // On a split line the times stand at the edge, in the same order.
                bool split = arrangement.SideOf(below) == LineSide.Split;
                var edge = expected.Where(word => split && word.Part is CardPart.Time or CardPart.Edited).Select(word => word.Text).ToArray();
                var left = expected.Where(word => !split || word.Part is not (CardPart.Time or CardPart.Edited)).Select(word => word.Text).ToList();

                // A title of its own line takes the row itself when nothing else is left there.
                bool titleHere = shownTitle is not null && CardTitles.IsBelow(place) == below;
                bool ownLine = titleHere && expected.Count > 0 && place is TitlePlace.SecondLine or TitlePlace.BelowOwnLine;
                if (titleHere && !ownLine)
                {
                    left.Insert(place is TitlePlace.End or TitlePlace.BelowEnd ? left.Count : 0, shownTitle!.Text);
                }

                Assert.Equal(string.Join(" · ", left), WithoutFormatting(line.Before + line.Title + line.After));
                Assert.Equal(string.Join(" · ", edge), line.Edge);
                Assert.Equal(ownLine ? "Work" : string.Empty, line.SecondLine);
                Assert.Equal(titleHere && !ownLine, line.Title.Length > 0);
                Assert.Equal((left.Count > 0, left.Count + edge.Length > 0), (line.HasLeft, line.HasWords));
                Assert.Equal(string.Join(" · ", left.Concat(edge)), WithoutFormatting(line.Text));
            }

            cards++;
        }

        Assert.Equal(1024 * 37 * 4, cards);
    }

    /// <summary>
    /// The same arrangements under the mouse: every word and title that is not hidden shows, once; what showed at rest is on the
    /// same line, in the same order among itself, with the title in the same spot of it; what waited joins one line, in the
    /// order of the words; and no line ever opens above the content.
    /// </summary>
    [Fact]
    public void Compose_UnderTheMouse_KeepsWhatShows()
    {
        foreach (var (title, arrangement) in EveryArrangementOfWords())
        {
            var rest = CardCaption.Compose(title, Words, arrangement, held: false, UiText.English);
            var held = CardCaption.Compose(title, Words, arrangement, held: true, UiText.English);
            if (!arrangement.Places.AnyOnHover)
            {
                Assert.Equal(rest, held);
                continue;
            }

            var places = arrangement.Places;
            bool titleRests = title is not null && places.ShowsAtRest(CardPart.Title), titleComes = title is not null && places.Of(CardPart.Title) == CardPlace.OnHover;
            var (restAbove, restBelow, heldAbove, heldBelow) = (Said(rest.Above), Said(rest.Below), Said(held.Above), Said(held.Below));

            // Everything that is not hidden, once. An edit says its time only while the card shows one.
            var all = Words.Where(piece => places.Of(piece.Part) != CardPlace.Hidden && !(titleRests && title!.HidesSource && piece.IsSource))
                .Select(piece => places.Of(CardPart.Time) == CardPlace.Hidden ? piece.TextWithoutTime ?? piece.Text : piece.Text);
            Assert.Equal(all.Concat(titleRests || titleComes ? ["Work"] : []).Order(), heldAbove.Concat(heldBelow).Append(held.Above.SecondLine).Append(held.Below.SecondLine).Where(text => text.Length > 0).Order());

            // What showed is where it was. The edit's words may have gained their time.
            Assert.Equal(restAbove.Select(Plain), heldAbove.Select(Plain).Where(restAbove.Select(Plain).Contains));
            Assert.Equal(restBelow.Select(Plain), heldBelow.Select(Plain).Where(restBelow.Select(Plain).Contains));
            Assert.True(rest.Above.HasWords || !held.Above.HasWords, "A line opened above the content.");
            Assert.True(rest.Above.SecondLine == held.Above.SecondLine, "The title above went elsewhere, or came where it pushes the content down.");
            Assert.True(rest.Below.SecondLine.Length == 0 || rest.Below.SecondLine == held.Below.SecondLine, "The title below went elsewhere.");
            Assert.True(!rest.Below.HasWords || rest.Below.SecondLine.Length > 0 || held.Below.SecondLine.Length == 0, "A title pushed the line below down.");

            // One line gets all of what came.
            bool above = !held.Above.Equals(rest.Above), below = !held.Below.Equals(rest.Below);
            Assert.True(!(above && below) || places.Of(CardPart.Time) == CardPlace.OnHover || (titleComes && CardTitles.IsBelow(title!.Place!.Value) != rest.Below.HasWords), "Both lines changed.");

            // In the order of the words, the title aside.
            foreach (var line in new[] { heldAbove, heldBelow })
            {
                var ranks = line.Where(text => text != "Work").Select(text => arrangement.Order.RankOf(Words.Single(piece => piece.Text == text || piece.TextWithoutTime == text).Part)).ToArray();
                Assert.True(arrangement.AboveSide == LineSide.Split || ranks.SequenceEqual(ranks.Order()), "The words are out of order.");
            }
        }

        static string[] Said(CaptionLine line) => WithoutFormatting(line.Text).Split(" · ", StringSplitOptions.RemoveEmptyEntries);
        static string Plain(string text) => text.StartsWith("edited", StringComparison.Ordinal) ? "edited" : text;
    }

    /// <summary>
    /// The examples behind the rules, in words: where waiting words and waiting titles come up on a card with a line below, with
    /// one above alone, and without any.
    /// </summary>
    [Fact]
    public void Compose_UnderTheMouse_Examples()
    {
        // The owner's: the app and the time below, the details on hover join them there.
        Assert.Equal((string.Empty, "Notepad++ · 5 min ago", string.Empty, "Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted"),
            Both(null, below: [CardPart.App, CardPart.Time], onHover: [CardPart.Document, CardPart.Edited, CardPart.Details]));

        // No line below: they join the one above.
        Assert.Equal(("Notepad++ · 5 min ago", string.Empty, "Notepad++ · 5 min ago · edited 2 min ago · formatted", string.Empty),
            Both(null, below: [], onHover: [CardPart.Edited, CardPart.Details], hidden: [CardPart.Document]));

        // Nothing at rest: a line below the content, so the content stays put.
        Assert.Equal((string.Empty, string.Empty, string.Empty, "Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted"),
            Both(null, below: [], onHover: LineParts));

        // A title that shows keeps the row it has to itself, and the words join it there.
        Assert.Equal(("Work", string.Empty, "Work · Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted", string.Empty),
            Both(TitlePlace.SecondLine, below: [], onHover: LineParts));

        // A waiting title joins the line above when its place is there, else the line below, never a line of its own over the text.
        Assert.Equal(("Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted", string.Empty, "Work · Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted", string.Empty),
            Both(TitlePlace.SecondLine, below: [], onHover: [CardPart.Title]));
        Assert.Equal((string.Empty, "Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted", string.Empty, "Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted · Work"),
            Both(TitlePlace.End, below: LineParts, onHover: [CardPart.Title]));

        // The time on hover: an edit says when only then.
        Assert.Equal((string.Empty, "Notepad++ · edited", string.Empty, "Notepad++ · 5 min ago · edited 2 min ago"),
            Both(null, below: [CardPart.App, CardPart.Edited], onHover: [CardPart.Time], hidden: [CardPart.Document, CardPart.Details]));

        // A waiting title never takes the app away, one that shows does.
        var instead = new CardTitle("Work", TitlePlace.Start, HidesSource: true);
        var waiting = CardArrangement.AsShipped with { Places = CardPlaces.AsShipped.With(CardPart.Title, CardPlace.OnHover) };
        Assert.Equal("Work · Notepad++ · new 3 · 5 min ago · edited 2 min ago · formatted", WithoutFormatting(CardCaption.Compose(instead, Words, waiting, held: true, UiText.English).Above.Text));
        Assert.Equal("Work · 5 min ago · edited 2 min ago · formatted", WithoutFormatting(CardCaption.Compose(instead, Words, CardArrangement.AsShipped, held: true, UiText.English).Above.Text));

        static (string, string, string, string) Both(TitlePlace? title, IEnumerable<CardPart> below, IEnumerable<CardPart> onHover, params CardPart[] hidden)
        {
            var places = CardPlaces.From([.. hidden.Select(part => part.ToString())], [.. below.Select(part => part.ToString())], [.. onHover.Select(part => part.ToString())]);
            var arrangement = CardArrangement.AsShipped with { Places = places };
            var card = title is { } place ? new CardTitle("Work", place, false) : null;
            var rest = CardCaption.Compose(card, Words, arrangement, held: false, UiText.English);
            var held = CardCaption.Compose(card, Words, arrangement, held: true, UiText.English);
            return (WithoutFormatting(rest.Above.Text), WithoutFormatting(rest.Below.Text), WithoutFormatting(held.Above.Text), WithoutFormatting(held.Below.Text));
        }
    }

    /// <summary>
    /// A title without a place of its own stands where Settings puts titles, one with a place of its own stays there; the words at
    /// a split line's edge are a right-to-left embedding of their own in Hebrew, as the rest of the line is; and as cards ship,
    /// the line is what the composer made before parts had places.
    /// </summary>
    [Fact]
    public void Compose_PlacesAndLanguages()
    {
        foreach (var place in Enum.GetValues<TitlePlace>())
        {
            var follows = CardArrangement.AsShipped with { TitlePlace = place };
            Assert.Equal(
                CardCaption.Compose(new CardTitle("Work", place, false), Words, CardArrangement.AsShipped, held: false, UiText.English),
                CardCaption.Compose(new CardTitle("Work", null, false), Words, follows, held: false, UiText.English));
            Assert.Equal(
                CardCaption.Compose(new CardTitle("Work", TitlePlace.End, false), Words, CardArrangement.AsShipped, held: false, UiText.English),
                CardCaption.Compose(new CardTitle("Work", TitlePlace.End, false), Words, follows, held: false, UiText.English));

            // The viewer's header is one line: a title counts by its place on a line, not by its side.
            Assert.Equal(
                CardCaption.Compose(new CardTitle("Work", CardTitles.OnSide(place, below: false), false), Words, CardArrangement.AsShipped).Above.Text,
                CardCaption.WholeLine(new CardTitle("Work", place, false), Words));
        }

        foreach (var language in new[] { UiText.English, Hebrew })
        {
            foreach (var place in new[] { TitlePlace.Start, TitlePlace.End, TitlePlace.SecondLine })
            {
                foreach (bool hides in new[] { false, true })
                {
                    var title = new CardTitle("Work", place, hides);
                    var lines = CardCaption.Compose(title, Words, CardArrangement.AsShipped, held: false, language);
                    Assert.Equal(CardCaption.Compose(title, ["Notepad++", "new 3"], ["5 min ago", "edited 2 min ago", "formatted"], language), lines.Above);
                    Assert.Equal(CaptionLine.Empty, lines.Below);
                }
            }
        }

        var split = CardCaption.Compose(null, Words, CardArrangement.AsShipped with { AboveSide = LineSide.Split }, held: false, Hebrew).Above;
        Assert.Equal("\u202B5 min ago · edited 2 min ago\u202C", split.Edge);
        Assert.Equal("Notepad++ · new 3 · formatted", WithoutFormatting(split.Before));
        Assert.StartsWith("\u202B", split.Before, StringComparison.Ordinal);
        Assert.EndsWith("\u202C", split.Before, StringComparison.Ordinal);

        Assert.Equal(CardLines.None, CardCaption.Compose(null, [], CardArrangement.AsShipped, held: true, UiText.English));
        Assert.False(CardLines.None.HasWords);
        Assert.Equal("Work", WithoutFormatting(CardCaption.WholeLine(new CardTitle("Work", null, false), [])));
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, null!, CardArrangement.AsShipped, false, UiText.English));
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, Words, null!, false, UiText.English));
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, Words, CardArrangement.AsShipped, false, null!));
        Assert.Throws<ArgumentNullException>(() => CardCaption.WholeLine(null, null!));
    }

    /// <summary>Every word a card can have, as pieces, each part once.</summary>
    private static readonly CaptionPiece[] Words =
    [
        new(CardPart.App, "Notepad++"), new(CardPart.Document, "new 3"), new(CardPart.Time, "5 min ago"),
        new(CardPart.Edited, "edited 2 min ago", "edited"), new(CardPart.Details, "formatted"),
    ];

    /// <summary>
    /// Every place of every word (1,024 choices), each with no title and with one in each of its six places, beside the app or
    /// instead of it, shown, waiting or hidden, in the order words ship in and in another, with both lines from the left and with
    /// both split.
    /// </summary>
    /// <returns>1,024 × 37 × 4 titles and arrangements.</returns>
    private static IEnumerable<(CardTitle? Title, CardArrangement Arrangement)> EveryArrangementOfWords()
    {
        var another = CardWordOrder.From(["Time", "Details", "App"]);
        var titles = new List<(CardTitle?, CardPlace)> { (null, CardPlace.Above) };
        titles.AddRange(from place in Enum.GetValues<TitlePlace>() from hides in new[] { false, true } from shows in new[] { CardPlace.Above, CardPlace.OnHover, CardPlace.Hidden }
            select ((CardTitle?)new CardTitle("Work", place, hides), shows));
        for (int code = 0; code < 1 << (2 * LineParts.Length); code++)
        {
            var places = CardPlaces.AsShipped;
            for (int i = 0; i < LineParts.Length; i++)
            {
                places = places.With(LineParts[i], (CardPlace)((code >> (2 * i)) & 3));
            }

            foreach (var (title, shows) in titles)
            {
                foreach (var side in new[] { LineSide.Left, LineSide.Split })
                {
                    foreach (var order in new[] { CardWordOrder.AsShipped, another })
                    {
                        yield return (title, CardArrangement.AsShipped with { Places = places.With(CardPart.Title, shows), Order = order, AboveSide = side, BelowSide = side });
                    }
                }
            }
        }
    }

    // ---- The examples ----

    /// <summary>
    /// The owner's "ensure all the kind of boxes previewed" (2026-12-22) and "a preview in each area" (2026-12-24): the examples
    /// beside a table show every part the table lists, those beside the lines a word of either side of a split line, those beside
    /// the titles a title each; and all areas together show every kind of card the panel lists, a prompt too.
    /// </summary>
    [Fact]
    public void Samples_ShowEveryPartOfTheirArea()
    {
        foreach (var group in CardParts.Groups)
        {
            var samples = CardSamples.For(PanelAreas.Of(group), TestData.Now);
            foreach (var part in CardParts.In(group))
            {
                Assert.True(samples.Any(sample => Shows(sample, part)), $"No example beside {group} shows {part}: its circles would change nothing the user can see there.");
            }
        }

        // The words nearly every card has, on each of them; a split line has some at either end.
        var lines = CardSamples.For(PanelArea.Lines, TestData.Now);
        Assert.All(new[] { CardPart.App, CardPart.Time, CardPart.Details }, part => Assert.All(lines, sample => Assert.True(Shows(sample, part))));
        Assert.All(CardSamples.For(PanelArea.Titles, TestData.Now), sample => Assert.True(Shows(sample, CardPart.Title) && Shows(sample, CardPart.App)));
        Assert.All(CardSamples.For(PanelArea.Titles, TestData.Now, titlesHideSource: true), sample => Assert.True(Shows(sample, CardPart.Title) && sample.Entry!.Title!.HidesSource));

        var all = CardSamples.All(TestData.Now);
        Assert.Equal(Enum.GetValues<ClipKind>().Order(), all.Where(sample => sample.Entry is not null).Select(sample => sample.Entry!.Kind).Distinct().Order());
        Assert.Single(all, sample => sample.Prompt is not null);
        Assert.All(all, sample => Assert.Equal(1, (sample.Entry is null ? 0 : 1) + (sample.Prompt is null ? 0 : 1) + (sample.Command is null ? 0 : 1)));
        Assert.Throws<InvalidOperationException>(() => new CardSample { Caption = "BC-TEST" }.Pieces(TestData.Now));
        Assert.NotEmpty(new CardSample { Caption = "BC-TEST", Command = new ShellCommand(ShellKind.Cmd, "BC-TEST", 2, TestData.Now, ShellSources.CmdName) }.Pieces(TestData.Now));
    }

    /// <summary>
    /// "And the hover with mouse ontop of it example should be the last below. / Above each example have a small text saying what
    /// this example is of" (the owner, 2026-12-24): each area of the cards ends with its last example once more, under the mouse,
    /// and every example says what it is. The panel itself is what the other two areas show.
    /// </summary>
    [Fact]
    public void Samples_EndWithTheOneUnderTheMouse()
    {
        foreach (var area in PanelAreas.All)
        {
            var samples = CardSamples.For(area, TestData.Now);
            if (area is PanelArea.SearchBox or PanelArea.BottomBar)
            {
                Assert.Empty(samples);
                continue;
            }

            Assert.InRange(samples.Count, 2, 4);
            Assert.Equal([samples.Count - 1], Enumerable.Range(0, samples.Count).Where(i => samples[i].UnderMouse));
            Assert.Equal(samples[^2] with { Caption = samples[^1].Caption, UnderMouse = true }, samples[^1]);
            Assert.All(samples, sample => Assert.False(string.IsNullOrWhiteSpace(sample.Caption)));
            Assert.Equal(samples.Count, samples.Select(sample => sample.Caption).Distinct().Count());
        }
    }

    /// <summary>
    /// The examples read in every language: their made-up words and what is said over them come from its catalog, the long one is a
    /// week of its day names, cut after three, and every one was copied minutes ago.
    /// </summary>
    [Fact]
    public void Samples_ReadInEveryLanguage()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            var english = CardSamples.All(TestData.Now);
            foreach (var language in UiText.AllShipped)
            {
                UiText.Language = language.Tag;
                var samples = CardSamples.All(TestData.Now);
                var week = Assert.Single(samples, sample => sample.Entry?.Preview.Split('\n').Length == 7);
                Assert.Equal(7, week.Entry!.Preview.Split('\n').Distinct().Count());
                Assert.True(CardPreview.For(week.Entry.Preview, week.Lines).IsCut);
                Assert.Contains(samples, sample => sample.Entry?.Title?.Text == UiText.Translate("Your title"));
                Assert.Contains(samples, sample => sample.Entry?.Preview == UiText.Translate("Formatted text"));
                Assert.All(samples, sample => Assert.Contains(sample.Pieces(TestData.Now), piece => piece.Part == CardPart.Time && piece.Text.Any(char.IsAsciiDigit)));
                if (language.Tag != "en")
                {
                    Assert.All(samples.Zip(english), pair => Assert.NotEqual(pair.Second.Caption, pair.First.Caption));
                    Assert.DoesNotContain(samples, sample => sample.Entry?.Title?.Text == "Your title");
                    Assert.DoesNotContain("Monday", week.Entry.Preview, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>
    /// The example under "A text you edited" is a text after the edit. It once took its words from the name of the editor's own
    /// box, the text that is being edited: both were "Edited text" in English, one English text is one entry of the catalogs, and
    /// every translation had been made for the box. Two meanings need two English texts.
    /// </summary>
    /// <param name="tag">The language.</param>
    /// <param name="expected">What the example reads.</param>
    [Theory]
    [InlineData("en", "Edited text")]
    [InlineData("zh-Hans", "编辑过的文本")]
    [InlineData("ru", "Изменённый текст")]
    [InlineData("es", "Texto editado")]
    [InlineData("he", "טקסט ערוך")]
    public void EditedSample_IsATextAfterTheEdit(string tag, string expected)
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = tag;
            string caption = UiText.Translate("A text you edited");
            var sample = Assert.Single(CardSamples.For(PanelArea.Copy, TestData.Now), sample => sample.Caption == caption);
            Assert.Equal(expected, WithoutFormatting(sample.Entry!.Preview));
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>Whether an example shows a part while every part stands where it ships.</summary>
    /// <param name="sample">The example.</param>
    /// <param name="part">The part.</param>
    /// <returns><see langword="true"/> when it is on the card.</returns>
    private static bool Shows(CardSample sample, CardPart part)
    {
        if (LineParts.Contains(part))
        {
            return sample.Pieces(TestData.Now).Any(piece => piece.Part == part);
        }

        var entry = sample.Entry;
        var lines = CardCaption.Compose(entry?.Title, sample.Pieces(TestData.Now), CardArrangement.AsShipped);
        bool isCut = entry is not null && CardPreview.For(entry.Preview, sample.Lines).IsCut;
        var facts = LineFacts.Of(lines);
        var layout = CardLayout.For(
            new CardFacts(entry?.Kind ?? ClipKind.Text, sample.HasDraft, entry is not null && entry.GroupIds.Any(id => sample.Groups.Any(group => group.Id == id)), entry?.IsPinned == true, isCut),
            CardArrangement.AsShipped, facts, facts, isHeld: false);
        return part switch
        {
            CardPart.TypeIcon => layout.TypeIcon.Shows,
            CardPart.Title => lines.Above.Title.Length > 0,
            CardPart.UnsavedEdit => layout.UnsavedEdit.Shows,
            CardPart.Groups => layout.Groups.Shows,
            CardPart.Pin => layout.Pin.Shows,
            CardPart.Text => layout.Text,
            CardPart.MoreLine => layout.MoreLine,
            CardPart.TextEye => layout.TextEye,
            CardPart.Picture => layout.Picture,
            CardPart.PictureEye => layout.PictureEye,
            CardPart.Color => layout.Color,
            CardPart.ColorCode => layout.ColorCode,
            _ => false,
        };
    }

    /// <summary>The text of the line above the content of a card without a title, in English.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="places">Where the parts stand: above, or hidden.</param>
    /// <returns>The text.</returns>
    private static string Line(IReadOnlyList<CaptionPiece> pieces, CardPlaces places) =>
        CardCaption.Compose(null, pieces, CardArrangement.AsShipped with { Places = places }, held: false, UiText.English).Above.Text;

    /// <summary>A text without direction controls, isolates and marks, so rows compare by their words.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words alone.</returns>
    private static string WithoutFormatting(string text) =>
        string.Concat(text.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format));

    /// <summary>An entry copied five minutes before the tests' clock.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="preview">Its preview.</param>
    /// <param name="app">The app it came from, or <see langword="null"/>.</param>
    /// <param name="title">The document inside the app, or <see langword="null"/>.</param>
    /// <param name="edited">When it was edited, or <see langword="null"/>.</param>
    /// <param name="origin">Where it was first created from.</param>
    /// <param name="size">A picture's size, or <see langword="null"/>.</param>
    /// <param name="paths">How many paths its text consists of.</param>
    /// <param name="formats">Its stored formats.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Entry(
        ClipKind kind,
        string preview,
        string? app,
        string? title = null,
        DateTimeOffset? edited = null,
        ClipOrigin origin = ClipOrigin.Captured,
        (int Width, int Height)? size = null,
        int paths = 0,
        string[]? formats = null) => new()
    {
        Id = 1,
        Kind = kind,
        Preview = preview,
        CreatedUtc = TestData.Now.AddMinutes(-5),
        LastUsedUtc = TestData.Now.AddMinutes(-5),
        SourceAppName = app,
        SourceTitle = title,
        EditedUtc = edited,
        Origin = origin,
        ImageWidth = size?.Width,
        ImageHeight = size?.Height,
        PathCount = paths,
        FormatNames = formats ?? [],
    };
}
