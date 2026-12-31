using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// How the pictures of the What's new window move (CLAUDE.md §2.96): what a box sees of a clip, when a layer, the pointer and
/// a caption show, where the looks, windows and cards of the other scenes stand, and which picture is on.
/// </summary>
public sealed class WhatsNewSceneTests
{
    /// <summary>A surface of 1000 × 600 with a camera that goes from its left end to its right one.</summary>
    private static readonly ClipScene Clip = new()
    {
        Length = 4000,
        Still = 1000,
        Caption = "First",
        Size = [1000, 600],
        Layers = [new SceneLayer("a")],
        Camera = [[0, 0, 0, 500], [1000, 0, 0, 500], [2000, 500, 300, 500]],
        CloseUp = [[0, 700, 0, 300]],
        Captions = [new SceneCaption(1500, "Second")],
    };

    /// <summary>The same surface with a camera that stands at 100, 150 and a pointer that clicks.</summary>
    /// <param name="path">The pointer's way.</param>
    /// <param name="clicks">When it clicks.</param>
    /// <returns>The clip, twelve seconds long, without a close-up of its own.</returns>
    private static ClipScene Clicking(IReadOnlyList<IReadOnlyList<double>> path, params double[] clicks) =>
        Clip with { Length = 12_000, Camera = [[0, 100, 150, 400]], CloseUp = null, Pointer = new ScenePointer(path, clicks) };

    /// <summary>Three looks of one window; the last shows its lower part.</summary>
    private static readonly LooksScene Looks = new()
    {
        Length = (3 * LooksScene.EachLook) + 500,
        Caption = "Three looks",
        Looks = [new SceneLook("a", "One"), new SceneLook("b", "Two", [10, 20]), new SceneLook("c", "Three", null, 400)],
        CloseUpTop = 98,
    };

    /// <summary>Between two keyframes a value goes over smoothly; before the first and after the last it is theirs.</summary>
    [Fact]
    public void At_EasesBetweenKeyframesAndStaysAtTheEnds()
    {
        IReadOnlyList<IReadOnlyList<double>> frames = [[1000, 10, 100], [2000, 20, 300], [3000, 20, 0]];
        Assert.Equal(10, SceneMotion.At(frames, 0, 1));
        Assert.Equal(10, SceneMotion.At(frames, 1000, 1));
        Assert.Equal(15, SceneMotion.At(frames, 1500, 1), 6);
        Assert.Equal(200, SceneMotion.At(frames, 1500, 2), 6);
        Assert.Equal(20, SceneMotion.At(frames, 2500, 1), 6);
        Assert.Equal(0, SceneMotion.At(frames, 9999, 2));

        // Slow at both ends: after a tenth of the time far less than a tenth of the way is done.
        Assert.InRange(SceneMotion.At(frames, 1100, 1), 10.0001, 10.2);
        Assert.Throws<ArgumentOutOfRangeException>(() => SceneMotion.At([], 0, 1));
    }

    /// <summary>Easing begins at nothing, ends at all, never goes back and takes values outside as the nearer end.</summary>
    [Fact]
    public void Ease_RisesFromZeroToOne()
    {
        Assert.Equal(0, SceneMotion.Ease(-3));
        Assert.Equal(1, SceneMotion.Ease(7));
        double before = 0;
        for (double share = 0; share <= 1; share += 0.01)
        {
            double now = SceneMotion.Ease(share);
            Assert.True(now >= before, $"It went back at {share}.");
            before = now;
        }
    }

    /// <summary>
    /// Whatever the box, the camera never shows anything beyond the surface, and a picture is drawn larger than it is only when
    /// the surface is smaller than the box: a blurred or cut picture would be the first thing seen of a new version.
    /// </summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    [Theory]
    [InlineData(800, 440)]
    [InlineData(544, 312)]
    [InlineData(262, 117)]
    [InlineData(272, 210)]
    [InlineData(400, 900)]
    [InlineData(2000, 300)]
    public void Look_StaysOnTheSurface(double boxWidth, double boxHeight)
    {
        for (double time = 0; time <= Clip.Length; time += 50)
        {
            var view = SceneMotion.Look(Clip, time, boxWidth, boxHeight);
            Assert.InRange(view.Left, 0, 1000 - (boxWidth / view.Scale) + 0.001);
            Assert.InRange(view.Top, 0, 600 - (boxHeight / view.Scale) + 0.001);
            Assert.True(view.Scale <= 1.0001 || boxWidth > 1000 || boxHeight > 600, $"{view.Scale} at {boxWidth} × {boxHeight}");
        }
    }

    /// <summary>A small box uses the close-up's camera, a larger one the clip's own, and a box before its first layout nothing.</summary>
    [Fact]
    public void Look_SmallBoxesGetTheCloseUp()
    {
        var tile = SceneMotion.Look(Clip, 0, SceneMotion.SmallBox - 1, 120);
        Assert.Equal(1000 - 329, tile.Left, 3);
        Assert.Equal(0, SceneMotion.Look(Clip, 0, SceneMotion.SmallBox, SceneMotion.LowBox).Left);

        // The tile of a window of middle width: wide enough, but too low for more than a window's first rows.
        Assert.NotEqual(0, SceneMotion.Look(Clip, 0, 400, 117).Left);
        Assert.True(SceneLayout.Looks(Looks, 420, 400, 117).IsSmall);
        Assert.False(SceneLayout.Looks(Looks, 420, 400, 220).IsSmall);
        Assert.Equal(0, SceneMotion.Look(Clip with { CloseUp = null }, 0, 200, 120).Left);
        Assert.Equal(new CameraView(1, 0, 0), SceneMotion.Look(Clip, 0, 0, 0));
    }

