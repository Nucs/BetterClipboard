using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The key that finds a card again after a load (<see cref="CardKey"/>): what a selection of several cards rests on.
/// </summary>
public class CardKeyTests
{
    /// <summary>A stored entry is known by its id, whatever else about it changes (a pin, a use, an edit).</summary>
    [Fact]
    public void StoredEntry_IsKnownByItsId()
    {
        var before = new ChosenCard(new ClipEntry { Id = 7, ContentHash = "BC-TEST-a" });
        var after = new ChosenCard(new ClipEntry { Id = 7, ContentHash = "BC-TEST-b", IsPinned = true });

        Assert.Equal(before.Key, after.Key);
        Assert.NotEqual(before.Key, new ChosenCard(new ClipEntry { Id = 8, ContentHash = "BC-TEST-a" }).Key);
    }

    /// <summary>A card that is not stored keeps its key when the next load deals out another id.</summary>
    [Fact]
    public void LiveCard_IsKnownWithoutItsId()
    {
        var pick = new EverythingPick(@"C:\BC-TEST\a.txt", false, null, null, 1, null);

        Assert.Equal(PickCard(pick, -1).Key, PickCard(pick, -5).Key);
        Assert.NotEqual(PickCard(pick, -1).Key, PickCard(pick with { FullPath = @"C:\BC-TEST\b.txt" }, -1).Key);
    }

    /// <summary>The same command in two shells, and the same prompt sent to two agents, are two cards each.</summary>
    [Fact]
    public void SameContentFromTwoSources_HasTwoKeys()
    {
        Assert.NotEqual(CommandCard(ShellKind.PowerShell).Key, CommandCard(ShellKind.Cmd).Key);
        Assert.NotEqual(PromptCard(PromptAgent.ClaudeCode).Key, PromptCard(PromptAgent.Codex).Key);
    }

    /// <summary>A live card and the entry a paste stores of it are two keys: the entry has an id of its own.</summary>
    [Fact]
    public void KeptCopyOfALiveCard_HasAnotherKey()
    {
        var pick = new EverythingPick(@"C:\BC-TEST\a.txt", false, null, null, 1, null);
        var kept = new ChosenCard(new ClipEntry { Id = 3, ContentHash = pick.FilesHash });

        Assert.True(kept.IsStored);
        Assert.False(PickCard(pick, -1).IsStored);
        Assert.NotEqual(kept.Key, PickCard(pick, -1).Key);
    }

    /// <summary>
    /// What goes as a file, in a paste of several cards and in a drag alike. A live command or prompt only borrows its entry to be
    /// shown: whatever kind that says, the card is a text.
    /// </summary>
    [Fact]
    public void Files_AreWhatHoldsOne()
    {
        var pick = new EverythingPick(@"C:\BC-TEST\a.txt", false, null, null, 1, null);

        Assert.True(PickCard(pick, -1).IsFile);
        Assert.All([ClipKind.Image, ClipKind.Files], kind => Assert.True(new ChosenCard(new ClipEntry { Id = 1, Kind = kind }).IsFile));
        Assert.All(
            Enum.GetValues<ClipKind>().Except([ClipKind.Image, ClipKind.Files]),
            kind => Assert.False(new ChosenCard(new ClipEntry { Id = 1, Kind = kind }).IsFile));
        Assert.False(new ChosenCard(new ClipEntry { Id = -1, Kind = ClipKind.Files }, Command: CommandCard(ShellKind.Cmd).Command).IsFile);
    }

    /// <summary>The card of a file opened in Everything as a load builds it.</summary>
    /// <param name="pick">The file.</param>
    /// <param name="id">The negative id this load gave it.</param>
    /// <returns>The card.</returns>
    private static ChosenCard PickCard(EverythingPick pick, long id) =>
        new(new ClipEntry { Id = id, Kind = ClipKind.Files, ContentHash = pick.FilesHash }, Pick: pick);

    /// <summary>The card of one and the same command, remembered by a shell.</summary>
    /// <param name="shell">The shell.</param>
    /// <returns>The card.</returns>
    private static ChosenCard CommandCard(ShellKind shell)
    {
        var command = new ShellCommand(shell, "BC-TEST dir", 1, null, "BC-TEST");
        return new ChosenCard(new ClipEntry { Id = -1, ContentHash = command.ContentHash }, Command: command);
    }

    /// <summary>The card of one and the same prompt, archived from an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The card.</returns>
    private static ChosenCard PromptCard(PromptAgent agent)
    {
        var prompt = new PromptSummary
        {
            Id = 1,
            Agent = agent,
            TextHash = "BC-TEST-hash",
            Preview = "BC-TEST",
            LastSentUtc = DateTimeOffset.UnixEpoch,
            FirstSentUtc = DateTimeOffset.UnixEpoch,
            Sends = 1,
        };
        return new ChosenCard(new ClipEntry { Id = -1, ContentHash = prompt.TextHash }, Prompt: prompt);
    }
}
