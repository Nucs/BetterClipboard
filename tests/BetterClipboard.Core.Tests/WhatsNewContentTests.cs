using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The content of the What's new window (CLAUDE.md §2.96), every version's: it reads, every text has its translation, names a
/// setting as the reader sees it, its pictures are there in the size its scenes count on, and nothing in a scene lies outside
/// its picture or its time. A new version adds files and no test: whatever it lacks fails here.
/// </summary>
public sealed partial class WhatsNewContentTests
{
    /// <summary>
    /// The text whose code spans are words the reader types to find an icon: each language has its own, where every other code
    /// span is a key, a command or a file name and stays as it is.
    /// </summary>
    private const string IconSearchWords = "`mug`";

    /// <summary>
    /// The most all pictures together may weigh, in bytes. Every download carries them, and the Chocolatey package carries them twice:
    /// it holds the program for two processors, and its Community Repository takes no more than 150 MB.
    /// </summary>
    private const long MostPictureBytes = 20L * 1024 * 1024;

    /// <summary>Every version there is content for.</summary>
    public static TheoryData<string> Versions => [.. WhatsNewCatalog.AllVersions().Select(version => version.ToString())];

    /// <summary>Every version with every language but English.</summary>
    public static TheoryData<string, string> Translations
    {
        get
        {
            var rows = new TheoryData<string, string>();
            foreach (var version in WhatsNewCatalog.AllVersions())
            {
                foreach (var language in Languages)
                {
                    rows.Add(version.ToString(), language.Tag);
                }
            }

            return rows;
        }
    }

    /// <summary>What the accent color of the pictures' buttons may be off by: letters on a button are smoothed into it.</summary>
    private const int NearAccent = 40;

    /// <summary>The languages that need translations.</summary>
    private static IEnumerable<UiLanguage> Languages => UiText.AllShipped.Where(language => language.Tag != UiText.English.Tag);

    /// <summary>
    /// The newest version first, none twice, and each with the day it was released. Only the newest may lack one: it is the one
    /// in the making, and its day is written when it is released.
    /// </summary>
    [Fact]
    public void Versions_AreInOrderAndDated()
    {
        var versions = WhatsNewCatalog.AllVersions();
        Assert.True(versions.Count >= 2);
        Assert.Equal(versions.OrderByDescending(version => version), versions);
        var dates = versions.Select(version => WhatsNewCatalog.Read(version, "en").Date).ToList();
        Assert.DoesNotContain(null, dates.Skip(1));
        Assert.Equal(dates.Skip(1).OrderByDescending(date => date), dates.Skip(1));
        Assert.True(dates[0] is null || dates[0] >= dates[1]);
        Assert.All(versions, version => Assert.False(version.IsPrerelease));
    }

    /// <summary>A program shows its own version and the older ones; a version newer than it stays unseen.</summary>
    [Fact]
    public void Versions_NeverNewerThanTheProgram()
    {
        var all = WhatsNewCatalog.AllVersions();
        Assert.Equal(all, WhatsNewCatalog.Versions(all[0]));
        Assert.Equal(all.Skip(1), WhatsNewCatalog.Versions(all[1]));
        Assert.Empty(WhatsNewCatalog.Versions(new SemanticVersion(0, 0, 1)));
        Assert.Throws<InvalidDataException>(() => WhatsNewCatalog.Read(new SemanticVersion(0, 0, 1), "en"));
    }