    /// <summary>
    /// A click outside of what the keyframes show is in sight all the same, in every box, with room for the arrow and for a part of
    /// what it clicks: from a quarter of a second before it to a quarter after. The camera gets there and back softly, and is where
    /// the clip has it the rest of the time.
    /// </summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    [Theory]
    [InlineData(800, 440)]
    [InlineData(544, 340)]
    [InlineData(268, 117)]
    [InlineData(372, 205)]
    [InlineData(420, 117)]
    public void Look_HasAClickInSight(double boxWidth, double boxHeight)
    {
        // Down and to the right of the camera, and up and to the left of it.
        var clip = Clicking([[0, 860, 470], [6000, 860, 470], [9000, 140, 90]], 4000, 10000) with { Camera = [[0, 100, 200, 400], [6000, 100, 200, 400], [6001, 500, 200, 400]] };
        var bare = clip with { Pointer = null };
        foreach (double click in clip.Pointer!.Clicks)
        {
            for (double time = click - SceneMotion.ActRest; time <= click + SceneMotion.ActRest; time += 10)
            {
                var view = SceneMotion.Look(clip, time, boxWidth, boxHeight);
                var tip = SceneMotion.PointerAt(clip.Pointer, time);
                double size = SceneMotion.PointerSize(view.Scale);
                Assert.InRange((tip.X - view.Left) * view.Scale, (16 * size) - 0.001, boxWidth - (24 * size) + 0.001);
                Assert.InRange((tip.Y - view.Top) * view.Scale, (16 * size) - 0.001, boxHeight - (28 * size) + 0.001);
            }

            double around = SceneMotion.ActRest + SceneMotion.ActWay;
            Assert.Equal(SceneMotion.Look(bare, click - around, boxWidth, boxHeight), SceneMotion.Look(clip, click - around, boxWidth, boxHeight));
            Assert.Equal(SceneMotion.Look(bare, click + around, boxWidth, boxHeight), SceneMotion.Look(clip, click + around, boxWidth, boxHeight));
        }

        // Never closer or further away for it, or the pictures would be decoded for another size than they are drawn in.
        var before = SceneMotion.Look(clip, 0, boxWidth, boxHeight);
        for (double time = 1; time <= clip.Length; time++)
        {
            var view = SceneMotion.Look(clip, time, boxWidth, boxHeight);
            Assert.Equal(SceneMotion.Look(bare, time, boxWidth, boxHeight).Scale, view.Scale);

            // The keyframes themselves jump at 6000. Everywhere else a millisecond is never more than a few pixels.
            Assert.True(time == 6001 || (Math.Abs(view.Left - before.Left) < 3 && Math.Abs(view.Top - before.Top) < 3), $"The picture jumps at {time}.");
            before = view;
        }
    }

    /// <summary>
    /// What the pointer drags stays in sight on its whole way, the pointer and the dragged card, where the pointer stops as well as
    /// between two stops. A pointer that only walks about may leave the picture: its way is not what a clip is about.
    /// </summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    [Theory]
    [InlineData(800, 440)]
    [InlineData(544, 340)]
    [InlineData(268, 117)]
    [InlineData(600, 117)]
    public void Look_HasWhatIsCarriedInSight(double boxWidth, double boxHeight)
    {
        // Taken at 2000, held far below the picture from 4000 to 6000, let go at 9000; then the pointer walks away over the same place.
        var clip = Clicking([[0, 300, 260], [2500, 300, 260], [4000, 420, 500], [6000, 420, 500], [8000, 760, 120], [9500, 760, 120], [11500, 420, 590]], 2000, 9000) with
        {
            Layers = [new SceneLayer("a"), new SceneLayer("card", X: 5, Y: 12, Follows: true, From: 2100, To: 9000) { Size = [180, 40] }],
        };
        var bare = clip with { Pointer = null };
        for (double time = 2000; time <= 9000; time += 10)
        {
            var view = SceneMotion.Look(clip, time, boxWidth, boxHeight);
            var tip = SceneMotion.PointerAt(clip.Pointer!, time);
            double size = SceneMotion.PointerSize(view.Scale);
            Assert.InRange((tip.X - view.Left) * view.Scale, 0, boxWidth - (16 * size));
            Assert.InRange((tip.Y - view.Top) * view.Scale, 0, boxHeight - (16 * size));
        }

        foreach (double stop in new double[] { 2500, 4000, 5000, 6000, 8000, 9000 })
        {
            // All of the card, with a little air around it.
            var view = SceneMotion.Look(clip, stop, boxWidth, boxHeight);
            var tip = SceneMotion.PointerAt(clip.Pointer!, stop);
            Assert.InRange(tip.X + 5 + 180, view.Left + 180, view.Left + (boxWidth / view.Scale) - 7.999);
            Assert.InRange(tip.Y + 12 + 40, view.Top + 40, view.Top + (boxHeight / view.Scale) - 7.999);
        }

        Assert.Equal(SceneMotion.Look(bare, 11500, boxWidth, boxHeight), SceneMotion.Look(clip, 11500, boxWidth, boxHeight));

        // A card wider than the picture: what hangs from the pointer's tip is seen, not its far end alone.
        var wide = clip with { Layers = [clip.Layers[0], clip.Layers[1] with { Size = [900, 300] }] };
        for (double time = 2000; time <= 9000; time += 100)
        {
            var view = SceneMotion.Look(wide, time, boxWidth, boxHeight);
            var tip = SceneMotion.PointerAt(clip.Pointer!, time);
            Assert.InRange((tip.X - view.Left) * view.Scale, 0, boxWidth);
            Assert.InRange((tip.Y - view.Top) * view.Scale, 0, boxHeight);
        }
    }

