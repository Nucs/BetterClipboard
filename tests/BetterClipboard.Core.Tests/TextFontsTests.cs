using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.TextView;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for Settings › Panel › Text font (CLAUDE.md §2.79): the settings' defaults, round trip and hand-edited values; the
/// places and their names; how each place finds its font (its own, then the text font, then the default, only fonts the app
/// can draw: Windows has them, and had them when the app started); the fonts of each view of the text viewer and the peek; the log's wording; and the rows of Settings' lists (the
/// default and the original font first, then Windows' fonts), the row a kept font stands at, and what a picked row keeps.
/// </summary>
public sealed class TextFontsTests : IDisposable
{
    /// <summary>The fonts of a made-up PC: Cascadia Mono and Consolas monospaced, Wingdings a symbol font, in shown order.</summary>
    private static readonly InstalledFont[] Installed =
    [
        new("Arial", "Arial", IsMonospaced: false, IsSymbol: false),
        new("Cascadia Mono", "Cascadia Mono", IsMonospaced: true, IsSymbol: false),
        new("Consolas", "Consolas", IsMonospaced: true, IsSymbol: false),
        new("MS Gothic", "ＭＳ ゴシック", IsMonospaced: true, IsSymbol: false),
        new("Segoe UI", "Segoe UI", IsMonospaced: false, IsSymbol: false),
        new("Wingdings", "Wingdings", IsMonospaced: false, IsSymbol: true),
    ];

    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The made-up PC's installed check: any of its fonts' names, in any letter case (as DirectWrite answers), and nothing
    /// else.
    /// </summary>
    /// <param name="family">The name asked about.</param>
    /// <returns>Whether the made-up PC has it.</returns>
    private static bool OnThisPc(string family) =>
        Installed.Any(font => string.Equals(font.Name, family, StringComparison.OrdinalIgnoreCase)
            || string.Equals(font.DisplayName, family, StringComparison.OrdinalIgnoreCase));

    /// <summary>A PC without Cascadia Mono (Windows 10): every other font of the made-up PC.</summary>
    /// <param name="family">The name asked about.</param>
    /// <returns>Whether that PC has it.</returns>
    private static bool WithoutCascadia(string family) =>
        OnThisPc(family) && !string.Equals(family, TextFonts.PreferredDefault, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A new install, and a settings file from before the card existed, draw every place in the default font: Cascadia Mono
    /// where Windows has it, else Consolas (what the panel and the viewer drew in until the card came).
    /// </summary>
    [Fact]
    public void Defaults_EveryPlaceInTheDefaultFont_AlsoForAFileFromBefore()
    {
        var fresh = new AppSettings();
        Assert.Null(fresh.TextFont);
        Assert.Empty(fresh.TextFontsByPlace);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\" }");
        var old = new SettingsStore(path).Load();
        Assert.Null(old.TextFont);
        Assert.Empty(old.TextFontsByPlace);

        Assert.Equal(TextFontSet.AllDefault("Cascadia Mono"), TextFonts.Resolve(old.TextFont, old.TextFontsByPlace, OnThisPc));
        Assert.Equal(TextFontSet.AllDefault("Consolas"), TextFonts.Resolve(old.TextFont, old.TextFontsByPlace, WithoutCascadia));
        Assert.Equal("Cascadia Mono", TextFonts.DefaultFamily(OnThisPc));
        Assert.Equal("Consolas", TextFonts.DefaultFamily(WithoutCascadia));
        Assert.Equal("Consolas", TextFonts.DefaultFamily(_ => false));
    }

