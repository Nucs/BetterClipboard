using BetterClipboard.Core.Content;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Limits changed in Settings that delete something (CLAUDE.md §2.60): held back until Settings closes, dropped when put
/// back, applied in one change on top of whatever else was saved meanwhile, and announced with what they will really delete.
/// </summary>
public sealed class PendingLimitsTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// A changed number is pending until it is put back, and applying touches the changed limits alone, on top of settings
    /// that changed meanwhile.
    /// </summary>
    [Fact]
    public void ApplyTo_ChangesOnlyWhatIsPending()
    {
        var saved = new AppSettings { MaxItems = 0, RetentionDays = 30, MaxKeptCmdCommands = 500 }.Normalize();
        var pending = PendingLimits.None with { MaxItems = 100, RetentionDays = 30 };
        Assert.False(pending.IsEmpty);

        pending = pending.Against(saved);
        Assert.Equal((100, null), (pending.MaxItems, pending.RetentionDays));

        var meanwhile = saved with { Theme = AppTheme.Dark, RetentionDays = 60 };
        var applied = pending.ApplyTo(meanwhile);
        Assert.Equal(meanwhile with { MaxItems = 100 }, applied);

        Assert.True((pending with { MaxItems = 0 }).Against(saved).IsEmpty);
        Assert.True(PendingLimits.None.IsEmpty);
        Assert.Same(PendingLimits.None, PendingLimits.None);
    }

    /// <summary>
    /// Every limit is carried through each of the three steps: a new one that is forgotten in any of them fails here.
    /// </summary>
    [Fact]
    public void EveryLimit_IsHeldAppliedAndNamed()
    {
        var saved = new AppSettings().Normalize();
        foreach (var member in typeof(PendingLimits).GetProperties().Where(p => p.PropertyType == typeof(int?)))
        {
            int before = (int)typeof(AppSettings).GetProperty(member.Name)!.GetValue(saved)!;
            var pending = new PendingLimits();
            member.SetValue(pending, before + 7);

            Assert.Equal(before + 7, member.GetValue(pending.Against(saved)));
            Assert.Equal(before + 7, typeof(AppSettings).GetProperty(member.Name)!.GetValue(pending.ApplyTo(saved)));
            Assert.EndsWith($" {before} to {before + 7} (0 = unlimited)", pending.Describe(saved), StringComparison.Ordinal);
            member.SetValue(pending, before);
            Assert.True(pending.Against(saved).IsEmpty, member.Name);
        }

        Assert.Equal("nothing", PendingLimits.None.Describe(saved));
    }

    /// <summary>
    /// What Settings announces is what the prune then deletes, for every kind of limit alone and together, with pins, groups
    /// and an entry whose retention clock started over among the items.
    /// </summary>
    [Fact]
    public void PreviewPrune_IsWhatThePruneDeletes()
    {
        var random = new Random(3);
        for (int round = 0; round < 25; round++)
        {
            var store = new ClipStore(Path.Combine(temp.Path, $"{round}.db"));
            store.Initialize();
            var group = store.CreateGroup("BC-TEST", "\uE8EC", TestData.Now);
            for (int i = 0; i < 30; i++)
            {
                var capture = TestData.Text($"BC-TEST {i} {new string('x', random.Next(400))}", TestData.Now.AddHours(-random.Next(240)));
                long id = store.Upsert(capture, ContentClassifier.Classify(capture)!, null, bumpIfExists: true)!.Entry.Id;
                switch (random.Next(8))
                {
                    case 0:
                        store.SetPinned(id, true, TestData.Now);
                        break;
                    case 1:
                        store.AddToGroup(id, group.Id, TestData.Now);
                        break;
                    case 2:
                        store.SetPinned(id, true, TestData.Now);
                        store.SetPinned(id, false, TestData.Now);
                        break;
                }
            }

            var policy = new RetentionPolicy(
                random.Next(2) == 0 ? 0 : random.Next(1, 35),
                random.Next(2) == 0 ? null : TimeSpan.FromDays(random.Next(1, 11)),
                random.Next(2) == 0 ? 0 : random.Next(1, 14_000));
            var before = store.GetRetentionStats();
            var preview = store.PreviewPrune(policy, TestData.Now);
            Assert.Equal(before, store.GetRetentionStats());

            var pruned = store.PruneAndMeasure(policy, TestData.Now);
            var after = store.GetRetentionStats();
            Assert.Equal(preview.Items, pruned.Removed);
            Assert.Equal((preview.Items, preview.Bytes), (before.CountedItems - after.CountedItems, before.CountedBytes - after.CountedBytes));
        }
    }

    /// <summary>The line says how much will go, or only when the change applies while nothing would go.</summary>
    [Fact]
    public void PendingNote_SaysWhatWillGo()
    {
        Assert.Equal("Applies when you close Settings.", HistoryLimitsText.PendingNote(null));
        Assert.Equal("Applies when you close Settings.", HistoryLimitsText.PendingNote(new RetentionPreview(0, 0)));
        Assert.Equal($"Closing Settings deletes 1 item ({ByteSizeText.Format(2048)}).", HistoryLimitsText.PendingNote(new RetentionPreview(1, 2048)));
        Assert.Equal($"Closing Settings deletes 1,300 items ({ByteSizeText.Format(5_000_000)}).", HistoryLimitsText.PendingNote(new RetentionPreview(1300, 5_000_000)));
    }
}
