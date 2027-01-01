using System.Globalization;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The words of the reset's dialog (CLAUDE.md §2.97): what stays, what the box means while it is not ticked, what is lost once it is and
/// when, and a button that says "delete" whenever it does.
/// </summary>
public sealed class SettingsResetTextTests
{
    private const long MB = 1024L * 1024;

    /// <summary>The settings as a fresh start has them.</summary>
    private static readonly AppSettings Defaults = new AppSettings().Normalize();

    /// <summary>The dialog starts with what the user fears for, names what stays, and says where the settings of now go.</summary>
    [Fact]
    public void Intro_SaysWhatStays() => English(() => Assert.Equal(
        "Everything you copied stays, with pins, groups and titles. "
        + "These settings stay as they are: Pause capturing, Error reports, Ignored apps, Language, Start with Windows. "
        + "The settings you have now are archived in the data folder first, in a file that is kept for good.",
        SettingsResetText.Intro()));

    /// <summary>The box unticked: the settings above it stay, and why.</summary>
    [Fact]
    public void Unticked_SaysWhatStaysAndWhy() => English(() =>
    {
        Assert.Equal("Unticked, this setting stays as it is, because its default can delete something.", SettingsResetText.Unticked(1));
        Assert.Equal("Unticked, these 3 settings stay as they are, because their defaults can delete something.", SettingsResetText.Unticked(3));
    });

    /// <summary>
    /// Chinese has one form for every number, so its line has to fit a single setting as well: "their defaults" (它们) said of one does not.
    /// </summary>
    [Fact]
    public void Unticked_InChinese_FitsOneSettingToo()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            Assert.Equal("不勾选时，这 1 项设置保持不变，因为其默认值可能会删除某些内容。", SettingsResetText.Unticked(1));
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>
    /// The size budget: how much goes when Settings closes, or that nothing goes yet and when it will; "Counting…" until it is known,
    /// never a "nothing" nobody counted.
    /// </summary>
    [Fact]
    public void Ticked_TheBudget() => English(() =>
    {
        var now = Defaults with { MaxTotalSizeMB = 0 };
        Assert.Equal("Counting what this deletes…", SettingsResetText.Ticked(now, Defaults, null, null));
        Assert.Equal("When you close Settings, the 1 item used longest ago is deleted (2 KB).", SettingsResetText.Ticked(now, Defaults, new RetentionPreview(1, 2048), null));
        Assert.Equal("When you close Settings, the 1,204 items used longest ago are deleted (3.1 GB).", SettingsResetText.Ticked(now, Defaults, new RetentionPreview(1204, 3174 * MB), null));
        Assert.Equal("Nothing is deleted yet. Once your history is larger than 16 GB, the items used longest ago go.", SettingsResetText.Ticked(now, Defaults, new RetentionPreview(0, 0), null));

        // A default of a later version: the box's own words, which say when.
        Assert.Equal("Applies when you close Settings.", SettingsResetText.Ticked(Defaults, Defaults with { MaxItems = 100 }, new RetentionPreview(0, 0), null));
    });

    /// <summary>Recording less, whichever setting it is, and the temporary pictures: counted, or by their age when none goes yet.</summary>
    [Fact]
    public void Ticked_FormatsAndPictures() => English(() =>
    {
        const string formats = "When you copy something again, the copy you already have loses the formats that the new settings do not record.";
        Assert.Equal(formats, SettingsResetText.Ticked(Defaults with { PreserveAllFormats = true }, Defaults, null, null));
        Assert.Equal(formats, SettingsResetText.Ticked(Defaults with { MaxItemSizeMB = 512 }, Defaults, null, null));

        var pictures = Defaults with { TempImageDays = 60 };
        Assert.Equal("Counting what this deletes…", SettingsResetText.Ticked(pictures, Defaults, null, null));
        Assert.Equal("1 temporary picture is deleted the next time BetterClipboard starts.", SettingsResetText.Ticked(pictures, Defaults, null, 1));
        Assert.Equal("12 temporary pictures are deleted the next time BetterClipboard starts.", SettingsResetText.Ticked(pictures, Defaults, null, 12));
        Assert.Equal("Temporary pictures are deleted after 30 days.", SettingsResetText.Ticked(pictures, Defaults, null, 0));

        // All at once: one sentence each, and a single "Counting…" while either count is missing.
        var all = Defaults with { MaxTotalSizeMB = 0, PreserveAllFormats = true, TempImageDays = 60 };
        Assert.Equal($"Counting what this deletes… {formats}", SettingsResetText.Ticked(all, Defaults, null, null));
        Assert.Equal(
            $"When you close Settings, the 7 items used longest ago are deleted (1 MB). {formats} 2 temporary pictures are deleted the next time BetterClipboard starts.",
            SettingsResetText.Ticked(all, Defaults, new RetentionPreview(7, MB), 2));
    });