    /// <summary>Every version has something to show, and its features are told apart.</summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Release_HasItsParts(string version)
    {
        var release = Read(version, "en");
        Assert.True(release.NewCount + release.FixCount > 0);
        Assert.Equal(release.Features.Count, release.Features.Select(feature => feature.Id).Distinct().Count());
        Assert.Equal(release.Features.Count, release.Features.Select(feature => feature.Title).Distinct().Count());
        Assert.All(release.Features, feature =>
        {
            Assert.NotEmpty(feature.Title);
            Assert.NotEmpty(feature.Text);
            Assert.NotEmpty(feature.Scenes);
            Assert.True(feature.Card is null || feature.Action == WhatsNewAction.Settings, $"{feature.Id}: a card needs the action Settings.");
        });
        Assert.All(release.Fixes, group => Assert.NotEmpty(group.Lines));
        Assert.All(release.Fixes.SelectMany(group => group.Lines), line => Assert.EndsWith(".", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// Every text of a version has its translation, none is left of a text that is gone, and none is the English itself: a text
    /// without one shows in English in the middle of a translated window.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    [Theory]
    [MemberData(nameof(Translations))]
    public void EveryText_IsTranslated(string version, string language)
    {
        var texts = WhatsNewCatalog.Texts(Parse(version));
        var translations = WhatsNewCatalog.ReadTranslations(Parse(version), language);
        Assert.Empty(texts.Except(translations.Keys));
        Assert.Empty(translations.Keys.Except(texts));
        Assert.All(translations, pair => Assert.True(pair.Value.Trim().Length > 0 && pair.Value != pair.Key, $"Not translated: {pair.Key}"));
    }

    /// <summary>
    /// The Markdown of a text is read whole in every language, with the same keys, commands and links as in English. A mark left
    /// over shows as a stray asterisk or bracket, and a link that lost its address leads nowhere.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    [Theory]
    [MemberData(nameof(Translations))]
    public void Markup_SurvivesTranslation(string version, string language)
    {
        var release = Read(version, language);
        foreach (string english in WhatsNewCatalog.Texts(Parse(version)))
        {
            string translated = WhatsNewCatalog.ReadTranslations(Parse(version), language)[english];
            var here = MarkdownParser.ParseInline(english);
            var there = MarkdownParser.ParseInline(translated);
            Assert.Equal(Links(here), Links(there));
            if (!english.Contains(IconSearchWords, StringComparison.Ordinal))
            {
                Assert.Equal(Code(here).Order(), Code(there).Order());
            }

            foreach (string plain in new[] { Plain(here), Plain(there) })
            {
                Assert.DoesNotMatch(LeftOverMarks(), plain);
            }
        }

        // The marks of a right-to-left text stand around its Markdown and must not hide any of it from the parser.
        foreach (var (feature, english) in release.Features.Zip(Read(version, "en").Features))
        {
            var shown = MarkdownParser.ParseInline(feature.Text);
            Assert.Equal(Links(MarkdownParser.ParseInline(english.Text)), Links(shown));
            Assert.DoesNotMatch(LeftOverMarks(), Plain(shown));
        }
    }

    /// <summary>Hebrew comes embedded, every text exactly once, as the interface's own does; no other language is touched.</summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Hebrew_IsEmbeddedOnce(string version)
    {
        foreach (var feature in Read(version, "he").Features)
        {
            Assert.All(new[] { feature.Title, feature.Summary, feature.Text }, text =>
            {
                Assert.StartsWith("\u202B", text, StringComparison.Ordinal);
                Assert.EndsWith("\u202C", text, StringComparison.Ordinal);
                Assert.Equal(1, text.Count(c => c == '\u202B'));
            });
        }

        Assert.All(Read(version, "ru").Features, feature => Assert.DoesNotContain('\u202B', feature.Text));

        // A language nobody translated shows in English instead of failing.
        Assert.Equal(Read(version, "en").Features[0].Title, Read(version, "xx").Features[0].Title);
    }

    /// <summary>
    /// In no Hebrew text of the window does a sign alone part a sentence between two names, as in no string of the interface
    /// (<see cref="RightToLeftTextTests.OnlyASignBetweenNames"/>): 0.2.14's story began with <c>"FUZZ" (Alt+F)</c>, whose two words came
    /// in the wrong order with a lone quotation mark in front, and 0.2.15's had the comma behind "Microsoft Store" before the name.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Hebrew_HasAWordBetweenTwoNames(string version)
    {
        var texts = Shown(Read(version, "he")).Select(text => string.Concat(MarkdownParser.ParseInline(text).Select(run => run.Text))).ToList();
        Assert.Empty(texts.Where(RightToLeftTextTests.OnlyASignBetweenNames));

        // A list of names too, which the interface may have: a story wraps at any width, and at the end of a line the list's comma stands in
        // front of the name it follows.
        Assert.Empty(texts.Where(text => NameCommaName().IsMatch(text)));
    }

    /// <summary>
    /// The keys of a shortcut, and a name with plus signs, stay on one line wherever the window shows them, in every language:
    /// Windows parts "Shift" / "+click" and "Notepad+" / "+" at a line's end (seen in 0.2.17's first story and in 0.2.16's fixes).
    /// The address of a link is no text and stays as it is.
    /// </summary>
    [Fact]
    public void Shortcuts_StayOnOneLine()
    {
        int glued = 0;
        foreach (var version in WhatsNewCatalog.AllVersions())
        {
            foreach (var language in UiText.AllShipped)
            {
                var release = WhatsNewCatalog.Read(version, language.Tag);
                Assert.All(Shown(release), text =>
                {
                    Assert.DoesNotMatch(PartedShortcut(), text);
                    glued += text.Count(c => c == '\u2060');
                    Assert.All(Links(MarkdownParser.ParseInline(text)), address => Assert.DoesNotContain("\u2060", Uri.UnescapeDataString(address), StringComparison.Ordinal));
                });
            }
        }

        Assert.True(glued > 0, "No text of any version names a shortcut: does this test still read what the window shows?");
    }

    /// <summary>
    /// A story that leads into Settings names the way as its reader sees it there, in every language: the words of the link are
    /// the interface's own names of Settings, the section and the card.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Links_NameTheSettingAsItIsCalled(string version)
    {
        var sections = SettingsCards();
        foreach (var language in UiText.AllShipped)
        {
            var release = Read(version, language.Tag);
            var texts = release.Features.Select(feature => feature.Text).Concat(release.Also.Select(note => note.Text)).Concat(release.Fixes.SelectMany(group => group.Lines));
            foreach (var link in texts.SelectMany(text => MarkdownParser.ParseInline(text)).Where(run => run.Link is not null))
            {
                string? card = WhatsNewCatalog.SettingsCard(link.Link!);
                if (card is null)
                {
                    continue;
                }

                Assert.True(sections.TryGetValue(card, out string? section), $"Settings has no card \"{card}\".");
                string expected = string.Join(" › ", new[] { "Settings", section!, card }.Select(name => UiText.Translate(name, language)));
                Assert.Equal(Unmarked(expected), Unmarked(link.Text));
            }
        }

        // The buttons beside the stories lead to cards too.
        Assert.All(Read(version, "en").Features.Where(feature => feature.Card is not null), feature => Assert.Contains(feature.Card!, sections.Keys));
        Assert.Null(WhatsNewCatalog.SettingsCard(new Uri("https://github.com/Nucs/BetterClipboard")));
        Assert.Equal("What cards show", WhatsNewCatalog.SettingsCard(new Uri("https://settings/What%20cards%20show")));
    }

    /// <summary>
    /// A tile has room for three or four short lines: a summary beyond that makes the whole row of tiles grow, and in a wide tile
    /// it stands taller than its picture.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Summaries_FitTheirTile(string version) => Assert.All(
        UiText.AllShipped.SelectMany(language => Read(version, language.Tag).Features),
        feature => Assert.InRange(feature.Summary.Length, 10, 122));

    /// <summary>Quotation marks are the language's own, and Chinese has no space where its signs bring their own.</summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    [Theory]
    [MemberData(nameof(Translations))]
    public void Marks_AreTheLanguagesOwn(string version, string language)
    {
        string wrong = language switch
        {
            "zh-Hans" => "\"«»„",
            "ru" => "\"“”",
            "es" => "\"«»„",
            "he" => "“”«»„",
            _ => string.Empty,
        };
        foreach (var (english, translated) in WhatsNewCatalog.ReadTranslations(Parse(version), language))
        {
            string plain = Plain(MarkdownParser.ParseInline(translated));
            Assert.True(plain.IndexOfAny([.. wrong]) < 0, $"A quotation mark of another language: {translated}");
            Assert.DoesNotContain("  ", translated, StringComparison.Ordinal);
            if (language == "zh-Hans")
            {
                Assert.DoesNotMatch(ChineseSpace(), plain);
            }

            // A sentence stays a sentence, a title a title.
            Assert.Equal(EndsASentence(english), EndsASentence(translated));
        }
    }

    /// <summary>
    /// Every picture a scene draws lies beside the program in English, sharp enough and in the shape its scene counts on; a
    /// picture in another language has the same shape, and one that lies over the English one has its very size. No file lies there
    /// that nothing shows.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Pictures_AreThereInTheirShape(string version)
    {
        var sizes = WhatsNewCatalog.PictureSizes(Parse(version));
        var used = Read(version, "en").Features.SelectMany(feature => feature.Scenes).SelectMany(scene => scene.PictureNames()).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(sizes.Keys.Order(StringComparer.Ordinal), used.Order(StringComparer.Ordinal));
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, size) in sizes)
        {
            foreach (var language in UiText.AllShipped)
            {
                var files = WhatsNewCatalog.PictureFiles(Parse(version), name, language.Tag);
                Assert.True(File.Exists(AppFile(files[^1])), $"{files[^1]} is missing.");
                foreach (string file in files.Where(file => File.Exists(AppFile(file))))
                {
                    expected.Add(Path.GetFullPath(AppFile(file)));
                    var (width, height) = PngSize(AppFile(file));
                    double scale = width / size[0];
                    Assert.True(scale >= 1, $"{file} is smaller than it is drawn: {width} for {size[0]}.");
                    Assert.True(Math.Abs(height - (size[1] * scale)) <= 1.5, $"{file} has another shape than its scene: {width} × {height} for {size[0]} × {size[1]}.");
                }

                string over = AppFile(WhatsNewCatalog.PictureOverlay(Parse(version), name, language.Tag));
                if (File.Exists(over))
                {
                    expected.Add(Path.GetFullPath(over));
                    Assert.Equal(PngSize(AppFile(files[^1])), PngSize(over));
                    Assert.False(File.Exists(AppFile(files[0])), $"{name} has two pictures in {language.Tag}, and the older one may be the one that shows.");
                }
            }
        }

        string folder = AppFile($"Assets/WhatsNew/{version}");
        Assert.Empty(Directory.EnumerateFiles(folder).Select(Path.GetFullPath).Where(file => !expected.Contains(file)).Select(Path.GetFileName));
    }

