using System.Buffers.Binary;
using System.Globalization;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// A version's page in the What's new window (CLAUDE.md §2.96): what of it is in view and what of that moves, where its picture
/// files are found, and the lines made of its numbers and dates.
/// </summary>
public sealed class WhatsNewPageTests
{
    /// <summary>How much of the page the window shows at the size it opens with.</summary>
    private const double Viewport = 748;

    /// <summary>Where the smaller news and the fixes begin.</summary>
    private const double Last = 2644;

    /// <summary>How long the page is.</summary>
    private const double Extent = 3000;

    /// <summary>Where the four stories of a page like 0.2.17's begin.</summary>
    private static readonly double[] Stories = [620, 1126, 1632, 2138];

    /// <summary>At the top the tiles count, and the big one plays; a little scrolling changes nothing about that.</summary>
    /// <param name="offset">How far the page is scrolled.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void Find_AtTheTop_TheBigTilePlays(double offset) =>
        Assert.Equal(new WhatsNewPlace(WhatsNewPlace.Top, false, WhatsNewPlace.Top, true, true), Find(offset));

    /// <summary>The story that has reached the middle of the window is the one the page is at, and the only one that plays.</summary>
    [Fact]
    public void Find_TheStoryInTheMiddlePlays()
    {
        // The first story is in the middle while the tiles still show above it: they may play under the mouse, the big one not.
        Assert.Equal(new WhatsNewPlace(0, false, 0, false, true), Find(300));
        Assert.Equal(new WhatsNewPlace(0, false, 0, false, false), Find(505));
        Assert.Equal(0, Find(751).Story);
        Assert.Equal(1, Find(753).Story);
        Assert.Equal(2, Find(1500).Story);
    }

    /// <summary>At the end the list marks the fixes, while the last story plays as long as it shows.</summary>
    [Fact]
    public void Find_AtTheEnd_MarksTheFixes()
    {
        Assert.Equal(new WhatsNewPlace(3, true, 3, false, false), Find(Extent - Viewport));

        // Few fixes under a tall window: they never reach its upper half, and the end of the page marks them all the same.
        Assert.False(WhatsNewPlace.Find(1299 - 10, 700, 2000, [100], 1900).AtFixes);
        Assert.True(WhatsNewPlace.Find(1300, 700, 2000, [100], 1900).AtFixes);

        // Long lists of fixes: scrolled past the last story, nothing plays any more.
        var past = WhatsNewPlace.Find(2600, Viewport, 4000, Stories, Last);
        Assert.Equal(new WhatsNewPlace(3, true, WhatsNewPlace.Top, false, false), past);
    }

    /// <summary>Wherever the page is, one large picture moves at most, and scrolling down never leads back to an earlier story.</summary>
    [Fact]
    public void Find_OneLargePictureMovesAtMost()
    {
        int before = WhatsNewPlace.Top;
        for (double offset = 0; offset <= Extent - Viewport; offset += 3)
        {
            var place = Find(offset);
            Assert.False(place.BigTilePlays && place.PlayingStory != WhatsNewPlace.Top, $"Two large pictures move at {offset}.");
            Assert.True(place.Story >= before, $"The page went back to story {place.Story} at {offset}.");
            Assert.True(place.PlayingStory == WhatsNewPlace.Top || place.PlayingStory == place.Story, $"Another story plays at {offset}.");
            before = place.Story;
        }

        Assert.Equal(Stories.Length - 1, before);
    }

    /// <summary>A version without stories (only fixes) has a place too: its list, from the top on.</summary>
    [Fact]
    public void Find_WithoutStories_MarksTheFixes()
    {
        var place = WhatsNewPlace.Find(0, Viewport, 900, [], 60);
        Assert.True(place.AtFixes);
        Assert.Equal(WhatsNewPlace.Top, place.Story);
        Assert.Throws<ArgumentNullException>(() => WhatsNewPlace.Find(0, Viewport, Extent, null!, Last));
    }