    /// <summary>
    /// Whatever the default of today can delete is put in words once the box is ticked: a setting that joins the reset's list of what
    /// waits, without a sentence, would leave the user in front of an empty line. Nothing is said when nothing can be lost.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <param name="value">A value from which its default can delete.</param>
    [Theory]
    [InlineData(nameof(AppSettings.PreserveAllFormats), true)]
    [InlineData(nameof(AppSettings.MaxItemSizeMB), 1024)]
    [InlineData(nameof(AppSettings.MaxTotalSizeMB), 0)]
    [InlineData(nameof(AppSettings.TempImageDays), 365)]
    public void Ticked_LeavesNoLossUnsaid(string setting, object value)
    {
        var now = Defaults with { };
        SettingsMerge.Members.Single(member => member.Name == setting).SetValue(now, value);
        Assert.Single(SettingsReset.Plan(now, "Consolas").Deleting);
        Assert.NotEmpty(SettingsResetText.Ticked(now, SettingsReset.Apply(now, deleteToo: true), new RetentionPreview(0, 0), 0));
        Assert.Empty(SettingsResetText.Ticked(now, SettingsReset.Apply(now, deleteToo: false), new RetentionPreview(0, 0), 0));
    }

    /// <summary>The settings the defaults of today can lose something with are the ones the test above goes through, and no others.</summary>
    [Fact]
    public void Ticked_KnowsEverySettingThatDeletesToday()
    {
        // From the other end of every setting: the defaults, but each number at its largest and at 0, each switch turned over.
        var waiting = new HashSet<string>();
        foreach (var member in SettingsMerge.Members.Where(member => !SettingsReset.Kept.ContainsKey(member.Name)))
        {
            object[] values = member.PropertyType == typeof(bool) ? [!(bool)member.GetValue(Defaults)!]
                : member.PropertyType == typeof(int) ? [0, 1, int.MaxValue]
                : [];
            foreach (object value in values)
            {
                var now = Defaults with { };
                member.SetValue(now, value);
                if (SettingsReset.Plan(now.Normalize(), "Consolas").Deleting.Count > 0)
                {
                    waiting.Add(member.Name);
                }
            }
        }

        Assert.Equal(
            [nameof(AppSettings.MaxItemSizeMB), nameof(AppSettings.MaxTotalSizeMB), nameof(AppSettings.PreserveAllFormats), nameof(AppSettings.TempImageDays)],
            waiting.Order(StringComparer.Ordinal));
    }

    /// <summary>The button counts settings, and says "delete" with the number as soon as items go.</summary>
    [Fact]
    public void Button_SaysDeleteWhenItDoes() => English(() =>
    {
        Assert.Equal("Reset 1 setting", SettingsResetText.Button(1, 0));
        Assert.Equal("Reset 9 settings", SettingsResetText.Button(9, 0));
        Assert.Equal("Reset and delete 1 item", SettingsResetText.Button(9, 1));
        Assert.Equal("Reset and delete 1,204 items", SettingsResetText.Button(9, 1204));
    });

    /// <summary>What the card says afterwards, what the dialog says when it failed, and what stands in place of an empty dialog.</summary>
    [Fact]
    public void Outcomes_InWords() => English(() =>
    {
        Assert.Equal("1 setting was reset. The settings you had are archived in the data folder: a.json", SettingsResetText.Done(1, "a.json"));
        Assert.Equal("9 settings were reset. The settings you had are archived in the data folder: a.json", SettingsResetText.Done(9, "a.json"));
        Assert.Equal("Nothing was reset, because your settings could not be archived: Access is denied.", SettingsResetText.Failed("Access is denied."));
        Assert.Equal("Every setting is at its default already.", SettingsResetText.NothingToReset(unread: false));
        Assert.Equal("Your settings could not be read yet, so there is nothing to reset.", SettingsResetText.NothingToReset(unread: true));
        Assert.Equal("Lines per card: from 12 to 4", SettingsResetText.Spoken(new SettingsResetChange("Lines per card", "12", "4")));
    });

    /// <summary>
    /// In every language the button still says how many items go, the lines name their file and their reason, and the settings that
    /// stay are named by the titles their cards have in that language.
    /// </summary>
    [Fact]
    public void EveryLanguage_KeepsTheNumbersAndNames()
    {
        string previous = UiText.Language;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Language = language.Tag;
                foreach (int count in new[] { 1, 2, 5, 21, 100 })
                {
                    // Hebrew says "one item" and "two items" in words.
                    string number = count > 2 ? count.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    Assert.Contains(number, SettingsResetText.Button(9, count), StringComparison.Ordinal);
                    Assert.Contains(number, SettingsResetText.Button(count, 0), StringComparison.Ordinal);
                    Assert.NotEqual(SettingsResetText.Button(9, count), SettingsResetText.Button(count, 0));
                    Assert.Contains("a.json", SettingsResetText.Done(count, "a.json"), StringComparison.Ordinal);
                }

                Assert.Contains("BC-TEST", SettingsResetText.Failed("BC-TEST"), StringComparison.Ordinal);
                string intro = SettingsResetText.Intro();
                Assert.All(SettingsResetText.Staying(), title => Assert.Contains(UiText.Piece(title), intro, StringComparison.Ordinal));
            }
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>Runs assertions on English words with an English number format.</summary>
    /// <param name="assertions">The assertions.</param>
    private static void English(Action assertions)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            assertions();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