    /// <summary>
    /// The text font and the places' fonts survive a reload under their own names (places by name, never by number); a
    /// hand-edited file is cleaned without being set aside: names trimmed, unusable names and unknown places dropped, a place
    /// written twice kept once, a null map read as empty.
    /// </summary>
    [Fact]
    public void Settings_RoundTripUnderTheirNames_AndHandEditedValuesAreCleaned()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with
        {
            TextFont = "Segoe UI",
            TextFontsByPlace = new Dictionary<string, string> { ["AsCopied"] = "Courier New", ["Cards"] = "Consolas" },
        });

        var read = new SettingsStore(path).Load();
        Assert.Equal("Segoe UI", read.TextFont);
        Assert.Equal(["Cards", "AsCopied"], read.TextFontsByPlace.Keys);
        Assert.Equal("Consolas", read.TextFontsByPlace["Cards"]);
        Assert.Equal("Courier New", read.TextFontsByPlace["AsCopied"]);
        string file = File.ReadAllText(path);
        Assert.Contains("\"TextFont\": \"Segoe UI\"", file, StringComparison.Ordinal);
        Assert.Contains("\"Cards\": \"Consolas\"", file, StringComparison.Ordinal);
        Assert.Contains("\"AsCopied\": \"Courier New\"", file, StringComparison.Ordinal);

        File.WriteAllText(
            path,
            "{ \"TextFont\": \"  Arial  \", \"TextFontsByPlace\": { \"peek\": \"Consolas\", \"Nowhere\": \"Arial\", \"Code\": \"a,b\", "
            + "\"editor\": \"   \", \"CARDS\": \" Lucida Console \", \"cards\": \"Other\", \"3\": \"Arial\" } }");
        var edited = new SettingsStore(path).Load();
        Assert.Equal("Arial", edited.TextFont);
        Assert.Equal(["Cards", "Peek"], edited.TextFontsByPlace.Keys);
        Assert.Equal("Lucida Console", edited.TextFontsByPlace["Cards"]);
        Assert.Equal("Consolas", edited.TextFontsByPlace["Peek"]);

        File.WriteAllText(path, "{ \"TextFont\": \"x#y\", \"TextFontsByPlace\": null }");
        var nulls = new SettingsStore(path).Load();
        Assert.Null(nulls.TextFont);
        Assert.Empty(nulls.TextFontsByPlace);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));
    }

    /// <summary>The names a font is kept under: trimmed, never blank, too long, or holding what XAML reads as a list or a file.</summary>
    /// <param name="name">A name as written.</param>
    /// <param name="expected">The name kept, or <see langword="null"/>.</param>
    [Theory]
    [MemberData(nameof(NameCases))]
    public void NormalizeName_KeepsOnlyNamesAFontCanHave(string? name, string? expected) =>
        Assert.Equal(expected, TextFonts.NormalizeName(name));

    /// <summary>The names <see cref="NormalizeName_KeepsOnlyNamesAFontCanHave"/> checks, with the name kept for each.</summary>
    public static TheoryData<string?, string?> NameCases => new()
    {
        { null, null },
        { string.Empty, null },
        { "   ", null },
        { "Segoe UI", "Segoe UI" },
        { "  Cascadia Mono \t", "Cascadia Mono" },
        { "ＭＳ ゴシック", "ＭＳ ゴシック" },
        { "Cascadia Mono, Consolas", null },
        { "C:\\fonts\\x.ttf#X", null },
        { "Tab\tInside", null },
        { "Line\nBreak", null },
        { new string('x', TextFonts.MaxNameLength), new string('x', TextFonts.MaxNameLength) },
        { new string('x', TextFonts.MaxNameLength + 1), null },
        { " " + new string('x', TextFonts.MaxNameLength) + " ", new string('x', TextFonts.MaxNameLength) },
    };

    /// <summary>
    /// The six places, in Settings' order, under the names the settings file keeps them by: renaming a member would orphan
    /// every font saved for it, so the names are fixed here.
    /// </summary>
    [Fact]
    public void Places_AreTheSixInSettingsOrder_UnderFixedNames()
    {
        Assert.Equal(
            [TextFontPlace.Cards, TextFontPlace.Formatted, TextFontPlace.Code, TextFontPlace.AsCopied, TextFontPlace.Peek, TextFontPlace.Editor],
            TextFonts.Places);
        Assert.Equal(["Cards", "Formatted", "Code", "AsCopied", "Peek", "Editor"], TextFonts.Places.Select(TextFonts.PlaceName));
        foreach (var place in TextFonts.Places)
        {
            Assert.True(TextFonts.TryParsePlace(TextFonts.PlaceName(place), out var read));
            Assert.Equal(place, read);
        }
    }

    /// <summary>A place's name read leniently: any letter case and surrounding blanks, never a number or a list.</summary>
    /// <param name="name">A name as written.</param>
    /// <param name="expected">The place it names, or <see langword="null"/> for none.</param>
    [Theory]
    [MemberData(nameof(PlaceNameCases))]
    public void TryParsePlace_ReadsNamesOnly(string? name, TextFontPlace? expected)
    {
        bool found = TextFonts.TryParsePlace(name, out var place);
        Assert.Equal(expected is not null, found);
        if (expected is { } wanted)
        {
            Assert.Equal(wanted, place);
        }
    }

    /// <summary>The names <see cref="TryParsePlace_ReadsNamesOnly"/> checks, with the place each names.</summary>
    public static TheoryData<string?, TextFontPlace?> PlaceNameCases => new()
    {
        { "Cards", TextFontPlace.Cards },
        { "cards", TextFontPlace.Cards },
        { " AsCopied ", TextFontPlace.AsCopied },
        { "ASCOPIED", TextFontPlace.AsCopied },
        { "Editor", TextFontPlace.Editor },
        { "0", null },
        { "5", null },
        { "Card", null },
        { "Formatted, Code", null },
        { string.Empty, null },
        { null, null },
    };

    /// <summary>
    /// A place's font set and taken away again: the others kept, the map in Settings' order under canonical names, an
    /// unusable name read as "follow the text font", and the given map never changed.
    /// </summary>
    [Fact]
    public void WithPlaceFont_SetsAndClearsOnePlace()
    {
        var empty = new Dictionary<string, string>();
        var one = TextFonts.WithPlaceFont(empty, TextFontPlace.Peek, " Consolas ");
        Assert.Equal(["Peek"], one.Keys);
        Assert.Equal("Consolas", one["Peek"]);
        Assert.Empty(empty);

        var two = TextFonts.WithPlaceFont(one, TextFontPlace.Cards, "Arial");
        Assert.Equal(["Cards", "Peek"], two.Keys);
        Assert.Equal("Consolas", one["Peek"]);
        Assert.Single(one);

        var back = TextFonts.WithPlaceFont(two, TextFontPlace.Peek, null);
        Assert.Equal(["Cards"], back.Keys);
        Assert.Equal("Arial", back["Cards"]);
        Assert.Empty(TextFonts.WithPlaceFont(back, TextFontPlace.Cards, "a,b"));
        Assert.Equal("Arial", TextFonts.FontFor(new Dictionary<string, string> { ["cards"] = " Arial " }, TextFontPlace.Cards));
        Assert.Null(TextFonts.FontFor(null, TextFontPlace.Cards));
        Assert.Null(TextFonts.FontFor(back, TextFontPlace.Editor));
    }

    /// <summary>
    /// How each place finds its font: its own when Windows has it, else the text font when Windows has it, else the default;
    /// a font Windows lacks never reaches the screen, and the default is the PC's.
    /// </summary>
    /// <param name="textFont">The text font kept.</param>
    /// <param name="cards">The cards' own font kept.</param>
    /// <param name="cascadia">Whether the PC has Cascadia Mono.</param>
    /// <param name="expectedCards">The cards' font.</param>
    /// <param name="expectedOthers">Every other place's font.</param>
    [Theory]
    [MemberData(nameof(ResolveCases))]
    public void Resolve_OwnFontThenTextFontThenDefault(string? textFont, string? cards, bool cascadia, string expectedCards, string expectedOthers)
    {
        var byPlace = cards is null ? null : new Dictionary<string, string> { ["Cards"] = cards };
        var fonts = TextFonts.Resolve(textFont, byPlace, cascadia ? OnThisPc : WithoutCascadia);
        Assert.Equal(cascadia ? "Cascadia Mono" : "Consolas", fonts.DefaultFamily);
        Assert.Equal(expectedCards, fonts.Cards);
        foreach (var place in TextFonts.Places.Where(place => place != TextFontPlace.Cards))
        {
            Assert.Equal(expectedOthers, fonts.For(place));
        }
    }

    /// <summary>The cases <see cref="Resolve_OwnFontThenTextFontThenDefault"/> checks.</summary>
    public static TheoryData<string?, string?, bool, string, string> ResolveCases => new()
    {
        { null, null, true, "Cascadia Mono", "Cascadia Mono" },
        { null, null, false, "Consolas", "Consolas" },
        { "Segoe UI", null, true, "Segoe UI", "Segoe UI" },
        { "  Segoe UI ", null, false, "Segoe UI", "Segoe UI" },
        { "Fira Code", null, true, "Cascadia Mono", "Cascadia Mono" },
        { "Segoe UI", "Consolas", true, "Consolas", "Segoe UI" },
        { null, "Arial", false, "Arial", "Consolas" },
        { "Segoe UI", "Fira Code", true, "Segoe UI", "Segoe UI" },
        { "Gone", "Fira Code", true, "Cascadia Mono", "Cascadia Mono" },
        { "Cascadia Mono", null, false, "Consolas", "Consolas" },
        { "ＭＳ ゴシック", null, true, "ＭＳ ゴシック", "ＭＳ ゴシック" },
        { "a,b", "x#y", true, "Cascadia Mono", "Cascadia Mono" },
    };

    /// <summary>
    /// Each place's own font reaches only that place, and a set of fonts answers for every place; a member that is no place
    /// is refused.
    /// </summary>
    [Fact]
    public void Resolve_EachPlaceTakesItsOwnFont()
    {
        string[] fonts = ["Arial", "Consolas", "Segoe UI", "MS Gothic", "Wingdings", "Cascadia Mono"];
        var byPlace = TextFonts.Places.Zip(fonts).ToDictionary(pair => TextFonts.PlaceName(pair.First), pair => pair.Second);
        var resolved = TextFonts.Resolve("Segoe UI", byPlace, OnThisPc);
        foreach (var (place, font) in TextFonts.Places.Zip(fonts))
        {
            Assert.Equal(font, resolved.For(place));
        }

        Assert.Equal(
            new TextFontSet("Cascadia Mono", "Arial", "Consolas", "Segoe UI", "MS Gothic", "Wingdings", "Cascadia Mono"),
            resolved);
        Assert.Throws<ArgumentOutOfRangeException>(() => resolved.For((TextFontPlace)99));
        Assert.Throws<ArgumentNullException>(() => TextFonts.Resolve(null, null, null!));
    }

    /// <summary>
    /// The log's words: one font for every place in short (also when the names differ only in letter case), else each
    /// place with its font, in English.
    /// </summary>
    [Fact]
    public void Describe_NamesTheFontsForTheLog()
    {
        Assert.Equal("every place in Cascadia Mono", TextFontSet.AllDefault("Cascadia Mono").Describe());
        Assert.Equal(
            "every place in Segoe UI",
            new TextFontSet("Cascadia Mono", "Segoe UI", "segoe ui", "SEGOE UI", "Segoe UI", "Segoe UI", "Segoe UI").Describe());
        Assert.Equal(
            "cards Arial, Formatted Segoe UI, code and tables Consolas, As copied Cascadia Mono, hover peek Cascadia Mono, editor Cascadia Mono",
            new TextFontSet("Cascadia Mono", "Arial", "Segoe UI", "Consolas", "Cascadia Mono", "Cascadia Mono", "Cascadia Mono").Describe());
    }

    /// <summary>
    /// The fonts of each view: the peek in its own font; a drawn document's text in the Formatted font and its code and
    /// tables in the code font; code shown in color or re-indented in the code font; everything shown as copied (the As
    /// copied view, plain text, a Markdown text too long to draw) in the As copied font.
    /// </summary>
    [Fact]
    public void ForView_EachViewInItsPlacesFonts()
    {
        var fonts = new TextFontSet("Cascadia Mono", "Cards", "Formatted", "Code", "AsCopied", "Peek", "Editor");
        TextViewRendering View(string text, TextLanguage language, bool formatted) =>
            TextViewRendering.Create(TextViewSource.Create(text), language, formatted);

        var document = View("# BC-TEST\n\nSome **text**.\n\n| a | b |\n|---|---|\n| 1 | 2 |\n", TextLanguage.Markdown, formatted: true);
        Assert.True(document.IsDocument);
        Assert.Equal(("Formatted", "Code"), TextFonts.ForView(fonts, document, peek: false));
        Assert.Equal(("Peek", "Peek"), TextFonts.ForView(fonts, document, peek: true));

        var markdownAsCopied = View("# BC-TEST\n\ntext\n", TextLanguage.Markdown, formatted: false);
        Assert.Equal(("AsCopied", "AsCopied"), TextFonts.ForView(fonts, markdownAsCopied, peek: false));

        var csharp = View("public sealed class BcTest { private int count = 1; }\n", TextLanguage.CSharp, formatted: true);
        Assert.NotEmpty(csharp.Tokens);
        Assert.Equal(("Code", "Code"), TextFonts.ForView(fonts, csharp, peek: false));
        Assert.Equal(("AsCopied", "AsCopied"), TextFonts.ForView(fonts, View("public class BcTest { }\n", TextLanguage.CSharp, formatted: false), peek: false));

        var json = View("{\"bc\":\"test\",\"n\":[1,2,3]}", TextLanguage.Json, formatted: true);
        Assert.True(json.IsReindented);
        Assert.Equal(("Code", "Code"), TextFonts.ForView(fonts, json, peek: false));

        var plain = View("BC-TEST plain text\nsecond line\n", TextLanguage.PlainText, formatted: true);
        Assert.Equal(("AsCopied", "AsCopied"), TextFonts.ForView(fonts, plain, peek: false));
        Assert.Equal(("Peek", "Peek"), TextFonts.ForView(fonts, plain, peek: true));

        var tooLong = View("# BC-TEST\n" + new string('x', 100_001), TextLanguage.Markdown, formatted: true);
        Assert.False(tooLong.IsDocument);
        Assert.Equal(("AsCopied", "AsCopied"), TextFonts.ForView(fonts, tooLong, peek: false));

        Assert.Throws<ArgumentNullException>(() => TextFonts.ForView(null!, plain, peek: false));
        Assert.Throws<ArgumentNullException>(() => TextFonts.ForView(fonts, null!, peek: false));
    }

    /// <summary>
    /// The text font's list: the default font and the original one first (the owner's "proposed at the top"), then every
    /// font Windows has but those two, in the order given and under their shown names, with their flags.
    /// </summary>
    [Fact]
    public void Build_TheTextFontsList_DefaultAndOriginalFirst_ThenWindowsFonts()
    {
        var rows = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: false, OnThisPc);
        Assert.Equal(
            [
                new TextFontChoice(TextFontChoiceKind.Default, "Cascadia Mono", "Cascadia Mono", IsInstalled: true, IsMonospaced: true, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Original, "Segoe UI", "Segoe UI", IsInstalled: true, IsMonospaced: false, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Installed, "Arial", "Arial", IsInstalled: true, IsMonospaced: false, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Installed, "Consolas", "Consolas", IsInstalled: true, IsMonospaced: true, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Installed, "MS Gothic", "ＭＳ ゴシック", IsInstalled: true, IsMonospaced: true, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Installed, "Wingdings", "Wingdings", IsInstalled: true, IsMonospaced: false, IsSymbol: true),
            ],
            rows);

        // Without Cascadia Mono the default is Consolas, listed once, at the top.
        var older = TextFontList.Build("Consolas", Installed.Where(font => font.Name != "Cascadia Mono").ToArray(), picked: null, forPlace: false, WithoutCascadia);
        Assert.Equal(["Consolas", "Segoe UI", "Arial", "MS Gothic", "Wingdings"], older.Select(row => row.Family));
        Assert.Equal(TextFontChoiceKind.Default, older[0].Kind);
        Assert.Single(older, row => row.Family == "Consolas");

        // A default that is the original font is proposed once.
        var same = TextFontList.Build("Segoe UI", Installed, picked: null, forPlace: false, OnThisPc);
        Assert.Equal(TextFontChoiceKind.Default, same[0].Kind);
        Assert.DoesNotContain(same, row => row.Kind == TextFontChoiceKind.Original);
        Assert.Single(same, row => row.Family == "Segoe UI");
    }

    /// <summary>
    /// A place's list starts with "Same as the text font" (no family, no name of its own: the interface words it), then the
    /// same rows as the text font's list.
    /// </summary>
    [Fact]
    public void Build_APlacesList_StartsWithSameAsTheTextFont()
    {
        var main = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: false, OnThisPc);
        var place = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: true, OnThisPc);
        Assert.Equal(TextFontChoiceKind.SameAsTextFont, place[0].Kind);
        Assert.Null(place[0].Family);
        Assert.Equal(string.Empty, place[0].Name);
        Assert.Equal(main, place.Skip(1));
    }

    /// <summary>
    /// A kept font the list has no row for gets its own row, after the proposed ones: one Windows lacks (marked not
    /// installed) or a name written by hand; never for an installed font, the default or the original (in any letter case),
    /// nor for an unusable name.
    /// </summary>
    [Fact]
    public void Build_AKeptFontWithoutARow_GetsItsOwnRow()
    {
        var gone = TextFontList.Build("Cascadia Mono", Installed, picked: "Fira Code", forPlace: false, OnThisPc);
        Assert.Equal(new TextFontChoice(TextFontChoiceKind.Picked, "Fira Code", "Fira Code", IsInstalled: false, IsMonospaced: false, IsSymbol: false), gone[2]);
        Assert.Equal(Installed.Length + 1, gone.Count);

        // Kept under its name in another language: installed, so marked so, and kept as written.
        var localized = TextFontList.Build("Cascadia Mono", Installed, picked: "ＭＳ ゴシック", forPlace: true, OnThisPc);
        Assert.Contains(localized, row => row.Kind == TextFontChoiceKind.Picked && row.Family == "ＭＳ ゴシック" && row.IsInstalled);

        foreach (var kept in new[] { "Arial", "arial", "Cascadia Mono", "CASCADIA MONO", "Segoe UI", "segoe ui", "a,b", "   " })
        {
            var rows = TextFontList.Build("Cascadia Mono", Installed, kept, forPlace: false, OnThisPc);
            Assert.DoesNotContain(rows, row => row.Kind == TextFontChoiceKind.Picked);
        }
    }

    /// <summary>
    /// Before the first read of Windows' fonts the lists hold only the proposed fonts, marked by the installed check (Settings
    /// opened before the read answered).
    /// </summary>
    [Fact]
    public void Build_BeforeTheFontsAreRead_OnlyTheProposedFonts()
    {
        var rows = TextFontList.Build("Consolas", [], picked: null, forPlace: false, family => family == "Consolas");
        Assert.Equal(
            [
                new TextFontChoice(TextFontChoiceKind.Default, "Consolas", "Consolas", IsInstalled: true, IsMonospaced: false, IsSymbol: false),
                new TextFontChoice(TextFontChoiceKind.Original, "Segoe UI", "Segoe UI", IsInstalled: false, IsMonospaced: false, IsSymbol: false),
            ],
            rows);
        Assert.Throws<ArgumentNullException>(() => TextFontList.Build(null!, [], null, forPlace: false, OnThisPc));
        Assert.Throws<ArgumentNullException>(() => TextFontList.Build("Consolas", null!, null, forPlace: false, OnThisPc));
        Assert.Throws<ArgumentNullException>(() => TextFontList.Build("Consolas", [], null, forPlace: false, null!));
    }

    /// <summary>
    /// A font Windows installed after the app started is listed, flagged as needing a restart (the app cannot draw it until
    /// then: WinUI reads Windows' fonts once per process). So is a proposed or kept font the drawing check refuses; a font
    /// Windows lacks is missing instead, never both; and without a drawing check no row needs a restart.
    /// </summary>
    [Fact]
    public void Build_AFontInstalledAfterTheStart_NeedsARestart()
    {
        InstalledFont[] withFira = [.. Installed, new("Fira Code", "Fira Code", IsMonospaced: true, IsSymbol: false)];
        bool IsInstalled(string family) => OnThisPc(family) || string.Equals(family, "Fira Code", StringComparison.OrdinalIgnoreCase);
        bool CanDraw(string family) => OnThisPc(family);

        var rows = TextFontList.Build("Cascadia Mono", withFira, picked: "Fira Code", forPlace: false, IsInstalled, CanDraw);
        Assert.Equal(
            new TextFontChoice(TextFontChoiceKind.Installed, "Fira Code", "Fira Code", IsInstalled: true, IsMonospaced: true, IsSymbol: false, NeedsRestart: true),
            Assert.Single(rows, row => row.Family == "Fira Code"));
        Assert.All(rows.Where(row => row.Family != "Fira Code"), row => Assert.False(row.NeedsRestart));

        // Without a drawing check, every installed font can be drawn (Settings before the app's first read, and the tests).
        Assert.DoesNotContain(TextFontList.Build("Cascadia Mono", withFira, "Fira Code", forPlace: false, IsInstalled), row => row.NeedsRestart);

        // A kept font only the installed check knows (a name the list does not show, installed since): its own row, flagged.
        var kept = TextFontList.Build("Cascadia Mono", Installed, picked: "fira code", forPlace: true, IsInstalled, CanDraw);
        Assert.Contains(kept, row => row.Kind == TextFontChoiceKind.Picked && row.IsInstalled && row.NeedsRestart);

        // A kept font Windows lacks is missing, not waiting for a restart.
        var gone = TextFontList.Build("Cascadia Mono", Installed, picked: "Gone Sans", forPlace: false, IsInstalled, CanDraw);
        Assert.Contains(gone, row => row.Kind == TextFontChoiceKind.Picked && !row.IsInstalled && !row.NeedsRestart);

        // The proposed rows ask the drawing check too: the original font refused by it is flagged.
        var original = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: false, OnThisPc, family => family != TextFonts.Original);
        Assert.True(Assert.Single(original, row => row.Kind == TextFontChoiceKind.Original).NeedsRestart);
        Assert.False(Assert.Single(original, row => row.Kind == TextFontChoiceKind.Default).NeedsRestart);
    }

    /// <summary>
    /// The fonts the app can draw are those of its first read, less those a later read found gone, for good: a font
    /// installed after the first read never counts, nor one uninstalled and installed again (its new file is not in WinUI's
    /// collection). Names match in any letter case and any of a family's names; before the first read the answer is unknown.
    /// </summary>
    [Fact]
    public void DrawableFonts_TheFirstReadLessTheFontsGoneSince()
    {
        var drawable = new DrawableFonts();
        Assert.Null(drawable.CanDraw("Arial"));

        drawable.Observe(["Arial", "Consolas", "MS Gothic", "ＭＳ ゴシック"]);
        Assert.True(drawable.CanDraw("arial"));
        Assert.True(drawable.CanDraw("  ＭＳ ゴシック "));
        Assert.False(drawable.CanDraw("Fira Code"));

        // Installed since: listed by the read, never drawable in this process.
        drawable.Observe(["Arial", "Consolas", "MS Gothic", "ＭＳ ゴシック", "Fira Code"]);
        Assert.False(drawable.CanDraw("Fira Code"));

        // Uninstalled, then installed again: out for good, while the others stay.
        drawable.Observe(["ARIAL", "MS Gothic", "ＭＳ ゴシック", "Fira Code"]);
        Assert.False(drawable.CanDraw("Consolas"));
        drawable.Observe(["Arial", "Consolas", "MS Gothic", "ＭＳ ゴシック", "Fira Code"]);
        Assert.False(drawable.CanDraw("Consolas"));
        Assert.True(drawable.CanDraw("Arial"));
        Assert.True(drawable.CanDraw("MS Gothic"));

        Assert.Throws<ArgumentNullException>(() => drawable.Observe(null!));
        Assert.Throws<ArgumentNullException>(() => drawable.CanDraw(null!));
    }

    /// <summary>
    /// A picked font the app cannot draw yet resolves like a missing one: the text font falls back to the default, a place to
    /// the text font; the default itself is the first font the drawing check accepts (Consolas while Cascadia Mono, installed
    /// after the start, cannot be drawn).
    /// </summary>
    [Fact]
    public void Resolve_AFontTheAppCannotDrawYet_FallsBack()
    {
        var byPlace = TextFonts.WithPlaceFont(TextFonts.WithPlaceFont(null, TextFontPlace.Cards, "Fira Code"), TextFontPlace.Peek, "Arial");
        var fonts = TextFonts.Resolve("Fira Code", byPlace, OnThisPc);
        Assert.Equal("Cascadia Mono", fonts.DefaultFamily);
        Assert.Equal("Cascadia Mono", fonts.Cards);
        Assert.Equal("Cascadia Mono", fonts.Editor);
        Assert.Equal("Arial", fonts.Peek);

        // Cascadia Mono installed after the start: Consolas stays the default until a restart.
        Assert.Equal("Consolas", TextFonts.Resolve(null, null, WithoutCascadia).DefaultFamily);
    }

    /// <summary>
    /// The row a kept font stands at: nothing kept is the default row (the text font) or "Same as the text font" (a place);
    /// a family finds its row in any letter case; a font the rows were not built for has none.
    /// </summary>
    [Fact]
    public void IndexOf_FindsTheKeptFontsRow()
    {
        var main = TextFontList.Build("Cascadia Mono", Installed, picked: "Fira Code", forPlace: false, OnThisPc);
        Assert.Equal(0, TextFontList.IndexOf(main, null, "Cascadia Mono", forPlace: false));
        Assert.Equal(0, TextFontList.IndexOf(main, "cascadia mono", "Cascadia Mono", forPlace: false));
        Assert.Equal(1, TextFontList.IndexOf(main, "Segoe UI", "Cascadia Mono", forPlace: false));
        Assert.Equal(2, TextFontList.IndexOf(main, "Fira Code", "Cascadia Mono", forPlace: false));
        Assert.Equal(3, TextFontList.IndexOf(main, " ARIAL ", "Cascadia Mono", forPlace: false));
        Assert.Equal(-1, TextFontList.IndexOf(main, "Courier New", "Cascadia Mono", forPlace: false));

        var place = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: true, OnThisPc);
        Assert.Equal(0, TextFontList.IndexOf(place, null, "Cascadia Mono", forPlace: true));
        Assert.Equal(0, TextFontList.IndexOf(place, "  ", "Cascadia Mono", forPlace: true));
        Assert.Equal(1, TextFontList.IndexOf(place, "Cascadia Mono", "Cascadia Mono", forPlace: true));
        Assert.Equal(2, TextFontList.IndexOf(place, "Segoe UI", "Cascadia Mono", forPlace: true));
    }

    /// <summary>
    /// What a picked row keeps: nothing for "Same as the text font" and for the text font's default row (the default then
    /// follows the PC), the family for every other row, a place's default row included (the place stays in that font).
    /// </summary>
    [Fact]
    public void StoredValue_KeepsTheFamily_ButNotTheTextFontsDefault()
    {
        var main = TextFontList.Build("Cascadia Mono", Installed, picked: "Fira Code", forPlace: false, OnThisPc);
        Assert.Null(TextFontList.StoredValue(main[0], forPlace: false));
        Assert.Equal("Segoe UI", TextFontList.StoredValue(main[1], forPlace: false));
        Assert.Equal("Fira Code", TextFontList.StoredValue(main[2], forPlace: false));
        Assert.Equal("Arial", TextFontList.StoredValue(main[3], forPlace: false));

        var place = TextFontList.Build("Cascadia Mono", Installed, picked: null, forPlace: true, OnThisPc);
        Assert.Null(TextFontList.StoredValue(place[0], forPlace: true));
        Assert.Equal("Cascadia Mono", TextFontList.StoredValue(place[1], forPlace: true));
        Assert.Equal("Segoe UI", TextFontList.StoredValue(place[2], forPlace: true));
        Assert.Throws<ArgumentNullException>(() => TextFontList.StoredValue(null!, forPlace: false));
    }

    /// <summary>
    /// Every row of every list, picked, saved and read back, is the row the list shows picked: a pick never lands on another
    /// row after Settings reloads. Checked for both kinds of list, on a PC with and without Cascadia Mono.
    /// </summary>
    [Fact]
    public void EveryPick_SavedAndReadBack_IsTheSameRow()
    {
        foreach (var (defaultFamily, isInstalled, installed) in new[]
                 {
                     ("Cascadia Mono", (Func<string, bool>)OnThisPc, Installed),
                     ("Consolas", WithoutCascadia, Installed.Where(font => font.Name != "Cascadia Mono").ToArray()),
                 })
        {
            foreach (bool forPlace in new[] { false, true })
            {
                foreach (string? kept in new[] { null, "Fira Code", "Arial" })
                {
                    var rows = TextFontList.Build(defaultFamily, installed, kept, forPlace, isInstalled);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        string? stored = TextFontList.StoredValue(rows[i], forPlace);
                        var reloaded = TextFontList.Build(defaultFamily, installed, stored, forPlace, isInstalled);
                        int index = TextFontList.IndexOf(reloaded, stored, defaultFamily, forPlace);
                        Assert.True(index >= 0, $"{rows[i]} kept as {stored ?? "nothing"} has no row");
                        Assert.Equal(rows[i].Kind == TextFontChoiceKind.Picked ? TextFontChoiceKind.Picked : rows[i].Kind, reloaded[index].Kind);
                        Assert.Equal(rows[i].Family, reloaded[index].Family);
                    }
                }
            }
        }
    }
}
