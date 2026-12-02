using BetterClipboard.Core.Presentation;
using Windows.Services.Store;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests that Core's mirror of Windows' rating dialog statuses (<see cref="StoreDialogStatus"/>, CLAUDE.md §2.75) matches
/// <see cref="StoreRateAndReviewStatus"/>: the app turns one into the other by number
/// (<c>AppController.ShowStoreRatingDialogAsync</c>), so a status that moved would be weighed as another one.
/// </summary>
public sealed class StoreDialogStatusTests
{
    /// <summary>
    /// Every one of Windows' statuses has Core's member of the same name and number, and Core has no other.
    /// </summary>
    [Fact]
    public void CoresStatuses_AreWindowsOwn_ByNameAndNumber()
    {
        var windows = Enum.GetValues<StoreRateAndReviewStatus>();
        Assert.Equal(4, windows.Length);
        foreach (var status in windows)
        {
            Assert.True(Enum.TryParse<StoreDialogStatus>(status.ToString(), out var mirror), $"Core lacks {status}.");
            Assert.Equal((int)status, (int)mirror);
        }

        Assert.Equal(windows.Length, Enum.GetValues<StoreDialogStatus>().Length);
    }
}
