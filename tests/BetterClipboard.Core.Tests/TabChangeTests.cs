using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the rule that keeps the panel in the tab the user is in (CLAUDE.md §2.72): a change of the selected tab stands
/// when the panel is hidden, made it itself, or the user clicked the tab or selected it through UI Automation; any other is
/// undone.
/// </summary>
public sealed class TabChangeTests
{
    /// <summary>
    /// The cases that matter, one by one, with the cause each reports: the panel's own selections and the user's are kept,
    /// a selection WinUI makes by itself while the panel shows is not.
    /// </summary>
    public static TheoryData<bool, bool, bool, bool, TabChangeCause> Cases => new()
    {
        // The report (2026-11-27): the panel shows All, and the strip selects another tab without a click, a key or a
        // screen reader — WinUI's selection following the keyboard focus, before the focus guard refuses the move.
        { true, false, false, false, TabChangeCause.Unexplained },

        // A click on a tab: the press began on it, and its release selects it (the flag is set only afterwards).
        { true, false, true, false, TabChangeCause.Click },

        // A screen reader's select sets the tab's flag first, and the strip follows it.
        { true, false, false, true, TabChangeCause.Automation },

        // The panel's own selections: a summon's reset, the Left and Right keys, a fallback to All.
        { true, true, false, false, TabChangeCause.Code },
        { true, true, true, true, TabChangeCause.Code },

        // A click that also finds the flag set (a press under way while a script selects): still the user's click.
        { true, false, true, true, TabChangeCause.Click },

        // Hidden: the strip's own selection while it loads, and the resets for the next summon, whatever else is true.
        { false, false, false, false, TabChangeCause.WhileHidden },
        { false, true, false, false, TabChangeCause.WhileHidden },
        { false, false, true, true, TabChangeCause.WhileHidden },
    };

    /// <summary>Each case reports the cause its note says, and is kept unless that cause is unexplained.</summary>
    /// <param name="panelShown">Whether the panel is on screen.</param>
    /// <param name="fromCode">Whether the panel itself is selecting.</param>
    /// <param name="pressedOnThatTab">Whether a press that can select began on that tab.</param>
    /// <param name="flaggedFirst">Whether the tab's flag was set before the strip reported the change.</param>
    /// <param name="expected">The cause.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Classify_FollowsTheRule(bool panelShown, bool fromCode, bool pressedOnThatTab, bool flaggedFirst, TabChangeCause expected)
    {
        var cause = TabChange.Classify(panelShown, fromCode, pressedOnThatTab, flaggedFirst);
        Assert.Equal(expected, cause);
        Assert.Equal(expected != TabChangeCause.Unexplained, TabChange.IsKept(cause));
    }

    /// <summary>
    /// Every combination of the inputs, against the rule written another way: a change is undone exactly when the panel
    /// shows and none of its own selection, a press on the tab or the tab's flag explains it — so nothing the user does
    /// is ever undone, and nothing while the panel is hidden.
    /// </summary>
    [Fact]
    public void Classify_EveryCombination_UndoesOnlyTheUnexplained()
    {
        int checkedCases = 0;
        foreach (bool panelShown in new[] { false, true })
        {
            foreach (bool fromCode in new[] { false, true })
            {
                foreach (bool pressedOnThatTab in new[] { false, true })
                {
                    foreach (bool flaggedFirst in new[] { false, true })
                    {
                        var cause = TabChange.Classify(panelShown, fromCode, pressedOnThatTab, flaggedFirst);
                        bool explained = !panelShown || fromCode || pressedOnThatTab || flaggedFirst;
                        Assert.Equal(explained, TabChange.IsKept(cause));
                        Assert.Equal(!explained, cause == TabChangeCause.Unexplained);
                        checkedCases++;
                    }
                }
            }
        }

        Assert.Equal(16, checkedCases);
    }

    /// <summary>Only the unexplained cause is undone; every other cause keeps the change.</summary>
    [Fact]
    public void IsKept_AllButUnexplained()
    {
        foreach (var cause in Enum.GetValues<TabChangeCause>())
        {
            Assert.Equal(cause != TabChangeCause.Unexplained, TabChange.IsKept(cause));
        }
    }
}