    /// <summary>The camera goes no further than a click needs, and not at all for one that is in sight: the clip's author placed it.</summary>
    [Fact]
    public void Look_GoesNoFurtherThanAClickNeeds()
    {
        // 30 pixels further right than the room for the arrow allows, and in the middle of the height.
        var near = Clicking([[0, 100 + 400 - 24 + 30, 260]], 2000);
        Assert.Equal(new CameraView(1, 130, 150), SceneMotion.Look(near, 2000, 400, 220));
        Assert.Equal(new CameraView(1, 100, 150), SceneMotion.Look(near, 0, 400, 220));

        var inSight = Clicking([[0, 300, 260]], 500, 700, 3000);
        for (double time = 0; time <= inSight.Length; time += 10)
        {
            Assert.Equal(SceneMotion.Look(inSight with { Pointer = null }, time, 400, 220), SceneMotion.Look(inSight, time, 400, 220));
        }

        // Three pixels less than its room: the camera stays, the picture on whole pixels with it. Four are worth a move.
        for (double time = 0; time <= 4000; time += 10)
        {
            Assert.Equal(new CameraView(1, 100, 150), SceneMotion.Look(Clicking([[0, 100 + 400 - 24 + 3, 260]], 2000), time, 400, 220));
        }

        Assert.Equal(new CameraView(1, 104, 150), SceneMotion.Look(Clicking([[0, 100 + 400 - 24 + 4, 260]], 2000), 2000, 400, 220));

        // At the surface's end there is no more to show: as far as it goes, and the tip is in sight.
        var corner = SceneMotion.Look(Clicking([[0, 995, 595]], 2000), 2000, 400, 220);
        Assert.Equal(new CameraView(1, 600, 380), corner);

        // A box smaller than the arrow with its room still shows the tip.
        var tiny = SceneMotion.Look(Clicking([[0, 860, 470]], 2000), 2000, 60, 34);
        Assert.InRange(860, tiny.Left, tiny.Left + (60 / tiny.Scale));
        Assert.InRange(470, tiny.Top, tiny.Top + (34 / tiny.Scale));
    }

    /// <summary>
    /// Between two clicks soon after one another the camera goes straight from one to the other; with time enough it goes back to where
    /// the clip has it. Two that follow at once, or fall together, never make it jump or fail.
    /// </summary>
    [Fact]
    public void Look_GoesFromClickToClick()
    {
        // The second click lies further down: on the way there the picture must not go back up first.
        var soon = Clicking([[0, 300, 480], [2500, 300, 480], [2600, 300, 560]], 2000, 3500);
        var before = SceneMotion.Look(soon, 2000, 400, 220);
        Assert.Equal(480 + 28 - 220, before.Top, 6);
        for (double time = 2000; time <= 3500; time += 5)
        {
            var view = SceneMotion.Look(soon, time, 400, 220);
            Assert.True(view.Top >= before.Top, $"The camera turns back at {time}.");
            before = view;
        }

        Assert.Equal(560 + 28 - 220, before.Top, 6);

        var later = Clicking([[0, 300, 480]], 2000, 5000);
        Assert.Equal(150, SceneMotion.Look(later, 3500, 400, 220).Top, 6);

        var twice = Clicking([[0, 300, 480]], 2000, 2100, 2100);
        for (double time = 1750; time <= 2350; time++)
        {
            Assert.Equal(480 + 28 - 220, SceneMotion.Look(twice, time, 400, 220).Top, 6);
        }
    }

    /// <summary>The pointer is as large as a real one where the picture nearly is, and in a tile larger than the picture would have it.</summary>
    [Fact]
    public void PointerSize_ShrinksLessThanThePicture()
    {
        Assert.Equal(1, SceneMotion.PointerSize(1));
        Assert.Equal(1, SceneMotion.PointerSize(0.6), 6);
        Assert.Equal(0.5 * 1.7, SceneMotion.PointerSize(0.5), 6);
        Assert.Equal(1.4, SceneMotion.PointerSize(1.4), 6);
        Assert.Equal(1, SceneMotion.PointerSize(0));
        double before = 0;
        for (double scale = 0.05; scale < 2; scale += 0.05)
        {
            Assert.True(SceneMotion.PointerSize(scale) > before - 1e-9, $"It shrinks at {scale}.");
            before = SceneMotion.PointerSize(scale);
        }
    }

