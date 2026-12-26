using System.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The pause between the click where cards were let go and their Ctrl+V (<see cref="FieldKeyboard"/>, CLAUDE.md §2.95): it ends with the keyboard in that very field, and never lasts
/// for ever. On a clock of its own, without a window: the real ones belong to other programs.
/// </summary>
public sealed class FieldKeyboardTests
{
    /// <summary>The field that was clicked.</summary>
    private static readonly ScreenRect Clicked = new(100, 40, 400, 70);

    /// <summary>
    /// Until the field has the keyboard nothing is typed: nobody has it for a moment, then another field of the same window, the one that was typed in before. A part of the place is
    /// enough, since the field that opens in File Explorer's address bar is narrower than the bar.
    /// </summary>
    [Fact]
    public void TheWait_EndsWithTheKeyboardInThatField()
    {
        var search = new ScreenRect(420, 40, 600, 70);
        Queue<ScreenRect?> answers = new([null, search, null, new ScreenRect(110, 44, 380, 66), search]);
        var now = TimeSpan.Zero;
        Assert.True(FieldKeyboard.Wait(Clicked, answers.Dequeue, () => now, pause => now += pause));
        Assert.Single(answers);
        Assert.InRange(now, TimeSpan.FromMilliseconds(3), TimeSpan.FromMilliseconds(60));
    }

    /// <summary>A field that has the keyboard already is not waited for: the user drops one card after the other into it.</summary>
    [Fact]
    public void AFieldThatHasItAlready_IsNotWaitedFor() =>
        Assert.True(FieldKeyboard.Wait(Clicked, () => Clicked, () => TimeSpan.Zero, _ => Assert.Fail("Nothing was to be waited for.")));

    /// <summary>
    /// One that never takes the keyboard, or never says so, ends the wait after a second, with a last question after a long one: a busy program answers late, and rightly then.
    /// </summary>
    [Fact]
    public void AFieldThatNeverTakesIt_EndsTheWait()
    {
        var now = TimeSpan.Zero;
        Assert.False(FieldKeyboard.Wait(Clicked, () => new ScreenRect(0, 200, 400, 400), () => now, pause => now += pause));
        Assert.InRange(now, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.1));

        now = TimeSpan.Zero;
        int asked = 0;
        Assert.True(FieldKeyboard.Wait(
            Clicked,
            () =>
            {
                // Each answer takes nearly a second.
                now += TimeSpan.FromMilliseconds(900);
                return ++asked == 2 ? Clicked : null;
            },
            () => now, pause => now += pause));
    }

    /// <summary>
    /// A plain window that is busy is waited for until it has dealt with the click. Whether the paste did anything to its field is told by the caret, and a click that moved it only after it was
    /// looked at makes a lost paste look like one that has arrived: 1 of 45 cards, and none of 125 since (live check of 2026-12-26).
    /// </summary>
    /// <param name="kind">What the place is.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(DropPlaceKind.TextBox)]
    [InlineData(DropPlaceKind.RichTextBox)]
    public async Task APlainWindow_IsWaitedForUntilItHasTheClick(DropPlaceKind kind)
    {
        using var thread = new MessageWindowThread("BC-TEST busy field", messageOnly: false);
        using var busy = new ManualResetEventSlim();
        long freeAt = 0;
        var working = thread.InvokeAsync(() =>
        {
            busy.Set();
            PreciseDelay.Wait(TimeSpan.FromMilliseconds(150));
            freeAt = Stopwatch.GetTimestamp();
            return true;
        });
        busy.Wait(TestContext.Current.CancellationToken);
        FieldKeyboard.WaitFor(new DropPlace(kind, thread.Handle, thread.Handle, Clicked));
        long goesOn = Stopwatch.GetTimestamp();
        await working;
        Assert.True(goesOn >= freeAt, "The paste went on while the window still had the click before it.");
    }

    /// <summary>
    /// A window that is gone is not waited for, nor a console, which gets no click. Fields that cannot be asked get a fixed pause.
    /// </summary>
    /// <param name="kind">What the place is.</param>
    /// <param name="byPointer">Whether only the pointer's shape told of it.</param>
    /// <param name="pauses">Whether a pause is made.</param>
    [Theory]
    [InlineData(DropPlaceKind.TextBox, false, false)]
    [InlineData(DropPlaceKind.RichTextBox, false, false)]
    [InlineData(DropPlaceKind.Console, false, false)]
    [InlineData(DropPlaceKind.Screen, false, true)]
    [InlineData(DropPlaceKind.TextBox, true, true)]
    public void WhoGetsAPause(DropPlaceKind kind, bool byPointer, bool pauses)
    {
        long began = Stopwatch.GetTimestamp();
        FieldKeyboard.WaitFor(new DropPlace(kind, 1, 1, Clicked) { IsToldByPointer = byPointer });
        var took = Stopwatch.GetElapsedTime(began);
        Assert.True(pauses ? took >= TimeSpan.FromMilliseconds(80) : took < TimeSpan.FromMilliseconds(80), $"It took {took.TotalMilliseconds:0} ms.");
    }
}
