using System.Globalization;
using System.Text.Json;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for Settings › Panel › Peek on hover (CLAUDE.md §2.77): the five settings' defaults (the long texts off with a 2-s
/// delay of their own since 2026-12-05), round trip, hand-edited values and the development builds' old names; each kind
/// reading its own switch and delay; the delays kept on the sliders' steps; what the end of a rest does and what a wait for
/// Shift does at each look at the keyboard, for every combination; a delay in words in every language and in the user's
/// number format; and the log's English.
/// </summary>
public sealed class HoverPeekTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// A new install, and a settings file from before the card existed: pictures peek after 450 ms (what the panel did before
    /// the settings came), long texts not at all with 2 s ready for when they are switched on (the owner's "disabled by
    /// default and be 2s by default", 2026-12-05), without Shift (the owner chose Shift off by default).
    /// </summary>
    [Fact]
    public void Defaults_PicturesAfter450Ms_LongTextsOffWith2s_AlsoForAFileFromBefore()
    {
        var fresh = new AppSettings();
        Assert.True(fresh.PeekPicturesOnHover);
        Assert.False(fresh.PeekLongTextsOnHover);
        Assert.Equal(450, fresh.PicturePeekDelayMs);
        Assert.Equal(2000, fresh.LongTextPeekDelayMs);
        Assert.Equal(HoverPeek.DefaultPictureDelayMs, fresh.PicturePeekDelayMs);
        Assert.Equal(HoverPeek.DefaultLongTextDelayMs, fresh.LongTextPeekDelayMs);
        Assert.False(fresh.PeekOnlyWithShift);
        Assert.True(HoverPeek.IsOn(fresh, HoverPeekKind.Picture));
        Assert.False(HoverPeek.IsOn(fresh, HoverPeekKind.Text));
        Assert.Equal(450, HoverPeek.DelayMs(fresh, HoverPeekKind.Picture));
        Assert.Equal(2000, HoverPeek.DelayMs(fresh, HoverPeekKind.Text));

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\" }");
        var old = new SettingsStore(path).Load();
        Assert.True(old.PeekPicturesOnHover);
        Assert.False(old.PeekLongTextsOnHover);
        Assert.Equal(HoverPeek.DefaultPictureDelayMs, old.PicturePeekDelayMs);
        Assert.Equal(HoverPeek.DefaultLongTextDelayMs, old.LongTextPeekDelayMs);
        Assert.False(old.PeekOnlyWithShift);
    }

    /// <summary>
    /// A file the development builds of 2026-12-04 and 2026-12-05 wrote holds the members' old names with the old defaults,
    /// "PeekTextsOnHover": true among them, which nobody chose. They are left behind: the text peek is off there too, both
    /// delays are their defaults, the next save writes only the new names, and nothing is set aside as corrupt.
    /// </summary>
    [Fact]
    public void TheDevelopmentBuildsOldNames_AreLeftBehind()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"SchemaVersion\": 2, \"PeekPicturesOnHover\": true, \"PeekTextsOnHover\": true, \"HoverPeekDelayMs\": 900, \"PeekOnlyWithShift\": false }");
        var store = new SettingsStore(path);
        var read = store.Load();
        Assert.True(read.PeekPicturesOnHover);
        Assert.False(read.PeekLongTextsOnHover);
        Assert.Equal(HoverPeek.DefaultPictureDelayMs, read.PicturePeekDelayMs);
        Assert.Equal(HoverPeek.DefaultLongTextDelayMs, read.LongTextPeekDelayMs);

        store.Update(s => s with { PeekOnlyWithShift = true });
        string file = File.ReadAllText(path);
        Assert.DoesNotContain("\"PeekTextsOnHover\"", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\"HoverPeekDelayMs\"", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekLongTextsOnHover\": false", file, StringComparison.Ordinal);
        Assert.Contains("\"PicturePeekDelayMs\": 450", file, StringComparison.Ordinal);
        Assert.Contains("\"LongTextPeekDelayMs\": 2000", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekOnlyWithShift\": true", file, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));
    }

    /// <summary>
    /// The five settings survive a reload under their own names; hand-edited delays land on the sliders (below the least,
    /// above the greatest, between two steps, the old maximum of 2 s passed) without the file being set aside.
    /// </summary>
    [Fact]
    public void Settings_RoundTripUnderTheirNames_AndHandEditedDelaysLandOnTheSliders()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with { PeekPicturesOnHover = false, PeekLongTextsOnHover = true, PicturePeekDelayMs = 1250, LongTextPeekDelayMs = 3500, PeekOnlyWithShift = true });

        var read = new SettingsStore(path).Load();
        Assert.False(read.PeekPicturesOnHover);
        Assert.True(read.PeekLongTextsOnHover);
        Assert.Equal(1250, read.PicturePeekDelayMs);
        Assert.Equal(3500, read.LongTextPeekDelayMs);
        Assert.True(read.PeekOnlyWithShift);
        string file = File.ReadAllText(path);
        Assert.Contains("\"PeekPicturesOnHover\": false", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekLongTextsOnHover\": true", file, StringComparison.Ordinal);
        Assert.Contains("\"PicturePeekDelayMs\": 1250", file, StringComparison.Ordinal);
        Assert.Contains("\"LongTextPeekDelayMs\": 3500", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekOnlyWithShift\": true", file, StringComparison.Ordinal);

        foreach (var (written, expected) in new[] { (0, 100), (-40, 100), (130, 150), (475, 500), (2600, 2600), (4974, 4950), (99_999, 5000) })
        {
            string number = written.ToString(CultureInfo.InvariantCulture);
            File.WriteAllText(path, "{ \"PicturePeekDelayMs\": " + number + ", \"LongTextPeekDelayMs\": " + number + " }");
            var edited = new SettingsStore(path).Load();
            Assert.Equal(expected, edited.PicturePeekDelayMs);
            Assert.Equal(expected, edited.LongTextPeekDelayMs);
        }

        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));
        Assert.Contains("\"PeekOnlyWithShift\":true", JsonSerializer.Serialize(new AppSettings { PeekOnlyWithShift = true }), StringComparison.Ordinal);
        var normalized = new AppSettings { PicturePeekDelayMs = 33, LongTextPeekDelayMs = 7777 }.Normalize();
        Assert.Equal(100, normalized.PicturePeekDelayMs);
        Assert.Equal(5000, normalized.LongTextPeekDelayMs);
    }

    /// <summary>
    /// Each kind of peek reads its own switch and its own delay, never the other's: the settings below differ in every member,
    /// so a mix-up of the two kinds shows. A hand-edited delay is read as its slider keeps it, each default is the kind's own,
    /// and no settings are refused.
    /// </summary>
    [Fact]
    public void IsOnAndDelayMs_EachKindReadsItsOwnSettings()
    {
        var settings = new AppSettings { PeekPicturesOnHover = false, PeekLongTextsOnHover = true, PicturePeekDelayMs = 700, LongTextPeekDelayMs = 3200 };
        Assert.False(HoverPeek.IsOn(settings, HoverPeekKind.Picture));
        Assert.True(HoverPeek.IsOn(settings, HoverPeekKind.Text));
        Assert.Equal(700, HoverPeek.DelayMs(settings, HoverPeekKind.Picture));
        Assert.Equal(3200, HoverPeek.DelayMs(settings, HoverPeekKind.Text));

        var flipped = settings with { PeekPicturesOnHover = true, PeekLongTextsOnHover = false };
        Assert.True(HoverPeek.IsOn(flipped, HoverPeekKind.Picture));
        Assert.False(HoverPeek.IsOn(flipped, HoverPeekKind.Text));

        var handEdited = new AppSettings { PicturePeekDelayMs = 0, LongTextPeekDelayMs = 99_999 };
        Assert.Equal(100, HoverPeek.DelayMs(handEdited, HoverPeekKind.Picture));
        Assert.Equal(5000, HoverPeek.DelayMs(handEdited, HoverPeekKind.Text));

        Assert.Equal(450, HoverPeek.DefaultDelayMs(HoverPeekKind.Picture));
        Assert.Equal(2000, HoverPeek.DefaultDelayMs(HoverPeekKind.Text));
        Assert.Throws<ArgumentNullException>(() => HoverPeek.IsOn(null!, HoverPeekKind.Picture));
        Assert.Throws<ArgumentNullException>(() => HoverPeek.DelayMs(null!, HoverPeekKind.Text));
        Assert.Throws<ArgumentNullException>(() => HoverPeek.DescribeForLog(null!));
    }

    /// <summary>
    /// A delay is kept within 100 ms to 5 s on a 50-ms step, the nearest one, a tie going to the longer; the ends of int's
    /// range never overflow, and the old maximum of 2 s is no limit any more.
    /// </summary>
    /// <param name="delayMs">A delay as written.</param>
    /// <param name="expected">The delay kept.</param>
    [Theory]
    [InlineData(int.MinValue, 100)]
    [InlineData(-5, 100)]
    [InlineData(0, 100)]
    [InlineData(99, 100)]
    [InlineData(100, 100)]
    [InlineData(124, 100)]
    [InlineData(125, 150)]
    [InlineData(130, 150)]
    [InlineData(449, 450)]
    [InlineData(450, 450)]
    [InlineData(474, 450)]
    [InlineData(475, 500)]
    [InlineData(1999, 2000)]
    [InlineData(2000, 2000)]
    [InlineData(2001, 2000)]
    [InlineData(2030, 2050)]
    [InlineData(4974, 4950)]
    [InlineData(4975, 5000)]
    [InlineData(5000, 5000)]
    [InlineData(5001, 5000)]
    [InlineData(int.MaxValue, 5000)]
    public void NormalizeDelay_KeepsTheDelayOnTheSlider(int delayMs, int expected) =>
        Assert.Equal(expected, HoverPeek.NormalizeDelay(delayMs));

    /// <summary>
    /// For every delay from far below the range to far above it: the kept delay is in range, on a step, kept as it is when
    /// normalized again, never shorter for a longer delay, and never farther than half a step from a delay within range. Both
    /// defaults are on a step, and the long texts' 2 s leaves room for a longer wait on its slider.
    /// </summary>
    [Fact]
    public void NormalizeDelay_AlwaysOnAStep_Idempotent_NeverDecreasing_AndNear()
    {
        int previous = int.MinValue;
        for (int delay = -500; delay <= 6000; delay++)
        {
            int kept = HoverPeek.NormalizeDelay(delay);
            Assert.InRange(kept, HoverPeek.MinDelayMs, HoverPeek.MaxDelayMs);
            Assert.Equal(0, (kept - HoverPeek.MinDelayMs) % HoverPeek.DelayStepMs);
            Assert.Equal(kept, HoverPeek.NormalizeDelay(kept));
            Assert.True(kept >= previous, $"{delay} ms kept as {kept}, shorter than {previous}");
            if (delay is >= HoverPeek.MinDelayMs and <= HoverPeek.MaxDelayMs)
            {
                Assert.True(Math.Abs(kept - delay) <= HoverPeek.DelayStepMs / 2, $"{delay} ms kept as {kept}");
            }

            previous = kept;
        }

        foreach (int defaultDelay in new[] { HoverPeek.DefaultPictureDelayMs, HoverPeek.DefaultLongTextDelayMs })
        {
            Assert.Equal(defaultDelay, HoverPeek.NormalizeDelay(defaultDelay));
            Assert.Equal(0, (defaultDelay - HoverPeek.MinDelayMs) % HoverPeek.DelayStepMs);
        }

        Assert.True(HoverPeek.DefaultLongTextDelayMs < HoverPeek.MaxDelayMs);
    }

    /// <summary>The end of a rest, for each of the eight combinations of a peek on, Shift asked for, and Shift held.</summary>
    /// <param name="peekOn">Whether the peek is on.</param>
    /// <param name="onlyWithShift">Whether Shift is asked for.</param>
    /// <param name="shiftDown">Whether Shift is held at the end of the rest.</param>
    /// <param name="expected">What the panel does.</param>
    [Theory]
    [InlineData(false, false, false, HoverPeekStep.None)]
    [InlineData(false, false, true, HoverPeekStep.None)]
    [InlineData(false, true, false, HoverPeekStep.None)]
    [InlineData(false, true, true, HoverPeekStep.None)]
    [InlineData(true, false, false, HoverPeekStep.Open)]
    [InlineData(true, false, true, HoverPeekStep.Open)]
    [InlineData(true, true, false, HoverPeekStep.WaitForShift)]
    [InlineData(true, true, true, HoverPeekStep.Open)]
    public void AfterRest_OpensWaitsOrDoesNothing(bool peekOn, bool onlyWithShift, bool shiftDown, HoverPeekStep expected) =>
        Assert.Equal(expected, HoverPeek.AfterRest(peekOn, onlyWithShift, shiftDown));

    /// <summary>
    /// The rule written another way, against all eight combinations: a peek opens exactly when it is on and Shift is held or
    /// not asked for, and waits exactly when it is on, asked for Shift and Shift is up.
    /// </summary>
    [Fact]
    public void AfterRest_AgreesWithTheRuleWrittenAnotherWay()
    {
        foreach (bool on in new[] { false, true })
        {
            foreach (bool asked in new[] { false, true })
            {
                foreach (bool held in new[] { false, true })
                {
                    var step = HoverPeek.AfterRest(on, asked, held);
                    Assert.Equal(on && (held || !asked), step == HoverPeekStep.Open);
                    Assert.Equal(on && asked && !held, step == HoverPeekStep.WaitForShift);
                    Assert.Equal(!on, step == HoverPeekStep.None);
                }
            }
        }
    }

    /// <summary>
    /// A wait for Shift opens the peek as soon as Shift is down (also at its very end), keeps waiting while it is up, and gives
    /// up once 30 s passed; a negative wait (a clock read twice in the wrong order) is no wait at all.
    /// </summary>
    /// <param name="shiftDown">Whether Shift is down at this look.</param>
    /// <param name="waitedMs">How long the rest has waited, in milliseconds.</param>
    /// <param name="expected">What the wait does.</param>
    [Theory]
    [InlineData(true, 0, HoverPeekStep.Open)]
    [InlineData(true, 29_999, HoverPeekStep.Open)]
    [InlineData(true, 31_000, HoverPeekStep.Open)]
    [InlineData(false, 0, HoverPeekStep.WaitForShift)]
    [InlineData(false, 50, HoverPeekStep.WaitForShift)]
    [InlineData(false, 29_999, HoverPeekStep.WaitForShift)]
    [InlineData(false, 30_000, HoverPeekStep.None)]
    [InlineData(false, 3_600_000, HoverPeekStep.None)]
    [InlineData(false, -1_000, HoverPeekStep.WaitForShift)]
    public void WhileWaitingForShift_OpensOnShift_GivesUpAfterThirtySeconds(bool shiftDown, int waitedMs, HoverPeekStep expected) =>
        Assert.Equal(expected, HoverPeek.WhileWaitingForShift(shiftDown, TimeSpan.FromMilliseconds(waitedMs)));

    /// <summary>
    /// The keyboard is looked at quicker than a tap of Shift lasts (about 80 ms and more), so a tap opens the peek; the wait is
    /// bounded, so a resting mouse forgotten on a card stops the looking.
    /// </summary>
    [Fact]
    public void ShiftPoll_CatchesATap_AndTheWaitIsBounded()
    {
        Assert.True(HoverPeek.ShiftPollInterval < TimeSpan.FromMilliseconds(80));
        Assert.True(HoverPeek.ShiftPollInterval > TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(30), HoverPeek.ShiftWait);
    }

    /// <summary>
    /// With nothing under way, every pointer event starts the countdown (the panel's other gates decide); with a countdown
    /// running or a rest waiting for Shift, only a real move restarts it: neither a replay nor an event while the cursor is
    /// still at the rest's spot, the stray move the live check found about a second into a rest (CLAUDE.md §2.77).
    /// </summary>
    /// <param name="pending">Whether a countdown runs or a rest waits for Shift.</param>
    /// <param name="replayed">Whether WinUI marked the event as a replay.</param>
    /// <param name="cursorStill">Whether the cursor is still where the rest started.</param>
    /// <param name="expected">Whether the event starts a new rest.</param>
    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    public void StartsNewRest_OnlyARealMoveRestartsARestUnderWay(bool pending, bool replayed, bool cursorStill, bool expected) =>
        Assert.Equal(expected, HoverPeek.StartsNewRest(pending, replayed, cursorStill));

    /// <summary>A delay in English words, with an invariant number format; a delay outside the sliders is worded as kept.</summary>
    /// <param name="delayMs">The delay.</param>
    /// <param name="expected">Its words.</param>
    [Theory]
    [InlineData(450, "After 0.45 s")]
    [InlineData(100, "After 0.1 s")]
    [InlineData(1000, "After 1 s")]
    [InlineData(1250, "After 1.25 s")]
    [InlineData(2000, "After 2 s")]
    [InlineData(3750, "After 3.75 s")]
    [InlineData(5000, "After 5 s")]
    [InlineData(0, "After 0.1 s")]
    [InlineData(9000, "After 5 s")]
    public void DescribeDelay_WordsTheDelayInEnglish(int delayMs, string expected)
    {
        var language = UiText.Language;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            UiText.Language = "en";
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(expected, HoverPeek.DescribeDelay(delayMs));
        }
        finally
        {
            UiText.Language = language;
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>
    /// Every step's words in every shipped language: translated (never the English text) and holding the number; Russian's,
    /// Chinese's and Hebrew's exact words; and the number in the user's own format (a comma where the region writes one).
    /// </summary>
    [Fact]
    public void DescribeDelay_EveryStepInEveryLanguage_InTheUsersNumberFormat()
    {
        var language = UiText.Language;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            foreach (var tag in new[] { "zh-Hans", "ru", "es", "he" })
            {
                for (int delay = HoverPeek.MinDelayMs; delay <= HoverPeek.MaxDelayMs; delay += HoverPeek.DelayStepMs)
                {
                    UiText.Language = "en";
                    string english = HoverPeek.DescribeDelay(delay);
                    UiText.Language = tag;
                    string translated = HoverPeek.DescribeDelay(delay);
                    Assert.NotEqual(english, translated);
                    Assert.Contains((delay / 1000.0).ToString("0.##", CultureInfo.InvariantCulture), translated, StringComparison.Ordinal);
                }
            }

            UiText.Language = "ru";
            Assert.Equal("Через 0.45 с", HoverPeek.DescribeDelay(450));
            UiText.Language = "zh-Hans";
            Assert.Equal("0.45 秒后", HoverPeek.DescribeDelay(450));
            Assert.Equal("2 秒后", HoverPeek.DescribeDelay(2000));
            UiText.Language = "he";
            Assert.Contains("אחרי 1.5 שנ׳", HoverPeek.DescribeDelay(1500), StringComparison.Ordinal);

            UiText.Language = "en";
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("After 0,45 s", HoverPeek.DescribeDelay(450));
        }
        finally
        {
            UiText.Language = language;
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>
    /// The log's words stay English whatever the interface language, with each peek's delay as kept, also for a peek that is
    /// off; the defaults are worded as the settings' own defaults are.
    /// </summary>
    [Fact]
    public void DescribeForLog_IsEnglishInEveryLanguage()
    {
        var language = UiText.Language;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            UiText.Language = "ru";
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.Equal("pictures on (after 450 ms), long texts off (after 2000 ms), without Shift", HoverPeek.DescribeForLog(true, 450, false, 2000, false));
            Assert.Equal("pictures off (after 1250 ms), long texts on (after 3500 ms), only with Shift held", HoverPeek.DescribeForLog(false, 1250, true, 3500, true));
            Assert.Equal("pictures on (after 100 ms), long texts on (after 5000 ms), without Shift", HoverPeek.DescribeForLog(true, 0, true, 99_999, false));
            Assert.Equal("pictures on (after 450 ms), long texts off (after 2000 ms), without Shift", HoverPeek.DescribeForLog(new AppSettings()));
            Assert.Equal(
                "pictures off (after 700 ms), long texts on (after 3200 ms), only with Shift held",
                HoverPeek.DescribeForLog(new AppSettings { PeekPicturesOnHover = false, PeekLongTextsOnHover = true, PicturePeekDelayMs = 700, LongTextPeekDelayMs = 3200, PeekOnlyWithShift = true }));
        }
        finally
        {
            UiText.Language = language;
            CultureInfo.CurrentCulture = culture;
        }
    }
}