    /// <summary>A layer shows from its time to its end, fading where it says so; one with keyframes follows them alone.</summary>
    [Fact]
    public void OpacityAt_FollowsTimesOrKeyframes()
    {
        Assert.Equal(1, SceneMotion.OpacityAt(new SceneLayer("a"), 0));
        var later = new SceneLayer("a", From: 1000, To: 2000);
        Assert.Equal(0, SceneMotion.OpacityAt(later, 999));
        Assert.Equal(1, SceneMotion.OpacityAt(later, 1000));
        Assert.Equal(0, SceneMotion.OpacityAt(later, 2000));
        var fading = new SceneLayer("a", From: 1000, Fade: 200);
        Assert.Equal(0.5, SceneMotion.OpacityAt(fading, 1100), 6);
        Assert.Equal(1, SceneMotion.OpacityAt(fading, 5000));

        // A layer that is there from the beginning does not fade in at the beginning.
        Assert.Equal(1, SceneMotion.OpacityAt(new SceneLayer("a", Fade: 200), 0));
        var keyed = new SceneLayer("a", From: 9000, Opacity: [[0, 1], [100, 1], [200, 0]]);
        Assert.Equal(1, SceneMotion.OpacityAt(keyed, 50));
        Assert.Equal(0, SceneMotion.OpacityAt(keyed, 9500));
    }

    /// <summary>The pointer moves, rings when it clicks, holds its key for a while and goes at its end.</summary>
    [Fact]
    public void PointerAt_ClicksHoldsAndGoes()
    {
        var pointer = new ScenePointer([[0, 0, 0], [1000, 100, 50]], [1200, 1500], "Ctrl", 300, 900, 3000);
        Assert.Equal(new PointerMoment(0, 0, true, false, null), SceneMotion.PointerAt(pointer, 0));
        Assert.True(SceneMotion.PointerAt(pointer, 300).HoldsKey);
        Assert.False(SceneMotion.PointerAt(pointer, 900).HoldsKey);
        Assert.Equal(100, SceneMotion.PointerAt(pointer, 1100).X);
        Assert.Equal(0, SceneMotion.PointerAt(pointer, 1200).Ring);
        Assert.Equal(0.5, SceneMotion.PointerAt(pointer, 1410).Ring!.Value, 6);

        // A second click during the first one's ring begins a ring of its own.
        Assert.Equal(0, SceneMotion.PointerAt(pointer, 1500).Ring);
        Assert.Null(SceneMotion.PointerAt(pointer, 1920).Ring);
        Assert.False(SceneMotion.PointerAt(pointer, 3000).Shows);
        Assert.False(SceneMotion.PointerAt(pointer with { Key = null }, 500).HoldsKey);
    }

    /// <summary>
    /// Over the pictures of a language the pointer goes where that language's button is, and everywhere else and in every other
    /// language where it always went.
    /// </summary>
    [Fact]
    public void PointerIn_GoesToTheLanguagesOwnPlaces()
    {
        var pointer = new ScenePointer(
            [[0, 10, 20], [1000, 380, 838], [2000, 30, 40]],
            [1000],
            PathIn: new Dictionary<string, IReadOnlyList<IReadOnlyList<double>>> { ["ru"] = [[1000, 330, 839]] });
        Assert.Equal((330, 839), Place(pointer.In("ru"), 1000));
        Assert.Equal((10, 20), Place(pointer.In("ru"), 0));
        Assert.Equal((30, 40), Place(pointer.In("ru"), 2000));
        Assert.All(new[] { "en", "es", "zh-Hans", string.Empty }, other => Assert.Equal((380, 838), Place(pointer.In(other), 1000)));

        // Most clips have no place that depends on words, and need nothing for it.
        var plain = pointer with { PathIn = null };
        Assert.Same(plain, plain.In("ru"));

        static (double X, double Y) Place(ScenePointer pointer, double time) =>
            (SceneMotion.PointerAt(pointer, time).X, SceneMotion.PointerAt(pointer, time).Y);
    }

    /// <summary>
    /// The line under a picture: a clip's line of the moment, a look's name where no names stand beside it, else the scene's own.
    /// </summary>
    [Fact]
    public void CaptionAt_NamesWhatIsOnScreen()
    {
        Assert.Equal("First", SceneMotion.CaptionAt(Clip, 1499, false));
        Assert.Equal("Second", SceneMotion.CaptionAt(Clip, 1500, false));
        Assert.Equal("One", SceneMotion.CaptionAt(Looks, 0, false));
        Assert.Equal("Three", SceneMotion.CaptionAt(Looks, Looks.Length, false));
        Assert.Equal("Three looks", SceneMotion.CaptionAt(Looks, 0, true));
        Assert.Equal("Alone", SceneMotion.CaptionAt(new LooksScene { Length = 1, Caption = "Alone", Looks = [new SceneLook("a")] }, 0, false));
        Assert.Equal(string.Empty, SceneMotion.CaptionAt(new SignScene { Length = 1, Glyph = "E8C8" }, 0, false));
    }