    /// <summary>
    /// A language has all pictures of a version that show words of BetterClipboard, or none of them: a clip made of both would
    /// change its language halfway, when a card is chosen for example. The others have one file for every reader. None is only for a
    /// version in the making, whose English pictures come first: once its day is written, every language has them.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    [Theory]
    [MemberData(nameof(Translations))]
    public void Pictures_OfALanguageAreAllThereOrNone(string version, string language)
    {
        var all = WhatsNewCatalog.PictureSizes(Parse(version)).Keys.ToHashSet(StringComparer.Ordinal);
        var same = WhatsNewCatalog.SameInEveryLanguage(Parse(version));
        Assert.Subset(all, same.ToHashSet(StringComparer.Ordinal));
        var own = all.Where(name => HasPicture(version, name, language)).ToHashSet(StringComparer.Ordinal);
        if (own.Count > 0 || Read(version, "en").Date is not null)
        {
            Assert.Equal(all.Except(same).Order(StringComparer.Ordinal), own.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// What a language changes in an English picture was made for the one that lies there now: over another one the words of both would
    /// show, half and half. Whoever takes an English picture anew makes every language's again (<c>make_pictures.py --language</c>).
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Overlays_BelongToTheirEnglishPicture(string version)
    {
        foreach (string file in Directory.EnumerateFiles(AppFile($"Assets/WhatsNew/{version}"), "*.over.png"))
        {
            string name = Path.GetFileName(file);
            string english = Path.Combine(Path.GetDirectoryName(file)!, name[..name.IndexOf('.', StringComparison.Ordinal)] + ".png");
            string made = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(english)));
            Assert.True(new PngPixels(file).Text("Over") == made, $"{name} was made for another {Path.GetFileName(english)}.");
        }
    }

    /// <summary>
    /// The pointer's own places of a language replace places the clip has, on its surface, for a language whose pictures are there:
    /// over the English ones they would lead it beside the button.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void PointersOwnPlaces_BelongToALanguagesPictures(string version)
    {
        foreach (var clip in Clips(version, "en").Where(clip => clip.Pointer?.PathIn is not null))
        {
            foreach (var (language, places) in clip.Pointer!.PathIn!)
            {
                Assert.Contains(language, Languages.Select(known => known.Tag));
                Assert.Contains(clip.PictureNames(), name => HasPicture(version, name, language));
                Assert.NotEmpty(places);
                Assert.All(places, place =>
                {
                    Assert.Equal(3, place.Count);
                    Assert.True(Within(place[1], place[2], clip.Size), $"The pointer leaves the surface in {language}.");
                    var usual = Assert.Single(clip.Pointer.Path, frame => frame[0] == place[0]);
                    Assert.NotEqual(usual, place);
                });
            }
        }
    }

    /// <summary>
    /// What the drawn pointer clicks in English it clicks in every language: the Paste button stands elsewhere when the words on it
    /// and beside it are longer, and the pointer once stood on Copy in Russian. Looks at the pictures' own pixels.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Pointer_ClicksTheSameButtonInEveryLanguage(string version)
    {
        foreach (var (clip, place) in Clips(version, "en").Select((clip, place) => (clip, place)))
        {
            foreach (double click in clip.Pointer?.Clicks ?? [])
            {
                bool onButton = StandsOnAccent(version, "en", clip, click);
                Assert.All(Languages, language => Assert.Equal(onButton, StandsOnAccent(version, language.Tag, Clips(version, language.Tag).ElementAt(place), click)));
            }
        }
    }

    /// <summary>The test above looks at something: 0.2.17's first clip ends with a click on Paste.</summary>
    [Fact]
    public void Pointer_ClicksPasteInTheFirstClip()
    {
        var clip = Clips("0.2.17", "en").First();
        Assert.True(StandsOnAccent("0.2.17", "en", clip, clip.Pointer!.Clicks[^1]));
        Assert.False(StandsOnAccent("0.2.17", "en", clip, clip.Pointer.Clicks[0]));
    }

    /// <summary>
    /// The pointer is in sight when it clicks and while it drags something, and so is the mouse that rests on a look: in every
    /// language, in the story and in the feature's tile, in a window of every width. Until 2026-12-30 the large tile of "Several at
    /// once" never showed its Paste button, in the small one of "A menu in Settings" the page changed and nobody could see why, the
    /// card of "Drop it anywhere" was dragged below its tile's edge for two seconds, and in a narrow window the card that shows its
    /// details "only under the mouse" stood there without one.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Pointer_IsInSightWhereItActs(string version)
    {
        var sizes = WhatsNewCatalog.PictureSizes(Parse(version));
        foreach (var language in UiText.AllShipped)
        {
            foreach (var (scene, width, height, where) in Shown(Read(version, language.Tag).Features))
            {
                if (scene is ClipScene { Pointer: { } pointer } clip)
                {
                    // Until the click's ring is half open: whoever looks there has seen it by then. And all the time something is carried.
                    var carried = clip.Layers.Where(layer => layer.Follows).ToList();
                    var dragging = Enumerable.Range(0, (int)clip.Length / 100).Select(i => i * 100d).Where(time => carried.Any(layer => SceneMotion.OpacityAt(layer, time) > 0));
                    foreach (double moment in pointer.Clicks.SelectMany(click => new[] { click, click + (SceneMotion.RingTime / 2) }).Concat(dragging))
                    {
                        var view = SceneMotion.Look(clip, moment, width, height);
                        var tip = SceneMotion.PointerAt(pointer, moment);
                        InSight((tip.X - view.Left) * view.Scale, (tip.Y - view.Top) * view.Scale, SceneMotion.PointerSize(view.Scale), width, height, $"{where} at {moment} in {language.Tag}");
                    }
                }
                else if (scene is LooksScene looks)
                {
                    var place = SceneLayout.Looks(looks, sizes[looks.Looks[0].Picture][0], width, height);
                    double[] heights = [.. looks.Looks.Select(look => sizes[look.Picture][1])];
                    for (int i = 0; i < looks.Looks.Count; i++)
                    {
                        if (looks.Looks[i].Pointer is { } mouse)
                        {
                            double up = SceneLayout.LooksRollAt(looks, place, heights, ((i + 1) * LooksScene.EachLook) - 1);
                            InSight(place.Left + (mouse[0] * place.Scale), place.Top + ((mouse[1] - up) * place.Scale), place.Scale, width, height, $"{where}, the look {looks.Looks[i].Name}, in {language.Tag}");
                        }
                    }
                }
            }
        }

        // The arrow hangs down to the right of its tip, 16 by 25 pixels: more than half of it has to be there to be seen as one.
        static void InSight(double x, double y, double size, double width, double height, string where) => Assert.True(
            x >= 2 && y >= 2 && x <= width - (10 * size) && y <= height - (14 * size),
            $"The mouse is out of sight in {where}: at {x:0}, {y:0} of a picture of {width:0} × {height:0}.");
    }

    /// <summary>
    /// A scene that does not play stands at a moment when nothing in it is on its way, in every size it is drawn in. So a small tile
    /// looks until the mouse comes, and every picture while Windows' animations are off: in the middle of a move its letters lie
    /// between the screen's pixels, and what it is about may be half cut off.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Still_FindsTheSceneAtRest(string version)
    {
        var sizes = WhatsNewCatalog.PictureSizes(Parse(version));
        foreach (var (scene, width, height, where) in Shown(Read(version, UiText.English.Tag).Features))
        {
            string now = Drawn(scene, scene.Still, width, height);
            string soon = Drawn(scene, scene.Still + 1, width, height);
            Assert.True(now == soon, $"{where} is still on its way at {scene.Still}: {now}, a millisecond later {soon}.");
        }

        // Everything that a stage moves or fades at that moment (SceneStages.cs in the app). A sign always breathes a little.
        string Drawn(PictureScene scene, double time, double width, double height)
        {
            switch (scene)
            {
                case ClipScene clip:
                    var mouse = clip.Pointer is { } pointer ? SceneMotion.PointerAt(pointer, time) : default;
                    return $"{SceneMotion.Look(clip, time, width, height)} {mouse} {string.Join(' ', clip.Layers.Select(layer => SceneMotion.OpacityAt(layer, time)))}";
                case LooksScene looks:
                    var place = SceneLayout.Looks(looks, sizes[looks.Looks[0].Picture][0], width, height);
                    double up = SceneLayout.LooksRollAt(looks, place, [.. looks.Looks.Select(look => sizes[look.Picture][1])], time);
                    return $"{up} {string.Join(' ', looks.Looks.Select((_, i) => (SceneLayout.LookOpacityAt(looks, i, time), SceneLayout.LookPointerOpacityAt(looks, i, time))))}";
                case WindowScene window:
                    var stand = SceneLayout.Window(window, sizes[window.Picture][0], window.PictureNames().Max(name => sizes[name][1]), width, height);
                    return $"{(SceneMotion.IsCloseUp(width, height) ? 0 : SceneLayout.WindowTopAt(stand, time))} {SceneLayout.ThenOpacityAt(window, time)}";
                case GridScene grid:
                    var cells = SceneLayout.Grid(grid, width, height);
                    return string.Join(' ', grid.Cells.Select((_, i) => SceneLayout.CellAt(cells, i, time)));
                default:
                    return string.Empty;
            }
        }
    }

    /// <summary>
    /// While its camera stands, a recording is drawn at its own size or clearly smaller, at the width the window opens with. At 97 %, as
    /// in the large tile of "Several at once" until 2026-12-30, nobody sees that it is smaller, and everybody that its letters are soft:
    /// every stroke of them lies across two of the screen's pixels. The same where the camera stands nearly as close as at its closest
    /// look: the pictures are made for that one, and Windows shrinks them the rest of the way while it draws, which takes the edge off
    /// them. By a third or more it does not matter, small letters are crisp again.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Camera_IsNeverNearlyAtFullSize(string version)
    {
        // The width of the window's content as it opens: on a screen at 125 % or 150 % its edges leave a little more.
        for (double window = WhatsNewLayout.OpenContentWidth; window <= WhatsNewLayout.OpenContentWidth + 4; window++)
        {
            foreach (var (scene, width, height, where) in Shown(Read(version, UiText.English.Tag).Features, window))
            {
                for (double time = 0; scene is ClipScene clip && time < clip.Length; time += 50)
                {
                    var view = SceneMotion.Look(clip, time, width, height);
                    bool stands = view == SceneMotion.Look(clip, time + 1, width, height);
                    double made = view.Scale / SceneMotion.LargestScale(clip, width, height);
                    Assert.False(
                        stands && (view.Scale is > 0.95 and < 0.9999 || made is > 0.8 and < 0.9999),
                        $"In {where} the camera stands at {view.Scale:0.0000} of the size at {time}, {made:0.0000} of its closest look, in a picture {width:0} wide: let it ask for a little less.");
                }
            }
        }
    }

    /// <summary>
    /// The sheet of sample cards that 0.2.16 begins with shows both of its columns whole, in the story and in the large tile, in a window
    /// of every width. Drawn at its own size for the sake of its letters (<see cref="Camera_IsNeverNearlyAtFullSize"/>), it had lost the
    /// last pixels of the right column, and four cards ran into the picture's edge as if by mistake (2026-12-30).
    /// </summary>
    [Fact]
    public void SampleCards_StandWholeInThePicture()
    {
        // Where the cards of both columns begin and end in the pictures "show-all" and "show-only", and the air they need beside them.
        const double First = 181.5;
        const double Last = 907.5;
        const double Air = 4;
        int looked = 0;
        foreach (var (scene, width, height, where) in Shown(Read("0.2.16", UiText.English.Tag).Features))
        {
            if (scene is not ClipScene { Layers: [{ Picture: "show-all" }, ..] } clip || SceneMotion.IsCloseUp(width, height))
            {
                continue;
            }

            looked++;
            for (double time = 0; time < clip.Length; time += 50)
            {
                var view = SceneMotion.Look(clip, time, width, height);
                double right = view.Left + (width / view.Scale);
                Assert.True(view.Left <= First - Air && right >= Last + Air, $"In {where} the cards from {First} to {Last} are cut off at {time}: it shows {view.Left:0.0} to {right:0.0}.");
            }
        }

        Assert.True(looked > 100, $"The sheet was found in {looked} sizes: was its picture or its scene renamed?");
    }

    /// <summary>
    /// Where the camera stands, the title bar of a recorded window is whole or not there at all, in the story and in the large tile. "Drop
    /// it anywhere" came to rest a few pixels too low, on half of File Explorer's three buttons, until 2026-12-30: it looked like a picture
    /// cut wrong. That is a rule for the width the window opens with. In a very narrow one the camera has to go where the mouse is, and in
    /// a small tile, a close look at something else, the edge of a window is wherever that leaves it.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Camera_CutsNoTitleBar(string version)
    {
        // Between these rows of a window lies what its title bar says and offers: a tab's name, the buttons' glyphs.
        const double From = 4;
        const double To = 28;
        foreach (var (scene, width, height, where) in Shown(Read(version, UiText.English.Tag).Features, WhatsNewLayout.OpenContentWidth))
        {
            if (scene is not ClipScene clip || SceneMotion.IsCloseUp(width, height))
            {
                continue;
            }

            for (double time = 0; time < clip.Length; time += 50)
            {
                var view = SceneMotion.Look(clip, time, width, height);
                if (view != SceneMotion.Look(clip, time + 1, width, height))
                {
                    continue;
                }

                foreach (var window in clip.Layers.Where(layer => layer.Window && SceneMotion.OpacityAt(layer, time) > 0))
                {
                    double row = view.Top - window.Y;
                    Assert.False(row is > From and < To, $"In {where} the camera stands at {time} on row {row:0.0} of the window {window.Picture}: its title bar is cut in two.");
                }
            }
        }
    }

    /// <summary>All pictures together stay within what a download can bear, and no folder is left of a version without content.</summary>
    [Fact]
    public void Pictures_StayLight()
    {
        string root = AppFile("Assets/WhatsNew");
        long bytes = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
        Assert.InRange(bytes, 1, MostPictureBytes);
        Assert.Equal(
            WhatsNewCatalog.AllVersions().Select(version => version.ToString()).Order(StringComparer.Ordinal),
            Directory.EnumerateDirectories(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every scene holds together: its telling moment and everything that happens lie within its time, keyframes go forward, and
    /// no part of it lies outside its pictures.
    /// </summary>
    /// <param name="version">The version.</param>
    [Theory]
    [MemberData(nameof(Versions))]
    public void Scenes_HoldTogether(string version)
    {
        var sizes = WhatsNewCatalog.PictureSizes(Parse(version));

        // In every language: a clip's pointer may have places of its own there.
        foreach (var feature in UiText.AllShipped.SelectMany(language => Read(version, language.Tag).Features))
        {
            foreach (var scene in feature.Scenes)
            {
                string where = $"{feature.Id}: ";
                Assert.True(scene.Length is >= 2000 and <= 12_000, where + "a scene shows two to twelve seconds.");
                Assert.True(scene.Still >= 0 && scene.Still <= scene.Length, where + "the still moment lies outside the scene.");
                switch (scene)
                {
                    case ClipScene clip:
                        CheckClip(clip, sizes, where);
                        break;
                    case LooksScene looks:
                        Assert.Single(looks.Looks.Select(look => sizes[look.Picture][0]).Distinct());
                        Assert.True(looks.Looks.Count == 1 || looks.Length >= looks.Looks.Count * LooksScene.EachLook, where + "a look has no time.");
                        Assert.True(looks.Looks.Count == 1 || looks.Looks.All(look => look.Name.Length > 0), where + "a look has no name.");
                        Assert.All(looks.Looks, look => Assert.True(look.Pointer is null || Within(look.Pointer[0], look.Pointer[1], sizes[look.Picture]), where + "the mouse stands outside the picture."));
                        break;
                    case WindowScene window:
                        Assert.True(Within(window.CloseUp[0], window.CloseUp[1], sizes[window.Picture]) && window.CloseUp[2] is >= 200 and <= 700, where + "the close-up lies outside the picture.");
                        Assert.True(window.Then is null || (window.ThenFrom > 0 && window.ThenFrom + 300 < window.Length), where + "the second picture never shows.");
                        Assert.InRange(window.Largest, 1, 1.5);
                        break;
                    case GridScene grid:
                        Assert.InRange(grid.Cells.Count, 2, 4);
                        Assert.All(grid.Cells, cell => Assert.True(
                            Within(cell.X, cell.Y, sizes[cell.Picture]) && Within(cell.X + grid.CellSize[0], cell.Y + grid.CellSize[1], sizes[cell.Picture]),
                            where + $"the cell {cell.Name} reaches outside its picture."));
                        break;
                    case SignScene sign:
                        Assert.Matches("^[EF][0-9A-F]{3}$", sign.Glyph);
                        break;
                    default:
                        Assert.Fail(where + "a kind of scene without a check.");
                        break;
                }
            }
        }
    }

    /// <summary>Checks a clip's layers, camera and pointer against its surface and its time.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="sizes">The pictures' sizes.</param>
    /// <param name="where">What a failure's message begins with.</param>
    private static void CheckClip(ClipScene clip, IReadOnlyDictionary<string, IReadOnlyList<double>> sizes, string where)
    {
        foreach (var layer in clip.Layers)
        {
            var size = sizes[layer.Picture];
            Assert.True(
                layer.Follows || (layer.X >= 0 && layer.Y >= 0 && layer.X + size[0] <= clip.Size[0] + 0.5 && layer.Y + size[1] <= clip.Size[1] + 0.5),
                where + $"the layer {layer.Picture} reaches outside the surface.");
            Assert.True(layer.From >= 0 && layer.From + layer.Fade < clip.Length && (layer.To is not { } to || (to > layer.From && to <= clip.Length)), where + $"the layer {layer.Picture} never shows.");
            Assert.False(layer.Follows && clip.Pointer is null, where + "a layer follows a pointer that is not there.");

            // From the version's pictures: the camera has to know how large a dragged card is.
            Assert.Equal(size, layer.Size);
            if (layer.Opacity is not null)
            {
                Assert.All(layer.Opacity, frame => Assert.InRange(frame[1], 0, 1));
                Forward(layer.Opacity, 2, clip.Length, where);
            }
        }

        // The lowest picture covers the whole surface: nothing under it may show through.
        Assert.Equal(clip.Size, sizes[clip.Layers[0].Picture]);
        Assert.True(clip.Layers[0] is { X: 0, Y: 0, From: 0, To: null, Opacity: null }, where + "the lowest layer must always cover the surface.");
        foreach (var camera in new[] { clip.Camera, clip.CloseUp }.OfType<IReadOnlyList<IReadOnlyList<double>>>())
        {
            Forward(camera, 4, clip.Length, where);
            Assert.All(camera, frame => Assert.True(Within(frame[1], frame[2], clip.Size) && frame[3] > 0 && frame[3] <= clip.Size[0], where + "the camera looks outside the surface."));
        }

        Assert.Equal(clip.Captions.OrderBy(caption => caption.From), clip.Captions);
        Assert.All(clip.Captions, caption => Assert.InRange(caption.From, 0, clip.Length));
        if (clip.Pointer is { } pointer)
        {
            Forward(pointer.Path, 3, clip.Length, where);
            Assert.All(pointer.Path, frame => Assert.True(Within(frame[1], frame[2], clip.Size), where + "the pointer leaves the surface."));
            Assert.All(pointer.Clicks, click => Assert.InRange(click, 0, clip.Length));
            Assert.True(pointer.Key is null || pointer.KeyTo > pointer.KeyFrom, where + "the key is never held.");
        }
    }

    /// <summary>Checks that keyframes go forward in time, within the scene, each with all its values.</summary>
    /// <param name="frames">The keyframes.</param>
    /// <param name="values">How many numbers a frame has, its time included.</param>
    /// <param name="length">The scene's length.</param>
    /// <param name="where">What a failure's message begins with.</param>
    private static void Forward(IReadOnlyList<IReadOnlyList<double>> frames, int values, double length, string where)
    {
        Assert.NotEmpty(frames);
        Assert.All(frames, frame => Assert.True(frame.Count == values && frame[0] >= 0 && frame[0] <= length, where + "a keyframe lies outside the scene or lacks a value."));
        Assert.All(frames.Zip(frames.Skip(1)), pair => Assert.True(pair.Second[0] > pair.First[0], where + "two keyframes are out of order."));
    }

    /// <summary>The clips of a version as a reader of a language sees them.</summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    /// <returns>The clips, in the same order in every language.</returns>
    private static IEnumerable<ClipScene> Clips(string version, string language) => Read(version, language).Features.SelectMany(feature => feature.Scenes).OfType<ClipScene>();

    /// <summary>Whether a picture is there in a language, whole or as what it changes in the English one.</summary>
    /// <param name="version">The version.</param>
    /// <param name="picture">The picture's name.</param>
    /// <param name="language">The language's tag, not English.</param>
    /// <returns><see langword="true"/> when the window would not show the English one.</returns>
    private static bool HasPicture(string version, string picture, string language) =>
        File.Exists(AppFile(WhatsNewCatalog.PictureFiles(Parse(version), picture, language)[0])) || File.Exists(AppFile(WhatsNewCatalog.PictureOverlay(Parse(version), picture, language)));

    /// <summary>
    /// Whether the pointer stands on a button in Windows' accent color: around its tip that color covers more than half, the rest
    /// being the letters on it.
    /// </summary>
    /// <param name="version">The clip's version.</param>
    /// <param name="language">Whose pictures to look at.</param>
    /// <param name="clip">The clip in that language.</param>
    /// <param name="time">The moment.</param>
    /// <returns>Whether there is such a button.</returns>
    private static bool StandsOnAccent(string version, string language, ClipScene clip, double time)
    {
        var sizes = WhatsNewCatalog.PictureSizes(Parse(version));
        var pointer = SceneMotion.PointerAt(clip.Pointer!, time);

        // The highest picture there at that moment, without what the pointer itself carries.
        var layer = clip.Layers.Last(layer => !layer.Follows && SceneMotion.OpacityAt(layer, time) > 0
            && pointer.X >= layer.X && pointer.X < layer.X + sizes[layer.Picture][0] && pointer.Y >= layer.Y && pointer.Y < layer.Y + sizes[layer.Picture][1]);
        var picture = new PngPixels(WhatsNewCatalog.PictureFiles(Parse(version), layer.Picture, language).Select(AppFile).First(File.Exists));
        string changes = AppFile(WhatsNewCatalog.PictureOverlay(Parse(version), layer.Picture, language));
        var over = File.Exists(changes) ? new PngPixels(changes) : null;
        double scale = picture.Width / sizes[layer.Picture][0];
        int accent = 0, seen = 0;
        for (double y = pointer.Y - 6; y <= pointer.Y + 6; y++)
        {
            for (double x = pointer.X - 10; x <= pointer.X + 10; x++)
            {
                int across = (int)((x - layer.X) * scale), down = (int)((y - layer.Y) * scale);
                if (across >= 0 && down >= 0 && across < picture.Width && down < picture.Height)
                {
                    var (red, green, blue, _) = over is not null && over[across, down].Opacity > 0 ? over[across, down] : picture[across, down];
                    seen++;
                    accent += Math.Abs(red - 76) <= NearAccent && Math.Abs(green - 194) <= NearAccent && Math.Abs(blue - 255) <= NearAccent ? 1 : 0;
                }
            }
        }

        return accent * 2 > seen;
    }

    /// <summary>Every scene in every size it is drawn in: in its story and in its feature's tile, in windows from narrow to wide.</summary>
    /// <param name="features">A version's features.</param>
    /// <returns>The scene, the size of its picture, and the place in words for a failure's message.</returns>
    /// <remarks>
    /// Below 500 a small tile's picture is less than 180 pixels wide: a hint of a picture, whatever it shows. The last one is the window as
    /// it opens.
    /// </remarks>
    private static IEnumerable<(PictureScene Scene, double Width, double Height, string Where)> Shown(IReadOnlyList<WhatsNewFeature> features) =>
        Enumerable.Range(0, 106).Select(i => 500d + (i * 20)).Append(WhatsNewLayout.OpenContentWidth).SelectMany(window => Shown(features, window));

    /// <summary>Every scene in the two sizes it is drawn in, in one window.</summary>
    /// <param name="features">A version's features.</param>
    /// <param name="window">The width of the window's content.</param>
    /// <returns>The scene, the size of its picture, and the place in words for a failure's message.</returns>
    private static IEnumerable<(PictureScene Scene, double Width, double Height, string Where)> Shown(IReadOnlyList<WhatsNewFeature> features, double window)
    {
        var layout = WhatsNewLayout.For(window);
        var tiles = WhatsNewLayout.Places(WhatsNewLayout.TileCount(features.Count), layout.TilesAreStacked);
        for (int i = 0; i < features.Count; i++)
        {
            foreach (var scene in features[i].Scenes)
            {
                yield return (scene, layout.PictureWidth, layout.PictureHeight, $"the story of {features[i].Id} in a window of {window}");
                if (i < tiles.Count)
                {
                    var (width, height) = layout.TilePicture(tiles[i]);
                    yield return (scene, width, height, $"the {tiles[i].Shape} tile of {features[i].Id} in a window of {window}");
                }
            }
        }
    }

    /// <summary>Whether a point lies on a picture.</summary>
    /// <param name="x">Its distance from the left edge.</param>
    /// <param name="y">Its distance from the top edge.</param>
    /// <param name="size">The picture's width and height.</param>
    /// <returns><see langword="true"/> on the picture or its edge.</returns>
    private static bool Within(double x, double y, IReadOnlyList<double> size) => x >= 0 && y >= 0 && x <= size[0] + 0.5 && y <= size[1] + 0.5;

    /// <summary>The addresses of a text's links, in order.</summary>
    /// <param name="runs">The parsed text.</param>
    /// <returns>The addresses.</returns>
    private static IEnumerable<string> Links(IEnumerable<MarkdownInline> runs) => runs.Where(run => run.Link is not null).Select(run => run.Link!.AbsoluteUri).Distinct();

    /// <summary>A text's keys, commands and file names.</summary>
    /// <param name="runs">The parsed text.</param>
    /// <returns>The code spans, in order.</returns>
    private static IEnumerable<string> Code(IEnumerable<MarkdownInline> runs) => runs.Where(run => run.Style.HasFlag(MarkdownStyle.Code)).Select(run => run.Text);

    /// <summary>A text as it is read, without its markup and without what stands in code spans.</summary>
    /// <param name="runs">The parsed text.</param>
    /// <returns>The words.</returns>
    private static string Plain(IEnumerable<MarkdownInline> runs) => string.Concat(runs.Select(run => run.Style.HasFlag(MarkdownStyle.Code) ? "x" : run.Text));

    /// <summary>Whether a text ends as a sentence does.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether its last sign is a full stop of any script.</returns>
    private static bool EndsASentence(string text) => text[^1] is '.' or '。';

    /// <summary>A text without the marks nobody sees (its direction, a shortcut's glue), to compare words.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words alone.</returns>
    private static string Unmarked(string text) => string.Concat(text.Where(c => c is not ('\u202B' or '\u202C' or '\u200E' or '\u200F' or '\u2060')));

    /// <summary>The cards of Settings by their English titles, each with the English title of its section, read from the page's markup.</summary>
    /// <returns>Section titles by card title.</returns>
    private static Dictionary<string, string> SettingsCards()
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace controls = "using:BetterClipboard.App.Controls";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var page = XDocument.Load(AppFile("Views/SettingsWindow.xaml")).Descendants().Single(element => (string?)element.Attribute(x + "Name") == "SettingsPage");
        var cards = new Dictionary<string, string>(StringComparer.Ordinal);
        string section = string.Empty;
        foreach (var element in page.Elements())
        {
            if (element.Name == xaml + "TextBlock")
            {
                section = English((string?)element.Attribute("Text"));
            }
            else if (element.Name == controls + "SettingsCard")
            {
                // Two cards of one title in different sections would make a link ambiguous; the first one is taken, as the app does.
                cards.TryAdd(English((string?)element.Attribute("Header")), section);
            }
        }

        Assert.True(cards.Count > 30, "The page's cards were not found: did its markup change?");
        return cards;
    }

    /// <summary>The English text of a localized attribute (<c>{loc:Tr Text='…'}</c>).</summary>
    /// <param name="value">The attribute's value.</param>
    /// <returns>The text; empty when it is no such value.</returns>
    private static string English(string? value) => TrText().Match(value ?? string.Empty) is { Success: true } match ? match.Groups["text"].Value : string.Empty;

    /// <summary>A PNG file's size in pixels, read from its header.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Width and height.</returns>
    private static (int Width, int Height) PngSize(string path)
    {
        Span<byte> header = stackalloc byte[24];
        using var stream = File.OpenRead(path);
        stream.ReadExactly(header);
        Assert.True(header[..4].SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']), $"{Path.GetFileName(path)} is no PNG.");
        return (BinaryPrimitives.ReadInt32BigEndian(header[16..]), BinaryPrimitives.ReadInt32BigEndian(header[20..]));
    }

    /// <summary>A version's content in a language.</summary>
    /// <param name="version">The version.</param>
    /// <param name="language">The language's tag.</param>
    /// <returns>The content.</returns>
    private static WhatsNewRelease Read(string version, string language) => WhatsNewCatalog.Read(Parse(version), language);

    /// <summary>Every text of a version as the window shows it.</summary>
    /// <param name="release">The version in a language.</param>
    /// <returns>The texts: tiles, stories, lines under pictures, names in pictures, smaller news and fixes.</returns>
    private static IEnumerable<string> Shown(WhatsNewRelease release) => release.Features
        .SelectMany(feature => new[] { feature.Title, feature.Summary, feature.Text }.Concat(feature.Scenes.SelectMany(scene => scene.Texts())))
        .Concat(release.Also.SelectMany(note => new[] { note.Title, note.Text }))
        .Concat(release.Fixes.SelectMany(group => group.Lines.Prepend(group.Area)));

    /// <summary>A version from its text.</summary>
    /// <param name="version">The text.</param>
    /// <returns>The version.</returns>
    /// <exception cref="ArgumentException">It is no version: a mistake in a test's own data.</exception>
    private static SemanticVersion Parse(string version) => SemanticVersion.TryParse(version, out var parsed) ? parsed : throw new ArgumentException(version);

    /// <summary>A file of the app's project.</summary>
    /// <param name="relative">Its path below the project, with forward slashes.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static string AppFile(string relative)
    {
        // The nearest folder above the test binaries that holds the solution, as SettingsPageSourceTests finds it.
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return Path.Combine(folder.FullName, "src", "BetterClipboard.App", relative.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }

    /// <summary>Marks a parser left standing: an asterisk, a backtick, or a bracket with an address behind it.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[*`]|\]\(|https?://")]
    private static partial Regex LeftOverMarks();

    /// <summary>A plus sign right behind a letter, a digit or another one, with nothing that keeps a line from ending there.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[\p{L}\p{Nd}+]\+|[\p{L}\p{Nd}]\u2060\+[\p{L}\p{Nd}]")]
    private static partial Regex PartedShortcut();

    /// <summary>A comma between two names in Latin letters, with the mark that keeps the signs of "Notepad++" in front of it or not.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[A-Za-z0-9+#][\u200E""”)]*,\s+[""“(]*[A-Za-z]")]
    private static partial Regex NameCommaName();

    /// <summary>A space behind a sign as wide as a character, before one, or between two Chinese characters.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[，。：；！？、）”] | [，。：；！？、（“]|\p{IsCJKUnifiedIdeographs} \p{IsCJKUnifiedIdeographs}")]
    private static partial Regex ChineseSpace();

    /// <summary>The text of a localized attribute, quoted either way.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex("^\\{loc:Tr Text=(?:'(?<text>[^']*)'|\"(?<text>[^\"]*)\")\\}$")]
    private static partial Regex TrText();
}
