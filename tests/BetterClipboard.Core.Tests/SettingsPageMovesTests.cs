using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Which of the scroller's reports move the mark of Settings' side menu (<see cref="SettingsPageMoves"/>, CLAUDE.md §2.93): the
/// user's do, the app's own moves do not, whenever their reports come.
/// </summary>
public sealed class SettingsPageMovesTests
{
    /// <summary>Without a move of the app's, every report is the user's: the wheel, a key, a dragged scroll bar.</summary>
    [Fact]
    public void WithoutAMoveOfTheApps_EveryReportIsTheUsers()
    {
        var moves = new SettingsPageMoves();

        Assert.True(moves.IsByUser(120, isMoving: true));
        Assert.True(moves.IsByUser(480, isMoving: false));
    }

    /// <summary>A click glides the page past other sections: none of them takes the mark, nor does the arrival.</summary>
    [Fact]
    public void AGlide_PassesSectionsWithoutAReportOfTheUsers()
    {
        var moves = new SettingsPageMoves();
        moves.Put(3000, moves: true);

        Assert.False(moves.IsByUser(200, isMoving: true));
        Assert.False(moves.IsByUser(1500, isMoving: true));
        Assert.False(moves.IsByUser(2999.6, isMoving: true));
        Assert.False(moves.IsByUser(3000, isMoving: false));

        // The scroller often says the same once more.
        Assert.False(moves.IsByUser(3000, isMoving: false));
    }

    /// <summary>After the arrival the first step of the wheel is the user's, also while it still moves.</summary>
    [Fact]
    public void AfterTheArrival_TheFirstStepAwayIsTheUsers()
    {
        var moves = new SettingsPageMoves();
        moves.Put(3000, moves: true);
        Assert.False(moves.IsByUser(3000, isMoving: false));

        Assert.True(moves.IsByUser(2940, isMoving: true));
        Assert.True(moves.IsByUser(2880, isMoving: false));
    }

    /// <summary>
    /// The user scrolls back to the very spot a click had put the page: that is a place like any other by then. Without forgetting
    /// it, the mark would stay on what was passed just before.
    /// </summary>
    [Fact]
    public void BackAtTheSpotOfAnEarlierClick_IsTheUsers()
    {
        var moves = new SettingsPageMoves();
        moves.Put(3000, moves: true);
        Assert.False(moves.IsByUser(3000, isMoving: false));
        Assert.True(moves.IsByUser(2500, isMoving: false));

        Assert.True(moves.IsByUser(3000, isMoving: false));
    }

    /// <summary>The wheel ends a glide halfway: where the page comes to rest is where the user stopped it.</summary>
    [Fact]
    public void AGlideStoppedHalfway_IsTheUsersWhereItRests()
    {
        var moves = new SettingsPageMoves();
        moves.Put(3000, moves: true);

        Assert.False(moves.IsByUser(900, isMoving: true));
        Assert.True(moves.IsByUser(1100, isMoving: false));
        Assert.True(moves.IsByUser(1160, isMoving: true));
    }

    /// <summary>
    /// A click on a section the page cannot bring to the top, at its end already: nothing moves, and a report that comes all the
    /// same (a status line changed the page's length) leaves the mark on what was clicked.
    /// </summary>
    [Fact]
    public void AClickThatMovesNothing_KeepsTheMarkUntilTheUserScrolls()
    {
        var moves = new SettingsPageMoves();
        moves.Put(8677, moves: false);

        Assert.False(moves.IsByUser(8677, isMoving: false));
        Assert.True(moves.IsByUser(8620, isMoving: true));
    }

    /// <summary>
    /// The numbers of the test desktop (2026-12-24): the window got too narrow for the full menu at the page's end. The scroller cut
    /// its offset between the two layouts and said so; the mark went from "Built with" to "Works with", and the page 1,300 up.
    /// </summary>
    [Fact]
    public void ANewWidth_HasNoReportOfTheUsers_HoweverOftenThePageIsLaidOut()
    {
        var moves = new SettingsPageMoves();
        Assert.True(moves.IsByUser(8677, isMoving: false));

        Assert.True(moves.BeginNewWidth());
        Assert.False(moves.IsByUser(8500, isMoving: false)); // before the page itself knows of its width
        moves.Put(10488, moves: true);
        Assert.False(moves.BeginNewWidth()); // the second layout: one end for both
        Assert.False(moves.IsByUser(8873, isMoving: false));
        moves.Put(8811, moves: true);
        moves.EndNewWidth();

        // The report of where it was put comes only now.
        Assert.False(moves.IsByUser(8811, isMoving: false));
        Assert.True(moves.IsByUser(8700, isMoving: true));
        Assert.True(moves.BeginNewWidth());
    }