    /// <summary>
    /// Names stand beside the pictures only in a wide box with more than one look, and then the two never touch; a tile has none.
    /// </summary>
    [Fact]
    public void LooksPlace_NamesOnlyWhereThereIsRoom()
    {
        var story = SceneLayout.Looks(Looks, 420, 800, 440);
        Assert.True(story.NamesBesidePicture);
        Assert.Equal(1, story.Scale);
        Assert.InRange(SceneLayout.NamesLeft + story.NamesWidth, SceneLayout.NamesLeft, story.Left);
        Assert.InRange(story.Left + 420, 0, 800);

        Assert.False(SceneLayout.Looks(Looks with { Looks = [new SceneLook("a")] }, 420, 800, 440).NamesBesidePicture);
        var big = SceneLayout.Looks(Looks, 420, 544, 312);
        Assert.False(big.NamesBesidePicture);
        Assert.Equal((544 - 420) / 2, big.Left);

        var tile = SceneLayout.Looks(Looks, 420, 262, 117);
        Assert.True(tile.IsSmall);
        Assert.InRange(tile.Scale, 0.6, 1);

        // Narrower than the picture, still no close-up: the whole width shows, smaller.
        var narrow = SceneLayout.Looks(Looks, 420, 380, 300);
        Assert.InRange((420 * narrow.Scale) + (2 * narrow.Left), 379.9, 380.1);
        Assert.Equal(1, SceneLayout.Looks(Looks, 420, 0, 0).Scale);
    }

    /// <summary>
    /// The names get a column in which a long word stays whole, or none: in a window of 1,200 DIPs it was so narrow that Russian's
    /// "содержимым" parted in the middle (2026-12-29). They stay clear of the ‹ button too, which reaches 44 DIPs into the picture.
    /// </summary>
    [Fact]
    public void LooksPlace_NamesHaveRoomForWholeWords()
    {
        Assert.True(SceneLayout.NamesLeft > 44);
        for (double width = 500; width <= 1000; width++)
        {
            var place = SceneLayout.Looks(Looks, 420, width, width * 0.55);
            if (place.NamesBesidePicture)
            {
                Assert.InRange(place.NamesWidth, 150, place.Left - SceneLayout.NamesLeft);
            }
            else
            {
                // Without them the pictures stand in the middle, and the line under the box names the look.
                Assert.Equal((width - 420) / 2, place.Left, 6);
                Assert.True(width < 700, $"No names at {width}.");
            }
        }
    }

    /// <summary>One look gives way to the next without the window ever turning see-through, and only the last one stays.</summary>
    [Fact]
    public void LookOpacityAt_NeverLeavesAHole()
    {
        for (double time = 0; time <= Looks.Length; time += 10)
        {
            double[] shown = [.. Enumerable.Range(0, 3).Select(i => SceneLayout.LookOpacityAt(Looks, i, time))];
            Assert.True(shown.Max() == 1, $"No look is whole at {time}: {string.Join(", ", shown)}");
        }

        Assert.Equal([0, 0, 1], Enumerable.Range(0, 3).Select(i => SceneLayout.LookOpacityAt(Looks, i, Looks.Length)));
        Assert.Equal(0, SceneLayout.LookPointerOpacityAt(Looks, 1, LooksScene.EachLook));
        Assert.Equal(1, SceneLayout.LookPointerOpacityAt(Looks, 1, LooksScene.EachLook + 400));
        Assert.Equal(0, SceneLayout.LookPointerOpacityAt(Looks, 1, 0));
    }

    /// <summary>The look with something to see below rolls there, no further than its picture reaches; a tile stands at its own place.</summary>
    [Fact]
    public void LooksRollAt_StopsAtThePicturesEnd()
    {
        var place = SceneLayout.Looks(Looks, 420, 800, 440);
        Assert.Equal(0, SceneLayout.LooksRollAt(Looks, place, [770, 770, 770], 0));
        Assert.Equal(770 - place.Visible, SceneLayout.LooksRollAt(Looks, place, [770, 770, 770], Looks.Length), 6);
        Assert.Equal(400, SceneLayout.LooksRollAt(Looks, place, [770, 770, 2000], Looks.Length), 6);
        Assert.Equal(0, SceneLayout.LooksRollAt(Looks, place, [100, 100, 100], Looks.Length));
        Assert.Equal(98, SceneLayout.LooksRollAt(Looks, SceneLayout.Looks(Looks, 420, 262, 117), [770, 770, 770], 0));
    }

