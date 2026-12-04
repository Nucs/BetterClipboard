using System.Globalization;
using System.Text.Json;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for Settings › Panel › Peek on hover (CLAUDE.md §2.77): the four settings' defaults, round trip and hand-edited
/// values; the delay kept on the slider's steps; what the end of a rest does and what a wait for Shift does at each look at
/// the keyboard, for every combination; the delay in words in every language and in the user's number format; and the log's
/// English.
/// </summary>
public sealed class HoverPeekTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// A new install, and a settings file from before the card existed, peek at pictures and long texts after 450 ms without
    /// Shift: what the panel did before the settings came (the owner chose Shift off by default).
    /// </summary>
    [Fact]
    public void Defaults_AreThePeeksOfBefore_AlsoForAFileFromBefore()
    {
        var fresh = new AppSettings();
        Assert.True(fresh.PeekPicturesOnHover);
        Assert.True(fresh.PeekTextsOnHover);
        Assert.Equal(450, fresh.HoverPeekDelayMs);
        Assert.Equal(HoverPeek.DefaultDelayMs, fresh.HoverPeekDelayMs);
        Assert.False(fresh.PeekOnlyWithShift);

        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ \"Theme\": \"Dark\" }");
        var old = new SettingsStore(path).Load();
        Assert.True(old.PeekPicturesOnHover);
        Assert.True(old.PeekTextsOnHover);
        Assert.Equal(HoverPeek.DefaultDelayMs, old.HoverPeekDelayMs);
        Assert.False(old.PeekOnlyWithShift);
    }

    /// <summary>
    /// The four settings survive a reload under their own names; a hand-edited delay lands on the slider (below the least, above
    /// the greatest, between two steps) without the file being set aside.
    /// </summary>
    [Fact]
    public void Settings_RoundTripUnderTheirNames_AndAHandEditedDelayLandsOnTheSlider()
    {
        var path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with { PeekPicturesOnHover = false, PeekTextsOnHover = false, HoverPeekDelayMs = 1250, PeekOnlyWithShift = true });

        var read = new SettingsStore(path).Load();
        Assert.False(read.PeekPicturesOnHover);
        Assert.False(read.PeekTextsOnHover);
        Assert.Equal(1250, read.HoverPeekDelayMs);
        Assert.True(read.PeekOnlyWithShift);
        string file = File.ReadAllText(path);
        Assert.Contains("\"PeekPicturesOnHover\": false", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekTextsOnHover\": false", file, StringComparison.Ordinal);
        Assert.Contains("\"HoverPeekDelayMs\": 1250", file, StringComparison.Ordinal);
        Assert.Contains("\"PeekOnlyWithShift\": true", file, StringComparison.Ordinal);

        foreach (var (written, expected) in new[] { (0, 100), (-40, 100), (130, 150), (475, 500), (99_999, 2000) })
        {
            File.WriteAllText(path, "{ \"HoverPeekDelayMs\": " + written.ToString(CultureInfo.InvariantCulture) + " }");
            Assert.Equal(expected, new SettingsStore(path).Load().HoverPeekDelayMs);
        }

        Assert.Empty(Directory.GetFiles(temp.Path, "*.corrupt*"));
        Assert.Contains("\"PeekOnlyWithShift\":true", JsonSerializer.Serialize(new AppSettings { PeekOnlyWithShift = true }), StringComparison.Ordinal);
        Assert.Equal(100, new AppSettings { HoverPeekDelayMs = 33 }.Normalize().HoverPeekDelayMs);
    }

    /// <summary>
    /// The delay is kept within 100 ms to 2 s on a 50-ms step, the nearest one, a tie going to the longer; the ends of int's
    /// range never overflow.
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
    [InlineData(int.MaxValue, 2000)]
    public void NormalizeDelay_KeepsTheDelayOnTheSlider(int delayMs, int expected) =>
        Assert.Equal(expected, HoverPeek.NormalizeDelay(delayMs));

    /// <summary>
    /// For every delay from far below the range to far above it: the kept delay is in range, on a step, kept as it is when
    /// normalized again, never shorter for a longer delay, and never farther than half a step from a delay within range.
    /// </summary>
    [Fact]
    public void NormalizeDelay_AlwaysOnAStep_Idempotent_NeverDecreasing_AndNear()
    {
        int previous = int.MinValue;
        for (int delay = -500; delay <= 3000; delay++)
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

        Assert.Equal(0, (HoverPeek.DefaultDelayMs - HoverPeek.MinDelayMs) % HoverPeek.DelayStepMs);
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

    /// <summary>The delay in English words, with an invariant number format; a delay outside the slider is worded as kept.</summary>
    /// <param name="delayMs">The delay.</param>
    /// <param name="expected">Its words.</param>
    [Theory]
    [InlineData(450, "After 0.45 s")]
    [InlineData(100, "After 0.1 s")]
    [InlineData(1000, "After 1 s")]
    [InlineData(1250, "After 1.25 s")]
    [InlineData(2000, "After 2 s")]
    [InlineData(0, "After 0.1 s")]
    [InlineData(5000, "After 2 s")]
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

    /// <summary>The log's words stay English whatever the interface language, with the delay as kept.</summary>
    [Fact]
    public void DescribeForLog_IsEnglishInEveryLanguage()
    {
        var language = UiText.Language;
        var culture = CultureInfo.CurrentCulture;
        try
        {
            UiText.Language = "ru";
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.Equal("pictures on, long texts on, after 450 ms, without Shift", HoverPeek.DescribeForLog(true, true, 450, false));
            Assert.Equal("pictures off, long texts on, after 1250 ms, only with Shift held", HoverPeek.DescribeForLog(false, true, 1250, true));
            Assert.Equal("pictures on, long texts off, after 100 ms, without Shift", HoverPeek.DescribeForLog(true, false, 0, false));
        }
        finally
        {
            UiText.Language = language;
            CultureInfo.CurrentCulture = culture;
        }
    }
}
