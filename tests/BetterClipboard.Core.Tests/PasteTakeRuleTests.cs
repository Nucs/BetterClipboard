using BetterClipboard.Core.Content;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// When a paste of several cards may put its next payload on the clipboard (CLAUDE.md §2.94): too early, and the target pastes
/// the next card in place of this one.
/// </summary>
public sealed class PasteTakeRuleTests
{
    /// <summary>The target had the keys 30 ms after they were sent, in every test that does not say otherwise.</summary>
    private static readonly TimeSpan TakenAfter = Milliseconds(30);

    /// <summary>
    /// A browser reads one format after the other: each reading moves the end on, whatever order they are told in, and the
    /// limits for a target that reads nothing no longer matter.
    /// </summary>
    [Fact]
    public void AfterTheTargetsLastReading_AShortRest()
    {
        PayloadRead[] reads = [Read(12), Read(45), Read(20)];

        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads));
        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads, ignoredBefore: true));
        Assert.Equal(Milliseconds(45) + PasteTakeRule.RestAfterTarget, End(reads, anythingUnread: false));
        Assert.True(PasteTakeRule.WasRead(reads, anythingUnread: true));
    }

    /// <summary>
    /// A reader Windows cannot name may be the target or not: the rest is longer, so that a target that reads right after it
    /// still finds its payload.
    /// </summary>
    [Fact]
    public void AfterAReaderWithoutAWindow_ALongerRest()
    {
        Assert.Equal(Milliseconds(12) + PasteTakeRule.RestAfterUnknown, End([Read(12, PayloadReader.Unknown)]));

        // The later end counts, not the later reading.
        Assert.Equal(Milliseconds(12) + PasteTakeRule.RestAfterUnknown, End([Read(12, PayloadReader.Unknown), Read(60)]));
        Assert.Equal(Milliseconds(200) + PasteTakeRule.RestAfterTarget, End([Read(12, PayloadReader.Unknown), Read(200)]));
    }

    /// <summary>
    /// Another program's reading is not the paste. But what it asked for is on the clipboard now, and the target's own reading
    /// of that no longer shows: the target gets the time a program usually needs.
    /// </summary>
    [Fact]
    public void AnotherProgramsReading_LeavesTheTargetItsTime()
    {
        PayloadRead[] reads = [Read(12, PayloadReader.Other)];

        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End(reads));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End(reads, ignoredBefore: true));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([], anythingUnread: false));
        Assert.True(PasteTakeRule.WasRead(reads, anythingUnread: true));

        // The target's reading shows after all: another format of the same payload.
        Assert.Equal(Milliseconds(90) + PasteTakeRule.RestAfterTarget, End([.. reads, Read(90)]));
    }

    /// <summary>
    /// A target that looks at every copy (an office program) has read before the Ctrl+V came: that was not the paste, and it
    /// must not end the wait before the paste has happened.
    /// </summary>
    [Fact]
    public void AReadingBeforeTheKeys_IsNotThePaste()
    {
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(-35)]));
        Assert.Equal(TakenAfter + PasteTakeRule.BlindWait, End([Read(-35, PayloadReader.Unknown)]));
        Assert.Equal(Milliseconds(8) + PasteTakeRule.RestAfterTarget, End([Read(-35), Read(8)]));
    }

    /// <summary>
    /// A target that asks for nothing gets the long limit once: the next payload of the same class waits only shortly. The
    /// time counts from when the target's thread took the keys, so a frozen one is not taken for one that has no use for them.
    /// </summary>
    [Fact]
    public void NothingRead_WaitsForTheLimit()
    {
        Assert.Equal(TakenAfter + PasteTakeRule.Limit, End([]));
        Assert.Equal(TakenAfter + PasteTakeRule.LimitAfterIgnored, End([], ignoredBefore: true));
        Assert.Equal(Milliseconds(900) + PasteTakeRule.Limit, PasteTakeRule.EndOf([], anythingUnread: true, ignoredBefore: false, Milliseconds(900)));
        Assert.False(PasteTakeRule.WasRead([], anythingUnread: true));
        Assert.True(PasteTakeRule.WasRead([], anythingUnread: false));
        Assert.True(PasteTakeRule.LimitAfterIgnored < PasteTakeRule.BlindWait && PasteTakeRule.BlindWait < PasteTakeRule.Limit);
    }

    /// <summary>The rule's answer in these tests.</summary>
    /// <param name="reads">The readings.</param>
    /// <param name="anythingUnread">Whether some of the payload is still only promised.</param>
    /// <param name="ignoredBefore">Whether the target let such content pass before.</param>
    /// <returns>The end, from the Ctrl+V.</returns>
    private static TimeSpan End(IReadOnlyList<PayloadRead> reads, bool anythingUnread = true, bool ignoredBefore = false) =>
        PasteTakeRule.EndOf(reads, anythingUnread, ignoredBefore, TakenAfter);

    /// <summary>A reading.</summary>
    /// <param name="milliseconds">When, from the Ctrl+V.</param>
    /// <param name="reader">Who read.</param>
    /// <returns>The reading.</returns>
    private static PayloadRead Read(double milliseconds, PayloadReader reader = PayloadReader.Target) => new(Milliseconds(milliseconds), reader);

    /// <summary>A duration.</summary>
    /// <param name="milliseconds">Milliseconds.</param>
    /// <returns>The duration.</returns>
    private static TimeSpan Milliseconds(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