    /// <summary>
    /// A look with a mouse on it rolls as far as it takes to have the mouse in sight, and no further; where the box shows it anyway, or
    /// the look says to go further down, nothing changes.
    /// </summary>
    [Fact]
    public void LooksRollAt_HasTheMouseInSight()
    {
        double[] heights = [770, 770, 770];
        const double Second = (2 * LooksScene.EachLook) - 1;
        var scene = Looks with { Looks = [new SceneLook("a", "One"), new SceneLook("b", "Two", [200, 318]), new SceneLook("c", "Three")] };

        // 600 wide and 330 high, a window of about 1,150: the panel is cut off at 307, the mouse stands at 318 and needs 28 below it.
        var low = SceneLayout.Looks(scene, 420, 600, 330);
        Assert.InRange(low.Visible, 300, 317);
        Assert.Equal(318 + 28 - low.Visible, SceneLayout.LooksRollAt(scene, low, heights, Second), 6);
        Assert.Equal(0, SceneLayout.LooksRollAt(scene, low, heights, 0));
        Assert.Equal(0, SceneLayout.LooksRollAt(scene, low, heights, scene.Length));

        // In the box the window opens with there is room for all of it.
        Assert.Equal(0, SceneLayout.LooksRollAt(scene, SceneLayout.Looks(scene, 420, 800, 440), heights, Second));

        // Further down than the mouse needs, because the look says so; and never past the picture's end.
        var further = scene with { Looks = [scene.Looks[0], scene.Looks[1] with { Top = 100 }, scene.Looks[2]] };
        Assert.Equal(100, SceneLayout.LooksRollAt(further, low, heights, Second), 6);
        var last = scene with { Looks = [scene.Looks[0], scene.Looks[1] with { Pointer = [200, 768] }, scene.Looks[2]] };
        Assert.Equal(770 - low.Visible, SceneLayout.LooksRollAt(last, low, heights, Second), 6);
    }

    /// <summary>
    /// A small window that is drawn enlarged gives up its enlargement before it rolls: 0.2.15's notification rolled through the large
    /// tile of a wide window, at 1.35 times its size, though it fits in there at its own.
    /// </summary>
    [Fact]
    public void WindowPlace_ShrinksAnEnlargedWindowBeforeItRolls()
    {
        var scene = new WindowScene { Length = 5000, Picture = "a", CloseUp = [0, 0, 300], Largest = 1.35 };
        Assert.Equal(new WindowPlace(180, 20, 1, 0), SceneLayout.Window(scene, 440, 300, 800, 340));

        // Down to four fifths of its own size, as every window; then it rolls, at the size its box asks for.
        Assert.Equal(new WindowPlace(224, 20, 0.8, 0), SceneLayout.Window(scene, 440, 300, 800, 280));
        Assert.True(SceneLayout.Window(scene, 440, 300, 800, 279) is { Scale: 1.35, Roll: > 0 });

        // In a box too narrow for its own size nothing else changes than before.
        Assert.True(SceneLayout.Window(scene, 440, 300, 352, 194) is { Scale: 0.7, Roll: > 0 });
    }

    /// <summary>A window that fits stands in the middle and still; a taller one starts at its top and rolls to its end, not past it.</summary>
    [Fact]
    public void WindowPlace_CentersOrRolls()
    {
        var scene = new WindowScene { Length = 5000, Picture = "a", CloseUp = [0, 0, 300] };
        var fits = SceneLayout.Window(scene, 600, 300, 800, 440);
        Assert.Equal(new WindowPlace(100, 70, 1, 0), fits);
        Assert.Equal(70, SceneLayout.WindowTopAt(fits, 99999));

        // 450 high in a box of 440: a little smaller, whole and in the middle, instead of cut off at its lower edge.
        var close = SceneLayout.Window(scene, 480, 450, 800, 440);
        Assert.Equal(400.0 / 450, close.Scale, 6);
        Assert.Equal(20, close.Top, 6);
        Assert.Equal(0, close.Roll, 6);
        Assert.True(SceneLayout.Window(scene, 480, 501, 800, 440) is { Scale: 1, Roll: > 0 });
        for (double box = 300; box < 500; box += 0.7)
        {
            // Whatever the rounding makes of it: a window made to fit never rolls by the last few pixels.
            Assert.Equal(0, SceneLayout.Window(scene, 480, (box - 40) / 0.93, 800, box).Roll, 6);
        }

        var tall = SceneLayout.Window(scene, 600, 700, 800, 440);
        Assert.Equal(22, tall.Top);
        Assert.Equal(22, SceneLayout.WindowTopAt(tall, 1000));

        // At the end its lower edge has the same air under it as its upper edge had over it.
        Assert.Equal(440 - 22, SceneLayout.WindowTopAt(tall, scene.Length) + 700, 6);
        Assert.Equal(440 * 0.75, SceneLayout.Window(scene, 600, 5000, 800, 440).Roll);

        // Wider than the box: smaller. Small and allowed to grow: larger.
        Assert.Equal((544.0 - 44) / 1000, SceneLayout.Window(scene, 1000, 200, 544, 312).Scale, 6);
        Assert.Equal(1.35, SceneLayout.Window(scene with { Largest = 1.35 }, 420, 260, 800, 440).Scale);
        Assert.Equal(1, SceneLayout.Window(scene, 0, 0, 800, 440).Scale);
    }

    /// <summary>The second picture of a window fades over the first from its time on.</summary>
    [Fact]
    public void ThenOpacityAt_FadesInOnce()
    {
        var scene = new WindowScene { Length = 5000, Picture = "a", Then = "b", ThenFrom = 1700, CloseUp = [0, 0, 300] };
        Assert.Equal(0, SceneLayout.ThenOpacityAt(scene, 1700));
        Assert.Equal(1, SceneLayout.ThenOpacityAt(scene, 2000));
        Assert.Equal(0, SceneLayout.ThenOpacityAt(scene with { Then = null }, 5000));
        Assert.Equal(["a", "b"], scene.PictureNames());
        Assert.Equal(["a"], (scene with { Then = null }).PictureNames());
    }