    /// <summary>
    /// What the user did while a new width was laid out, when no report counts: a page that was at its top and is somewhere else once
    /// that is over was scrolled, and the mark has to follow. Where there was a place to keep, the page goes back to it.
    /// </summary>
    /// <param name="offset">Where the page is once the new width is laid out.</param>
    /// <param name="keepsPlace">Whether it had a place to keep.</param>
    /// <param name="missed">Whether the user moved it.</param>
    [Theory]
    [InlineData(10808, false, true)]
    [InlineData(1, false, true)]
    [InlineData(0, false, false)]
    [InlineData(0.67, false, false)]
    [InlineData(10808, true, false)]
    [InlineData(0, true, false)]
    public void AScrollDuringANewWidth_IsNotLost(double offset, bool keepsPlace, bool missed)
    {
        var moves = new SettingsPageMoves();
        Assert.True(moves.BeginNewWidth());
        Assert.False(moves.IsByUser(offset, isMoving: false));
        moves.EndNewWidth();

        Assert.Equal(missed, SettingsPageMoves.MissedTheUsers(offset, keepsPlace));
    }

    /// <summary>
    /// The numbers of the test desktop (2026-12-29): 9 pressed while Settings still opened. The page glided to "App" at 9,367 when
    /// the end of its first layout put it back to where it was: cut short like that, the glide ended at the page's bottom, 10,703.
    /// </summary>
    [Fact]
    public void AGlideUnderWay_IsLeftAloneOrGetsANewGoal()
    {
        var moves = new SettingsPageMoves();
        Assert.False(moves.IsGliding);
        Assert.True(moves.BeginNewWidth());
        moves.Put(9367, moves: true, glides: true);
        moves.EndNewWidth();
        Assert.True(moves.IsGliding);
        Assert.True(moves.IsGlidingTo(9367));
        Assert.True(moves.IsGlidingTo(9366.5));

        // The width changed for real meanwhile: the place is elsewhere now.
        Assert.False(moves.IsGlidingTo(8811));
        Assert.False(moves.IsByUser(4000, isMoving: true));
        Assert.True(moves.IsGliding);

        // There: from now on a new width puts the page at once.
        Assert.False(moves.IsByUser(9367, isMoving: false));
        Assert.False(moves.IsGliding);
        Assert.False(moves.IsGlidingTo(9367));
    }

    /// <summary>Only a glide counts: a page that is put somewhere at once, or that has nothing to move, is not on its way for anybody.</summary>
    [Fact]
    public void WhatDoesNotGlide_IsNotUnderWay()
    {
        var moves = new SettingsPageMoves();
        moves.Put(3000, moves: true);
        Assert.False(moves.IsGliding);
        moves.Put(3000, moves: false, glides: true);
        Assert.False(moves.IsGliding);

        // The wheel ends a glide halfway: from there on the page is the user's.
        moves.Put(5000, moves: true, glides: true);
        Assert.True(moves.IsByUser(3900, isMoving: false));
        Assert.False(moves.IsGliding);
        Assert.False(moves.IsGlidingTo(5000));
    }

    /// <summary>The scroller rounds to the screen's pixels, so an offset a fraction away is the same place.</summary>
    /// <param name="offset">Where the page is.</param>
    /// <param name="same">Whether that is where it was put (at 100).</param>
    [Theory]
    [InlineData(100, true)]
    [InlineData(99.34, true)]
    [InlineData(100.67, true)]
    [InlineData(101, false)]
    [InlineData(98, false)]
    public void AFractionAway_IsTheSamePlace(double offset, bool same) => Assert.Equal(same, SettingsPageMoves.AreSame(offset, 100));
}