    /// <summary>What the user went to is marked and plays, also where the scroll position alone would say something else.</summary>
    [Fact]
    public void Chosen_WinsOverTheScrollPosition()
    {
        // The last story of a short page: scrolled as far as it goes, the fixes would be marked.
        var end = Find(Extent - Viewport);
        Assert.Equal(new WhatsNewPlace(3, false, 3, false, false), end.Chosen(3, Stories.Length));
        Assert.Equal(new WhatsNewPlace(2, false, 2, false, false), end.Chosen(2, Stories.Length));
        Assert.True(end.Chosen(Stories.Length, Stories.Length).AtFixes);

        // On the way up to the top, from the first story on, the big tile plays already.
        Assert.Equal(new WhatsNewPlace(WhatsNewPlace.Top, false, WhatsNewPlace.Top, true, true), Find(300).Chosen(WhatsNewPlace.Top, Stories.Length));
    }

    /// <summary>The arrow keys go from the top through every story to the last part and back, and stop at both ends.</summary>
    [Fact]
    public void Next_GoesThroughEveryStop()
    {
        var place = Find(0);
        Assert.Null(place.Next(-1, Stories.Length));
        var stops = new List<int>();
        while (place.Next(1, Stories.Length) is { } stop)
        {
            stops.Add(stop);
            place = place.Chosen(stop, Stories.Length);
        }

        Assert.Equal([0, 1, 2, 3, 4], stops);
        Assert.Equal(3, place.Next(-1, Stories.Length));
        Assert.Equal(WhatsNewPlace.Top, Find(300).Next(-1, Stories.Length));
    }