    /// <summary>The cards of a grid stay inside every box, and all of them have come long before the scene ends.</summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    [Theory]
    [InlineData(800, 440)]
    [InlineData(544, 312)]
    [InlineData(262, 117)]
    [InlineData(360, 198)]
    public void GridPlace_StaysInsideTheBox(double boxWidth, double boxHeight)
    {
        var grid = new GridScene { Length = 5200, Still = 4700, CellSize = [385, 168], Cells = [.. "abcd".Select(c => new SceneCell(c.ToString(), c.ToString(), 0, 0))] };
        var place = SceneLayout.Grid(grid, boxWidth, boxHeight);
        for (int i = 0; i < grid.Cells.Count; i++)
        {
            var (left, top) = SceneLayout.Cell(grid, i);
            Assert.InRange(place.Left + (left * place.Scale), 0, boxWidth);
            Assert.InRange(place.Left + ((left + 385) * place.Scale), 0, boxWidth);
            Assert.InRange(place.Top + (top * place.Scale), 0, boxHeight);
            Assert.InRange(place.Top + ((top + SceneLayout.CellNameHeight + 168) * place.Scale), 0, boxHeight);
            Assert.Equal((1, 0), SceneLayout.CellAt(place, i, grid.Still));
        }

        Assert.Equal(SceneMotion.IsCloseUp(boxWidth, boxHeight) ? 1 : 0.15, SceneLayout.CellAt(place, 3, 0).Opacity);
    }

    /// <summary>A sign fits every box and breathes a little.</summary>
    [Fact]
    public void Sign_FitsAndBreathes()
    {
        Assert.Equal(220, SceneLayout.SignCircle(800, 440));
        Assert.Equal(0, SceneLayout.SignCircle(0, 440));
        for (double time = 0; time < 5000; time += 20)
        {
            Assert.InRange(SceneLayout.SignScaleAt(time), 0.96, 1.04);
        }
    }

    /// <summary>Pictures run one after the other and round, each from its beginning, and rest on the moment that says what they show.</summary>
    [Fact]
    public void Run_GoesRoundAndRestsOnTheStillMoment()
    {
        var run = new PictureRun([Clip, Looks]);
        Assert.Equal((0, 1000.0, false), (run.Index, run.Time, run.IsRunning));
        Assert.Equal(PictureStep.None, run.Advance(50));
        Assert.Equal(1000, run.Time);

        run.Start();
        Assert.Equal(0, run.Time);
        Assert.Equal(PictureStep.None, run.Advance(50));

        // Started again while it runs (another scroll event): it goes on instead of beginning anew.
        run.Start();
        Assert.Equal(50, run.Time);
        Pass(run, Clip.Length - 100);
        Assert.Equal(PictureStep.Changed, run.Advance(60));
        Assert.Equal((1, 0.0), (run.Index, run.Time));
        Pass(run, Looks.Length);
        Assert.Equal(0, run.Index);

        run.Rest();
        Assert.Equal((false, 1000.0), (run.IsRunning, run.Time));
    }

    /// <summary>A long gap (the window was minimized) counts as one frame.</summary>
    [Fact]
    public void Run_DoesNotJumpAfterAGap()
    {
        var run = new PictureRun([Clip]);
        run.Start();
        run.Advance(60_000);
        Assert.Equal(100, run.Time);
        Assert.Equal(PictureStep.None, run.Advance(-5));
        Assert.Equal(0.025, run.Share, 6);
    }

