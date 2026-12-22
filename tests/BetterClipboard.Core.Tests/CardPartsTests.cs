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
/// Settings › Panel › What cards show (CLAUDE.md §2.87; issue #20): the stored list of hidden parts, the groups, the first line
/// without the hidden pieces for every kind of card, and the sample cards Settings draws. What a card then draws and where is
/// <see cref="CardLayoutTests"/>'.
/// </summary>
public sealed class CardPartsTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>The Hebrew catalog, for the right-to-left rows.</summary>
    private static UiLanguage Hebrew => UiText.AllShipped.Single(language => language.Tag == "he");

    /// <summary>The parts that are pieces of the first line, in its order; every subset of them is tried.</summary>
    private static readonly CardPart[] LineParts = [CardPart.App, CardPart.Document, CardPart.Time, CardPart.Edited, CardPart.Details];

    // ---- The setting ----

    /// <summary>
    /// A new install shows everything, and so does a settings file written before the setting existed, which loads without being
    /// set aside; a set nobody filled hides nothing either.
    /// </summary>
    [Fact]
    public void Defaults_EveryPartShows()
    {
        Assert.Empty(new AppSettings().HiddenCardParts);
        Assert.Equal(CardPartSet.Everything, new AppSettings().CardPartsShown);
        Assert.Equal(default, CardPartSet.Everything);
        Assert.All(CardParts.All, part => Assert.True(CardPartSet.Everything.Shows(part)));

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50, \"LinesPerCard\": 7 }");
        var loaded = new SettingsStore(path).Load();
        Assert.Empty(loaded.HiddenCardParts);
        Assert.Equal(7, loaded.LinesPerCard);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));
    }

    /// <summary>
    /// Each part alone, all of them, and none survive a save and a load by name; the derived set is never written, and hiding
    /// parts touches no other setting.
    /// </summary>
    [Fact]
    public void Setting_RoundTripsEveryPart()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        foreach (var part in CardParts.All)
        {
            var store = new SettingsStore(path);
            store.Load();
            store.Update(s => s with { LinesPerCard = 9, HiddenCardParts = CardParts.WithShown([], part, shown: false) });
            var loaded = new SettingsStore(path).Load();
            Assert.Equal([part.ToString()], loaded.HiddenCardParts);
            Assert.Equal(9, loaded.LinesPerCard);
            Assert.Equal(CardParts.All.Where(other => other != part), CardParts.All.Where(loaded.CardPartsShown.Shows));
            File.Delete(path);
        }

        var all = new SettingsStore(path);
        all.Load();
        all.Update(s => s with { HiddenCardParts = CardParts.All.Select(part => part.ToString()).ToArray() });
        var json = File.ReadAllText(path);
        Assert.DoesNotContain(nameof(AppSettings.CardPartsShown), json, StringComparison.Ordinal);
        using (var file = JsonDocument.Parse(json))
        {
            Assert.Equal(CardParts.All.Count, file.RootElement.GetProperty(nameof(AppSettings.HiddenCardParts)).GetArrayLength());
        }

        Assert.All(CardParts.All, part => Assert.False(new SettingsStore(path).Load().CardPartsShown.Shows(part)));
    }

    /// <summary>
    /// A hand-edited list becomes canonical: any letter case, spaces, repeats and any order read as the parts they name; a typo,
    /// a number, a blank, a list in one string and a newer version's part are dropped, and nothing throws or sets the file aside.
    /// </summary>
    [Fact]
    public void Setting_HandEditedNames_AreReadLeniently()
    {
        Assert.Equal(["TypeIcon", "Time", "Pin"], CardParts.Normalize(["pin", " TIME ", "typeicon", "Pin", "time"]));
        Assert.Empty(CardParts.Normalize(["Clock", "3", "99", "-1", "", "   ", "Time, Pin", "SomethingNewer", null!]));
        Assert.Empty(CardParts.Normalize(null));
        Assert.Equal(CardPartSet.Everything, CardPartSet.FromHidden(null));

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"MaxItems\": 50, \"HiddenCardParts\": [ \"time\", null, \"Newer\", \"APP\", \"time\" ] }");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal(["App", "Time"], loaded.HiddenCardParts);
        Assert.Equal(50, loaded.MaxItems);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));

        Assert.False(CardParts.TryParse("7", out _));
        Assert.True(CardParts.TryParse(" moreLINE ", out var line));
        Assert.Equal(CardPart.MoreLine, line);
    }

    /// <summary>Random lists of names, known and not: normalizing keeps exactly the known ones, in Settings' order, and does so once.</summary>
    [Fact]
    public void Normalize_RandomLists_IsCanonicalAndIdempotent()
    {
        var random = new Random(2087);
        string[] pool = [.. CardParts.All.Select(part => part.ToString()), "pin", "TEXT", "nope", "", " Color ", "12"];
        for (int run = 0; run < 5_000; run++)
        {
            var names = Enumerable.Range(0, random.Next(0, 25)).Select(_ => pool[random.Next(pool.Length)]).ToArray();
            var once = CardParts.Normalize(names);
            Assert.Equal(once, CardParts.Normalize(once));
            Assert.Equal(CardPartSet.FromHidden(names), CardPartSet.FromHidden(once));
            Assert.Equal(once, CardParts.ToHidden(CardPartSet.FromHidden(once)));
            Assert.Equal(CardParts.All.Select(part => part.ToString()).Where(name => names.Any(n => string.Equals(n.Trim(), name, StringComparison.OrdinalIgnoreCase))), once);
        }
    }

    /// <summary>
    /// The parts' names are stored: renaming or removing one would show that part again for everyone who hid it. A set holds a
    /// bit per part, so there is room for thirty-two.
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
    /// A group's box hides or shows all of its parts and none of the others, whatever was hidden before; it reads ticked, empty
    /// or a dash as its parts do.
    /// </summary>
    [Fact]
    public void GroupBox_ChangesItsPartsAlone()
    {
        string[] before = ["Time", "Pin", "Picture"];
        foreach (var group in CardParts.Groups)
        {
            var others = before.Where(name => CardParts.TryParse(name, out var part) && CardParts.GroupOf(part) != group).ToArray();
            var hidden = CardParts.WithShown(before, group, shown: false);
            Assert.Equal(CardParts.Normalize([.. others, .. CardParts.In(group).Select(part => part.ToString())]), hidden);
            Assert.False(CardParts.StateOf(CardPartSet.FromHidden(hidden), group));

            var shown = CardParts.WithShown(hidden, group, shown: true);
            Assert.Equal(CardParts.Normalize(others), shown);
            Assert.True(CardParts.StateOf(CardPartSet.FromHidden(shown), group));
            Assert.Null(CardParts.StateOf(CardPartSet.FromHidden(before), group));
        }

        // Issue #20's request in one click: the first line, and nothing the user put on the cards.
        Assert.Equal(["TypeIcon", "App", "Document", "Time", "Edited", "Details"], CardParts.WithShown([], CardPartGroup.FirstLine, shown: false));
    }

    // ---- The first line of every kind of card ----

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
        Assert.Equal("Notepad · 1 min ago", Line(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", "Notepad"), now.AddMinutes(-1), now), CardPartSet.Everything));
        Assert.Equal("Notepad · 5 min ago", Line(CaptionPieces.ForEntry(Entry(ClipKind.Text, "a", "Notepad"), now.AddMinutes(-9), now), CardPartSet.Everything));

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
            Assert.Equal(whole, Line(pieces, CardPartSet.Everything));
            foreach (var (hidden, line) in without)
            {
                Assert.Equal(line, Line(pieces, CardPartSet.Everything.With(hidden, shown: false)));
            }
        }
    }

    /// <summary>
    /// Every subset of the first line's parts, with and without a title in each of its places, in English and in Hebrew: the
    /// line is the shown pieces in order, with the title where it belongs, and is empty exactly when nothing of it is left. With
    /// everything shown it is what the composer made before the parts existed.
    /// </summary>
    [Fact]
    public void Compose_EverySubsetOfParts_ShowsExactlyTheOthers()
    {
        CaptionPiece[] pieces =
        [
            new(CardPart.App, "Notepad++"), new(CardPart.Document, "new 3"), new(CardPart.Time, "5 min ago"),
            new(CardPart.Edited, "edited 2 min ago", "edited"), new(CardPart.Details, "formatted"), new(CardPart.Details, string.Empty),
        ];
        CardTitle?[] titles =
        [
            null, .. from place in Enum.GetValues<TitlePlace>() from hides in new[] { false, true } select new CardTitle("Work", place, hides),
        ];
        int lines = 0;
        foreach (var language in new[] { UiText.English, Hebrew })
        {
            foreach (var title in titles)
            {
                for (int bits = 0; bits < 1 << (LineParts.Length + 1); bits++)
                {
                    var parts = CardPartSet.Everything.With(CardPart.Title, (bits & (1 << LineParts.Length)) == 0);
                    for (int i = 0; i < LineParts.Length; i++)
                    {
                        parts = parts.With(LineParts[i], (bits & (1 << i)) == 0);
                    }

                    var shownTitle = parts.Shows(CardPart.Title) ? title : null;
                    var expected = pieces
                        .Where(piece => parts.Shows(piece.Part) && piece.Text.Length > 0 && (shownTitle is not { HidesSource: true } || !piece.IsSource))
                        .Select(piece => parts.Shows(CardPart.Time) ? piece.Text : piece.TextWithoutTime ?? piece.Text)
                        .ToList();

                    // A title of its own line takes the first one when nothing else is left there.
                    bool ownLine = shownTitle is { Place: TitlePlace.SecondLine } && expected.Count > 0;
                    if (shownTitle is not null && !ownLine)
                    {
                        expected.Insert(shownTitle.Place == TitlePlace.End ? expected.Count : 0, shownTitle.Text);
                    }

                    var line = CardCaption.Compose(title, pieces, parts, language);
                    Assert.Equal(string.Join(" · ", expected), WithoutFormatting(line.Text));
                    Assert.Equal(expected.Count > 0, line.HasWords);
                    Assert.Equal(ownLine ? "Work" : string.Empty, line.SecondLine);
                    lines++;
                }

                Assert.Equal(
                    CardCaption.Compose(title, ["Notepad++", "new 3"], ["5 min ago", "edited 2 min ago", "formatted"], language),
                    CardCaption.Compose(title, pieces, CardPartSet.Everything, language));
            }
        }

        Assert.Equal(2 * 7 * 64, lines);
        Assert.Throws<ArgumentNullException>(() => CardCaption.Compose(null, null!, CardPartSet.Everything, UiText.English));
    }

    // ---- The sample cards ----

    /// <summary>
    /// The owner's "ensure all the kind of boxes previewed" (2026-12-22), both ways: every box has a sample that shows its part,
    /// and every kind of card the panel lists is among the samples, a prompt and a command too.
    /// </summary>
    [Fact]
    public void Samples_ShowEveryPartAndEveryKind()
    {
        var samples = CardSamples.All(TestData.Now);
        foreach (var part in CardParts.All)
        {
            Assert.True(samples.Any(sample => Shows(sample, part)), $"No sample card shows {part}: its box would change nothing the user can see.");
        }

        Assert.Equal(Enum.GetValues<ClipKind>().Order(), samples.Where(sample => sample.Entry is not null).Select(sample => sample.Entry!.Kind).Order());
        Assert.Single(samples, sample => sample.Prompt is not null);
        Assert.Single(samples, sample => sample.Command is not null);
        Assert.All(samples, sample => Assert.Equal(1, (sample.Entry is null ? 0 : 1) + (sample.Prompt is null ? 0 : 1) + (sample.Command is null ? 0 : 1)));
        Assert.Throws<InvalidOperationException>(() => new CardSample().Pieces(TestData.Now));
    }

    /// <summary>
    /// The samples read in every language: their made-up words come from its catalog, the long one is a week of its day names,
    /// cut after three, and every one was copied minutes ago.
    /// </summary>
    [Fact]
    public void Samples_ReadInEveryLanguage()
    {
        string previous = UiText.Language;
        try
        {
            foreach (var language in UiText.AllShipped)
            {
                UiText.Language = language.Tag;
                var samples = CardSamples.All(TestData.Now);
                var week = samples[0].Entry!;
                Assert.Equal(7, week.Preview.Split('\n').Distinct().Count());
                Assert.True(CardPreview.For(week.Preview, samples[0].Lines).IsCut);
                Assert.Equal(UiText.Translate("Your title"), week.Title!.Text);
                Assert.Contains(samples, sample => sample.Entry?.Preview == UiText.Translate("Formatted text"));
                Assert.All(samples, sample => Assert.Contains(sample.Pieces(TestData.Now), piece => piece.Part == CardPart.Time && piece.Text.Any(char.IsAsciiDigit)));
                if (language.Tag != "en")
                {
                    Assert.NotEqual("Your title", week.Title.Text);
                    Assert.DoesNotContain("Monday", week.Preview, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>Whether a sample card shows a part while every part is shown.</summary>
    /// <param name="sample">The sample.</param>
    /// <param name="part">The part.</param>
    /// <returns><see langword="true"/> when it is on the card.</returns>
    private static bool Shows(CardSample sample, CardPart part)
    {
        if (LineParts.Contains(part))
        {
            return sample.Pieces(TestData.Now).Any(piece => piece.Part == part);
        }

        var entry = sample.Entry;
        var line = CardCaption.Compose(entry?.Title, sample.Pieces(TestData.Now), CardPartSet.Everything);
        bool isCut = entry is not null && CardPreview.For(entry.Preview, sample.Lines).IsCut;
        var layout = CardLayout.For(
            new CardFacts(entry?.Kind ?? ClipKind.Text, line.HasWords, line.SecondLine.Length > 0, sample.HasDraft,
                entry is not null && entry.GroupIds.Any(id => sample.Groups.Any(group => group.Id == id)), entry?.IsPinned == true, isCut),
            CardPartSet.Everything);
        return part switch
        {
            CardPart.TypeIcon => layout.TypeIcon,
            CardPart.Title => line.Title.Length > 0 || line.SecondLine.Length > 0,
            CardPart.UnsavedEdit => layout.UnsavedEdit,
            CardPart.Groups => layout.Groups,
            CardPart.Pin => layout.Pin,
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

    /// <summary>The first line's text without a title, in English.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="parts">The parts shown.</param>
    /// <returns>The text.</returns>
    private static string Line(IReadOnlyList<CaptionPiece> pieces, CardPartSet parts) => CardCaption.Compose(null, pieces, parts, UiText.English).Text;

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
