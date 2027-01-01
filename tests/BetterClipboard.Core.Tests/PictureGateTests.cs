using BetterClipboard.Core.Content;
using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// How many pictures of a paste are made into files at the same time (<see cref="PictureGate"/>, CLAUDE.md §2.94): what they need
/// in memory decides, not their number.
/// </summary>
public sealed class PictureGateTests
{
    /// <summary>The gate under test: room for 100, four pictures at most.</summary>
    private readonly PictureGate gate = new(capacity: 100, most: 4);

    /// <summary>
    /// Two big pictures fit together, a third waits for one of them; an even bigger one goes without another bitmap beside it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task WhatThePicturesNeed_DecidesHowManyGoTogether()
    {
        var first = await Entered(gate.EnterAsync(50));
        var second = await Entered(gate.EnterAsync(50));
        var third = gate.EnterAsync(50);
        Assert.False(third.IsCompleted);
        first.Dispose();
        (await Entered(third)).Dispose();

        var huge = gate.EnterAsync(5000);
        Assert.False(huge.IsCompleted);
        second.Dispose();
        var alone = await Entered(huge);

        // A PNG goes as it is: it takes no room.
        (await Entered(gate.EnterAsync(0))).Dispose();
        var after = gate.EnterAsync(1);
        Assert.False(after.IsCompleted, "A bitmap went beside a picture that fills the room.");
        alone.Dispose();
        (await Entered(after)).Dispose();
    }

    /// <summary>However small, only so many at a time: each still reads the history and writes a file.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task SmallPictures_GoFourAtATime()
    {
        var inside = new List<IDisposable>();
        for (int i = 0; i < 4; i++)
        {
            inside.Add(await Entered(gate.EnterAsync(1)));
        }

        var fifth = gate.EnterAsync(1);
        Assert.False(fifth.IsCompleted);
        inside[2].Dispose();
        await Entered(fifth);
    }

    /// <summary>
    /// First come, first served: a big picture is not overtaken by small ones that would still fit, and everybody who fits after a
    /// departure goes in at once. A room given back twice counts once.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ThePictures_KeepTheirOrder()
    {
        var first = await Entered(gate.EnterAsync(60));
        var big = gate.EnterAsync(80);
        var small = gate.EnterAsync(10);
        var smaller = gate.EnterAsync(10);
        Assert.False(small.IsCompleted, "A small picture overtook the big one before it.");

        first.Dispose();
        first.Dispose();
        await Entered(big);
        await Entered(small);
        await Entered(smaller);
        Assert.False(gate.EnterAsync(1).IsCompleted, "The room given back twice was counted twice.");
    }

    /// <summary>
    /// What a picture needs: four bytes for each of its points when it was copied as a bitmap, nothing worth counting when it was
    /// copied as a PNG, everything when nobody knows.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ABitmap_NeedsMemory_APngDoesNot()
    {
        Assert.Equal(33_177_600, PictureGate.BytesOf(new ClipEntry { ImageWidth = 3840, ImageHeight = 2160, FormatNames = [ClipFormatNames.Dib] }));
        Assert.Equal(0, PictureGate.BytesOf(new ClipEntry { ImageWidth = 3840, ImageHeight = 2160, FormatNames = [ClipFormatNames.Dib, ClipFormatNames.Png] }));
        Assert.Equal(0, PictureGate.BytesOf(new ClipEntry { ImageWidth = 3840, ImageHeight = 2160, FormatNames = [ClipFormatNames.PngMime] }));
        Assert.Equal(long.MaxValue, PictureGate.BytesOf(new ClipEntry { FormatNames = [ClipFormatNames.Dib] }));

        // One of unknown size goes alone and leaves the count right behind it.
        var unknown = await Entered(gate.EnterAsync(long.MaxValue));
        var next = gate.EnterAsync(100);
        Assert.False(next.IsCompleted);
        unknown.Dispose();
        await Entered(next);
    }

    /// <summary>Waits for a picture that has to be let in.</summary>
    /// <param name="entering">Its wait.</param>
    /// <returns>Its room.</returns>
    private static Task<IDisposable> Entered(Task<IDisposable> entering) => entering.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
}