    /// <summary>‹ and › go round at both ends, a bar goes to its picture; with a single picture they do nothing.</summary>
    [Fact]
    public void Run_StepsByHand()
    {
        var run = new PictureRun([Clip, Looks, Clip]);
        Assert.Equal(PictureStep.Changed, run.Step(-1));
        Assert.Equal((2, 1000.0), (run.Index, run.Time));
        Assert.Equal(PictureStep.Changed, run.Step(1));
        Assert.Equal(0, run.Index);
        run.Start();
        run.Step(1);
        Assert.Equal((1, 0.0), (run.Index, run.Time));
        Assert.Equal(PictureStep.Changed, run.Show(1));
        Assert.Equal(PictureStep.None, new PictureRun([Clip]).Step(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.Show(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PictureRun([]));
    }

    /// <summary>
    /// What the user paused stays paused, wherever the page is scrolled to meanwhile, at the very moment they paused it; play goes
    /// on from there. A picture gone to by hand while paused shows its telling moment.
    /// </summary>
    [Fact]
    public void Run_ThePauseIsTheUsers()
    {
        var run = new PictureRun([Clip, Looks]);
        run.Start();
        Pass(run, 700);
        run.Pause();
        Pass(run, 500);
        run.Rest();
        run.Start();
        Assert.Equal((700.0, true), (run.Time, run.IsPaused));
        run.Play();
        run.Advance(10);
        Assert.Equal(710, run.Time);

        run.Pause();
        run.Step(-1);
        run.Step(-1);
        Assert.Equal((0, 1000.0), (run.Index, run.Time));
    }

    /// <summary>
    /// The same pictures in another language go on where these are, as if only their words had changed: at the same picture and moment, and
    /// held when the user held them. One that does not run rests on its telling moment.
    /// </summary>
    [Fact]
    public void Run_GoesOnWhereAnotherOneIs()
    {
        var run = new PictureRun([Clip, Looks]);
        run.Start();
        Pass(run, Clip.Length + 700);
        Assert.Equal(new PictureMoment(1, 700, false), run.Moment);

        var other = new PictureRun([Clip, Looks]);
        other.Start();
        other.GoOn(run.Moment);
        Assert.Equal((run.Moment, true), (other.Moment, other.IsRunning));
        other.Advance(10);
        Assert.Equal(710, other.Time);

        // Made ahead, not in sight yet: at the telling moment of the right picture, which is what gets decoded.
        var ahead = new PictureRun([Clip, Looks]);
        ahead.GoOn(run.Moment);
        Assert.Equal((1, Looks.Still, false), (ahead.Index, ahead.Time, ahead.IsRunning));

        // Held by its user, it stands at that very moment and does not begin to move, in sight or not; and one that was let go goes on.
        run.Pause();
        ahead.GoOn(run.Moment);
        ahead.Start();
        Assert.Equal(PictureStep.None, ahead.Advance(50));
        Assert.Equal((700.0, true), (ahead.Time, ahead.IsPaused));
        run.Play();
        ahead.GoOn(run.Moment);
        ahead.Advance(50);
        Assert.Equal((750.0, false), (ahead.Time, ahead.IsPaused));
    }

    /// <summary>A moment these pictures do not have leads to one they have: content whose scenes differ must not end the window.</summary>
    [Fact]
    public void Run_GoesOnWithinItsOwnPictures()
    {
        var run = new PictureRun([Clip]);
        run.Start();
        run.GoOn(new PictureMoment(4, 1e9, false));
        Assert.Equal((0, Clip.Length), (run.Index, run.Time));
        Assert.Equal(1, run.Share);
        run.GoOn(new PictureMoment(-1, -5, true));
        Assert.Equal((0, 0.0, true), (run.Index, run.Time, run.IsPaused));
    }

    /// <summary>With Windows' animations off a run begins paused, on its telling moment; the play button starts it from its beginning.</summary>
    [Fact]
    public void Run_PausedBeforeItRan_PlaysFromTheBeginning()
    {
        var run = new PictureRun([Clip]);
        run.Pause();
        run.Start();
        Assert.Equal(1000, run.Time);
        run.Play();
        Assert.Equal(0, run.Time);
    }

    /// <summary>
    /// The size a clip's pictures are decoded for is the largest they are drawn at in its whole time: sharp at the closest look, and
    /// no larger than needed.
    /// </summary>
    /// <param name="boxWidth">The box's width: a small one looks closer.</param>
    /// <param name="boxHeight">The box's height.</param>
    [Theory]
    [InlineData(800, 440)]
    [InlineData(536, 310)]
    [InlineData(264, 117)]
    public void LargestScale_IsTheClosestLook(double boxWidth, double boxHeight)
    {
        var clip = Clip with { Camera = [[0, 0, 0, 1000], [1000, 200, 100, 600], [2000, 0, 0, 1000]] };
        double largest = SceneMotion.LargestScale(clip, boxWidth, boxHeight);
        double seen = 0;
        for (double time = 0; time <= clip.Length; time += 20)
        {
            seen = Math.Max(seen, SceneMotion.Look(clip, time, boxWidth, boxHeight).Scale);
        }

        Assert.Equal(seen, largest, 6);
    }

    /// <summary>The arrow goes down, winks there and comes back, round after round without a jump.</summary>
    [Fact]
    public void WinkAt_GoesDownWinksAndComesBack()
    {
        Assert.Equal((-3, 1, 1), SceneMotion.WinkAt(0));
        Assert.Equal((-3, 1, 1), SceneMotion.WinkAt(-50));
        var (down, height, opacity) = SceneMotion.WinkAt(SceneMotion.WinkTime * 0.52);
        Assert.Equal(5, down, 6);
        Assert.Equal(0.12, height, 6);
        Assert.Equal(0.7, opacity, 6);

        var before = SceneMotion.WinkAt(0);
        for (double time = 5; time < SceneMotion.WinkTime * 2.5; time += 5)
        {
            var now = SceneMotion.WinkAt(time);
            Assert.InRange(now.Down, -3, 5);
            Assert.InRange(now.Height, 0.12 - 1e-9, 1);
            Assert.InRange(Math.Abs(now.Down - before.Down), 0, 0.5);
            Assert.InRange(Math.Abs(now.Height - before.Height), 0, 0.12);
            before = now;
        }
    }

    /// <summary>Lets time pass in frames of ten milliseconds.</summary>
    /// <param name="run">The run.</param>
    /// <param name="milliseconds">How long.</param>
    private static void Pass(PictureRun run, double milliseconds)
    {
        for (double passed = 0; passed < milliseconds; passed += 10)
        {
            run.Advance(10);
        }
    }
}