    /// <summary>
    /// A picture is decoded for the pixels it is drawn on: never larger than its file, never less than one, and each way to the nearest
    /// whole pixel, so that it is never a row or a column off (the last three, 0.2.16's first story at 125 % among them).
    /// </summary>
    /// <param name="scale">The size it is drawn at.</param>
    /// <param name="pixelScale">The screen's scaling.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="expectedWidth">The width to decode.</param>
    /// <param name="expectedHeight">The height to decode.</param>
    [Theory]
    [InlineData(1, 1, 640, 480, 640, 480)]
    [InlineData(0.5, 2, 640, 480, 640, 480)]
    [InlineData(0.4, 1.5, 640, 480, 384, 288)]
    [InlineData(1, 2, 640, 480, 1280, 960)]
    [InlineData(3, 2, 640, 480, 1280, 960)]
    [InlineData(0, 1, 640, 480, 1, 1)]
    [InlineData(1.000000001, 1, 640, 480, 640, 480)]
    [InlineData(1, 1.25, 993, 952, 1241, 1190)]
    [InlineData(1, 1.25, 741, 611, 926, 764)]
    [InlineData(0.7001, 1, 640, 480, 448, 336)]
    public void DecodeSize_FitsTheScreen(double scale, double pixelScale, double width, double height, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), new WhatsNewPicture("a.png", width, height, (int)width * 2).DecodeSize(scale, pixelScale));

    /// <summary>
    /// A picture that stands alone is drawn in the size it was decoded to: whole pixels both ways, less than one off its own size, on
    /// every screen and at every scale. Until 2026-12-30 a tile's picture was stretched by up to half a row, and its letters were soft.
    /// </summary>
    [Fact]
    public void DrawnSize_IsWholePixels()
    {
        // The panel's picture in a tile at 100 %: 838 by 1544 pixels in the file, 288 by 531 decoded.
        var panel = new WhatsNewPicture("a.png", 419, 772, 838);
        double tile = 268.0 / 390;
        var (width, height) = panel.DrawnSize(tile, 1);
        Assert.Equal(288, width * tile, 9);
        Assert.Equal(531, height * tile, 9);

        foreach (double pixelScale in new[] { 1, 1.25, 1.5, 1.75 })
        {
            for (double scale = 0.4; scale < 1; scale += 0.0137)
            {
                var drawn = panel.DrawnSize(scale, pixelScale);
                double across = drawn.Width * scale * pixelScale;
                double down = drawn.Height * scale * pixelScale;
                Assert.Equal(Math.Round(across), across, 6);
                Assert.Equal(Math.Round(down), down, 6);
                Assert.Equal(panel.DecodeSize(scale, pixelScale), ((int)Math.Round(across), (int)Math.Round(down)));
                Assert.InRange(across - (419 * scale * pixelScale), -0.501, 0.501);
                Assert.InRange(down - (772 * scale * pixelScale), -0.501, 0.501);
            }
        }

        // Its file has no pixels to spare, or there is no box yet: its own size.
        Assert.Equal((419, 772), panel.DrawnSize(1, 2));
        Assert.Equal((419, 772), panel.DrawnSize(1.3, 2));
        Assert.Equal((419, 772), panel.DrawnSize(0, 1));
        Assert.Equal((419, 772), panel.DrawnSize(1, 1));
    }

    /// <summary>Only a whole PNG header has a size; whatever else lies there counts as no picture, and nothing throws.</summary>
    [Fact]
    public void ReadSize_TakesPngOnly()
    {
        using var folder = new TempDirectory();
        string file = Path.Combine(folder.Path, "a.png");
        Assert.Null(WhatsNewPictureFiles.ReadSize(file));
        Assert.Null(WhatsNewPictureFiles.ReadSize(folder.Path));

        WritePicture(file, 1280, 960);
        Assert.Equal((1280, 960), WhatsNewPictureFiles.ReadSize(file));
        WritePicture(file, 0, 960);
        Assert.Null(WhatsNewPictureFiles.ReadSize(file));

        File.WriteAllBytes(file, new byte[10]);
        Assert.Null(WhatsNewPictureFiles.ReadSize(file));
        File.WriteAllBytes(file, new byte[64]);
        Assert.Null(WhatsNewPictureFiles.ReadSize(file));
    }

    /// <summary>
    /// The reader's own language comes first, English stands in for a picture that language does not have, and a picture that lies
    /// nowhere is counted, not missed: the words are all there.
    /// </summary>
    [Fact]
    public void Load_TakesTheReadersPictureElseTheEnglishOne()
    {
        using var folder = new TempDirectory();
        var version = WhatsNewCatalog.AllVersions()[0];
        var sizes = WhatsNewCatalog.PictureSizes(version);
        string[] names = [.. sizes.Keys.Take(2)];
        string inEnglish = Path.Combine(folder.Path, "Assets", "WhatsNew", version.ToString(), names[0] + ".png");
        string inRussian = Path.Combine(folder.Path, "Assets", "WhatsNew", version.ToString(), names[1] + ".ru.png");
        Directory.CreateDirectory(Path.GetDirectoryName(inEnglish)!);
        WritePicture(inEnglish, 111, 60);
        WritePicture(Path.ChangeExtension(inRussian, null)[..^3] + ".png", 222, 60);
        WritePicture(inRussian, 333, 60);

        var russian = WhatsNewCatalog.Load(version, "ru", folder.Path);
        Assert.Equal(inEnglish, russian.Pictures[names[0]].File);
        Assert.Equal((inRussian, 333), (russian.Pictures[names[1]].File, russian.Pictures[names[1]].PixelWidth));
        Assert.Equal(sizes.Count - 2, russian.MissingPictures);

        // The size its scenes count on comes from the content, whatever the file's own resolution.
        Assert.Equal((sizes[names[1]][0], sizes[names[1]][1]), (russian.Pictures[names[1]].Width, russian.Pictures[names[1]].Height));
        Assert.Equal(222, WhatsNewCatalog.Load(version, "en", folder.Path).Pictures[names[1]].PixelWidth);
        Assert.NotEmpty(russian.Release.Features);
    }

    /// <summary>
    /// What a language changes is laid over the English picture, and only where it can belong to it: not in another size, not over a
    /// picture that language has whole, and never for an English reader.
    /// </summary>
    [Fact]
    public void Load_LaysALanguagesChangesOverTheEnglishPicture()
    {
        using var folder = new TempDirectory();
        var version = WhatsNewCatalog.AllVersions()[0];
        string pictures = Path.Combine(folder.Path, "Assets", "WhatsNew", version.ToString());
        Directory.CreateDirectory(pictures);
        string[] names = [.. WhatsNewCatalog.PictureSizes(version).Keys.Take(3)];
        foreach (string name in names)
        {
            WritePicture(Path.Combine(pictures, name + ".png"), 222, 60);
        }

        WritePicture(Path.Combine(pictures, names[0] + ".ru.over.png"), 222, 60);
        WritePicture(Path.Combine(pictures, names[1] + ".ru.over.png"), 222, 61);
        WritePicture(Path.Combine(pictures, names[2] + ".ru.over.png"), 222, 60);
        WritePicture(Path.Combine(pictures, names[2] + ".ru.png"), 222, 60);

        var russian = WhatsNewCatalog.Load(version, "ru", folder.Path).Pictures;
        Assert.Equal((Path.Combine(pictures, names[0] + ".png"), Path.Combine(pictures, names[0] + ".ru.over.png")), (russian[names[0]].File, russian[names[0]].Over));
        Assert.Null(russian[names[1]].Over);
        Assert.Equal((Path.Combine(pictures, names[2] + ".ru.png"), null), (russian[names[2]].File, russian[names[2]].Over));

        Assert.All(new[] { "en", "es" }, other => Assert.All(WhatsNewCatalog.Load(version, other, folder.Path).Pictures.Values, picture => Assert.Null(picture.Over)));
    }

    /// <summary>The line beside a version's number: its day, or that it came today, then what it has, each only where there is some.</summary>
    [Fact]
    public void Info_NamesTheDayAndTheCounts()
    {
        var day = new DateOnly(2026, 12, 25);
        Assert.Equal("25 Dec 2026 · 5 new, 23 fixed", Info(Release(day, 3, 2, 20, 3)));
        Assert.Equal("Updated today · 5 new, 23 fixed", Info(Release(day, 3, 2, 20, 3), updatedToday: true));
        Assert.Equal("25 Dec 2026 · 1 new", Info(Release(day, 1, 0)));
        Assert.Equal("25 Dec 2026 · 1 fixed", Info(Release(day, 0, 0, 1)));

        // A version in the making has no day yet.
        Assert.Equal("4 new, 4 fixed", Info(Release(null, 4, 0, 4)));
        Assert.Equal(string.Empty, Info(Release(null, 0, 0)));
    }

    /// <summary>The list has room for a short date: the year only where it is another one.</summary>
    [Fact]
    public void RowDate_IsShort()
    {
        var today = new DateOnly(2026, 12, 29);
        Assert.Equal("25 Dec", WhatsNewText.RowDate(new DateOnly(2026, 12, 25), false, today, UiText.English, CultureInfo.InvariantCulture));
        Assert.Equal("25 Dec 2025", WhatsNewText.RowDate(new DateOnly(2025, 12, 25), false, today, UiText.English, CultureInfo.InvariantCulture));
        Assert.Equal("today", WhatsNewText.RowDate(new DateOnly(2026, 12, 25), true, today, UiText.English, CultureInfo.InvariantCulture));
        Assert.Equal(string.Empty, WhatsNewText.RowDate(null, false, today, UiText.English, CultureInfo.InvariantCulture));
    }

    /// <summary>The last line of a version's contents says what stands under its stories, and nothing where nothing does.</summary>
    [Fact]
    public void LastRow_SaysWhatIsUnderTheStories()
    {
        Assert.Equal("3 more, 12 fixes", WhatsNewText.LastRow(Release(null, 2, 3, 12), UiText.English));
        Assert.Equal("1 fix", WhatsNewText.LastRow(Release(null, 2, 0, 1), UiText.English));
        Assert.Equal("2 more", WhatsNewText.LastRow(Release(null, 2, 2), UiText.English));
        Assert.Equal(string.Empty, WhatsNewText.LastRow(Release(null, 2, 0), UiText.English));
        Assert.Equal("Fixed: Pasting", WhatsNewText.FixesHeading("Pasting", UiText.English));
        Assert.Equal("Fixed", WhatsNewText.FixesHeading(string.Empty, UiText.English));
    }

    /// <summary>
    /// The same lines in the other languages, with their own order, separators and number of plural forms. A Hebrew line runs right
    /// to left as a whole.
    /// </summary>
    /// <param name="tag">The language.</param>
    /// <param name="info">The line beside the version's number.</param>
    /// <param name="last">The last line of its contents.</param>
    /// <param name="today">The first piece on the day it came.</param>
    [Theory]
    [InlineData("zh-Hans", "2026年12月25日 · 新增 5 项、修复 23 项", "另有 2 项、23 项修复", "今天更新")]
    [InlineData("ru", "25 дек. 2026 · 5 новинок, 23 исправления", "ещё 2 новинки, 23 исправления", "Обновлено сегодня")]
    [InlineData("es", "25 dic 2026 · 5 novedades, 23 correcciones", "2 más, 23 correcciones", "Actualizado hoy")]
    [InlineData("he", "25 דצמ׳ 2026 · 5 חידושים, 23 תיקונים", "עוד 2 חידושים, 23 תיקונים", "עודכן היום")]
    public void Lines_InEveryLanguage(string tag, string info, string last, string today)
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = tag;
            var release = Release(new DateOnly(2026, 12, 25), 3, 2, 20, 3);
            Assert.Equal(info, Plain(WhatsNewText.Info(release, false, UiText.Current)));
            Assert.Equal(last, Plain(WhatsNewText.LastRow(release, UiText.Current)));
            Assert.StartsWith(today + " · ", Plain(WhatsNewText.Info(release, true, UiText.Current)), StringComparison.Ordinal);
            if (UiText.Current.IsRightToLeft)
            {
                // One run from the first to the last character: two runs side by side would change places.
                string line = WhatsNewText.Info(release, false, UiText.Current);
                Assert.Equal('\u202B', line[0]);
                Assert.Equal('\u202C', line[^1]);
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>A text without the marks that order it from right to left: what is compared are its words.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words, with ordinary spaces.</returns>
    private static string Plain(string text) => new([.. text.Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format).Select(c => c is '\u00A0' or '\u202F' ? ' ' : c)]);

    /// <summary>The place at a scroll position of the page above.</summary>
    /// <param name="offset">How far it is scrolled.</param>
    /// <returns>The place.</returns>
    private static WhatsNewPlace Find(double offset) => WhatsNewPlace.Find(offset, Viewport, Extent, Stories, Last);

    /// <summary>The line beside a version's number, with English month names whatever Windows speaks.</summary>
    /// <param name="release">The version.</param>
    /// <param name="updatedToday">Whether it came today.</param>
    /// <returns>The line.</returns>
    private static string Info(WhatsNewRelease release, bool updatedToday = false) => WhatsNewText.Info(release, updatedToday, UiText.English, CultureInfo.InvariantCulture);

    /// <summary>A version with so many things of each kind.</summary>
    /// <param name="date">Its day.</param>
    /// <param name="features">How many stories.</param>
    /// <param name="also">How many smaller news.</param>
    /// <param name="fixes">How many fixes in each group.</param>
    /// <returns>The version.</returns>
    private static WhatsNewRelease Release(DateOnly? date, int features, int also, params int[] fixes) => new(
        new SemanticVersion(1, 2, 3),
        date,
        [.. Enumerable.Range(0, features).Select(i => new WhatsNewFeature($"f{i}", $"Feature {i}", "What it does.", "What it does, told longer.", WhatsNewAction.None, null, []))],
        [.. Enumerable.Range(0, also).Select(i => new WhatsNewNote($"Note {i}", "A sentence."))],
        [.. fixes.Select((count, i) => new WhatsNewFixGroup($"Area {i}", [.. Enumerable.Range(0, count).Select(line => $"Line {line}.")]))]);

    /// <summary>Writes the header of a PNG file, all that is read of one here.</summary>
    /// <param name="file">The file.</param>
    /// <param name="width">Its width in pixels.</param>
    /// <param name="height">Its height in pixels.</param>
    private static void WritePicture(string file, int width, int height)
    {
        byte[] header = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20), height);
        File.WriteAllBytes(file, header);
    }
}
