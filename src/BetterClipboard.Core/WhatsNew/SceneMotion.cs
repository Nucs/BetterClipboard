namespace BetterClipboard.Core.WhatsNew;

/// <summary>What a box sees of a surface: how large the surface is drawn and how far it is moved.</summary>
/// <param name="Scale">The surface's size as drawn, a multiple of its own.</param>
/// <param name="Left">How much of the surface lies left of the box, in the surface's pixels.</param>
/// <param name="Top">How much of it lies above the box.</param>
public readonly record struct CameraView(double Scale, double Left, double Top);

/// <summary>Where the pointer is and what it does at one moment.</summary>
/// <param name="X">Its tip on the surface.</param>
/// <param name="Y">Its tip on the surface.</param>
/// <param name="Shows">Whether it is there at all.</param>
/// <param name="HoldsKey">Whether its key is held down.</param>
/// <param name="Ring">How far a click's ring has opened, 0 to 1; <see langword="null"/> while no click shows.</param>
public readonly record struct PointerMoment(double X, double Y, bool Shows, bool HoldsKey, double? Ring);

/// <summary>
/// Turns a <see cref="PictureScene"/> and a moment into places, sizes and opacities (CLAUDE.md §2.96). Pure arithmetic: the
/// app asks at every frame it draws, so nothing here allocates more than the numbers it returns, and every rule can be tested
/// without a window.
/// </summary>
public static class SceneMotion
{
    /// <summary>A box narrower than this is a close-up (<see cref="IsCloseUp"/>).</summary>
    public const double SmallBox = 330;

    /// <summary>
    /// A box lower than this is a close-up, however wide: a tile of a window of middle width, in which a panel would show its title
    /// and its tabs and nothing of what the picture is about. A story's picture of <see cref="SmallBox"/>'s width is higher.
    /// </summary>
    public const double LowBox = 170;

    /// <summary>How long the ring of a click shows, in milliseconds.</summary>
    public const double RingTime = 420;

    /// <summary>How long one wink of the arrow takes, in milliseconds (<see cref="WinkAt"/>).</summary>
    public const double WinkTime = 1500;

    /// <summary>
    /// How long before an act of the pointer (a click, or a stop with something in its hand) the camera has arrived there, and how long
    /// it stays after it, in milliseconds: time to see what is clicked, and that something happened. For an act it has to go out of its
    /// way for (<see cref="Look(ClipScene, double, double, double)"/>).
    /// </summary>
    public const double ActRest = 250;

    /// <summary>How long the camera takes to such an act, and back to where its keyframes have it, in milliseconds.</summary>
    public const double ActWay = 900;

    /// <summary>
    /// How much larger than the picture under it the pointer is drawn at most (<see cref="PointerSize"/>). One as small as its picture
    /// could not be seen in a tile.
    /// </summary>
    private const double LargerPointer = 1.7;

    /// <summary>The room an act gets left of the pointer's tip and above it, in the pointer's own pixels: half of a click's ring.</summary>
    private const double RoomBefore = 16;

    /// <summary>The room it gets right of the tip: the arrow's width, and a little of what it stands on.</summary>
    private const double RoomAfter = 24;

    /// <summary>The room it gets below the tip: the arrow hangs down 25 pixels from there. The mouse on a look gets it too.</summary>
    internal const double RoomBelow = 28;

    /// <summary>The air around what the pointer carries, in the surface's pixels: with its edge on the picture's it would seem cut off.</summary>
    private const double AroundCarried = 8;

    /// <summary>
    /// What an act may lack of its room, in the surface's pixels: for less the camera does not go. Nobody would see the move, only that the
    /// letters are soft while it lasts.
    /// </summary>
    private const double NotWorthAMove = 4;

    /// <summary>
    /// Whether a box is a close-up (a tile): it shows a part of the picture large, since a whole window drawn 200 pixels wide, or
    /// the uppermost strip of one, shows nothing.
    /// </summary>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns><see langword="true"/> for a narrow or low box.</returns>
    public static bool IsCloseUp(double boxWidth, double boxHeight) => boxWidth < SmallBox || boxHeight < LowBox;

    /// <summary>
    /// Eases a share of a way so that it starts and ends slowly, as a hand moves a mouse.
    /// </summary>
    /// <param name="share">How much of the time has passed, 0 to 1; values outside are taken as the nearer end.</param>
    /// <returns>How much of the way is done, 0 to 1.</returns>
    public static double Ease(double share)
    {
        double t = Math.Clamp(share, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - (Math.Pow((-2 * t) + 2, 3) / 2);
    }

    /// <summary>How far something that begins at a moment and takes a while has come.</summary>
    /// <param name="time">Now.</param>
    /// <param name="from">When it begins.</param>
    /// <param name="length">How long it takes; 0 or less means at once.</param>
    /// <returns>0 before it begins, 1 once it is done.</returns>
    public static double Progress(double time, double from, double length) =>
        length <= 0 ? (time >= from ? 1 : 0) : Math.Clamp((time - from) / length, 0, 1);

    /// <summary>
    /// The value of keyframes at a moment, eased between two of them; before the first and after the last it stays theirs.
    /// </summary>
    /// <param name="frames">The keyframes, each <c>[time, value, …]</c>, in the order of their times; at least one.</param>
    /// <param name="time">The moment.</param>
    /// <param name="index">Which value of the frames: 1 is the first after the time.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frames"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no frame, or a frame has no value at <paramref name="index"/>.</exception>
    public static double At(IReadOnlyList<IReadOnlyList<double>> frames, double time, int index)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentOutOfRangeException.ThrowIfZero(frames.Count);
        if (time <= frames[0][0])
        {
            return frames[0][index];
        }

        for (int i = 1; i < frames.Count; i++)
        {
            var next = frames[i];
            if (time <= next[0])
            {
                var before = frames[i - 1];
                double share = Ease(Progress(time, before[0], next[0] - before[0]));
                return before[index] + ((next[index] - before[index]) * share);
            }
        }

        return frames[^1][index];
    }

    /// <summary>
    /// What a box sees when at least <paramref name="width"/> of the surface must be in sight, from a corner on.
    /// </summary>
    /// <remarks>
    /// A picture is never drawn larger than it is as long as the surface has more to show: a box wider than
    /// <paramref name="width"/> sees more of it. The corner moves back where the surface would end inside the box, so no edge
    /// ever shows; only a surface smaller than the box is enlarged to fill it.
    /// </remarks>
    /// <param name="surfaceWidth">The surface's width.</param>
    /// <param name="surfaceHeight">The surface's height.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <param name="left">The left edge of what should be seen.</param>
    /// <param name="top">The top edge of what should be seen.</param>
    /// <param name="width">How much of the surface's width must be in sight.</param>
    /// <returns>The view; a box or surface without a size gives scale 1 at the corner 0, 0.</returns>
    public static CameraView Look(double surfaceWidth, double surfaceHeight, double boxWidth, double boxHeight, double left, double top, double width)
    {
        // Before the first layout pass a box has no size: nothing to compute, and a division by zero to avoid.
        if (surfaceWidth <= 0 || surfaceHeight <= 0 || boxWidth <= 0 || boxHeight <= 0)
        {
            return new CameraView(1, 0, 0);
        }

        double seen = Math.Min(Math.Max(width, boxWidth), surfaceWidth);
        double scale = Math.Max(boxWidth / seen, boxHeight / surfaceHeight);
        return new CameraView(
            scale,
            OnSurface(left, boxWidth / scale, surfaceWidth),
            OnSurface(top, boxHeight / scale, surfaceHeight));
    }

    /// <summary>
    /// What a box sees of a clip at a moment: what the clip's keyframes have there (the close-up's in a small box), and as much further
    /// as it takes to have in sight what the pointer does: where it clicks, and what it carries on its way.
    /// </summary>
    /// <remarks>
    /// <b>The camera looks after the pointer's acts by itself</b>, because no keyframe can: how much of the surface is in sight depends
    /// on the window's width and on the kind of tile, and in some languages the button stands elsewhere
    /// (<see cref="ScenePointer.PathIn"/>). Until 2026-12-30 the large tile of "Several at once" never showed its Paste button, in the
    /// small one of "A menu in Settings" the page changed and nobody could see why, and the card of "Drop it anywhere" was dragged
    /// below the picture's edge for two seconds. The camera only moves up, down or sideways for it, never closer or away, so
    /// <see cref="LargestScale"/> holds. A pointer that only walks about may leave the picture.
    /// </remarks>
    /// <param name="clip">The clip.</param>
    /// <param name="time">The moment.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The view.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clip"/> is <see langword="null"/>.</exception>
    public static CameraView Look(ClipScene clip, double time, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var view = LookByKeyframes(clip, time, boxWidth, boxHeight);
        if (clip.Pointer is not { } pointer || boxWidth <= 0 || boxHeight <= 0)
        {
            return view;
        }

        var (x, y) = DetourAt(clip, pointer, time, boxWidth, boxHeight);

        // On its way the camera may be nearer to the surface's edge than at the act: the edge stops it there too.
        return view with
        {
            Left = OnSurface(view.Left + x, boxWidth / view.Scale, clip.Size[0]),
            Top = OnSurface(view.Top + y, boxHeight / view.Scale, clip.Size[1]),
        };
    }

    /// <summary>
    /// The largest a clip's surface is drawn in a box during its whole time: the size to decode its pictures for, so that they are
    /// sharp at the closest look and no larger than needed.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The largest <see cref="CameraView.Scale"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clip"/> is <see langword="null"/>.</exception>
    public static double LargestScale(ClipScene clip, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var frames = IsCloseUp(boxWidth, boxHeight) && clip.CloseUp is { Count: > 0 } close ? close : clip.Camera;

        // Between two keyframes the width seen goes straight from one to the other: the extremes are the keyframes'.
        return frames.Max(frame => LookByKeyframes(clip, frame[0], boxWidth, boxHeight).Scale);
    }

    /// <summary>
    /// How large the pointer is drawn over a picture: as large as a real one where the picture is nearly drawn at its size, and in a
    /// tile, where the picture is much smaller, still larger than the picture would have it.
    /// </summary>
    /// <param name="scale">The picture's size as drawn, a multiple of its own (<see cref="CameraView.Scale"/>).</param>
    /// <returns>
    /// A multiple of a real pointer's size: 1 over a picture at three fifths of its size and more, less over a smaller one, more only
    /// over a picture that is enlarged itself. 1 for a scale of 0, a box before its first layout.
    /// </returns>
    public static double PointerSize(double scale) => scale <= 0 ? 1 : scale * Math.Clamp(1 / scale, 1, LargerPointer);

    /// <summary>How opaque a layer is at a moment.</summary>
    /// <param name="layer">The layer.</param>
    /// <param name="time">The moment.</param>
    /// <returns>0 (not there) to 1.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layer"/> is <see langword="null"/>.</exception>
    public static double OpacityAt(SceneLayer layer, double time)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (layer.Opacity is { Count: > 0 } frames)
        {
            return Math.Clamp(At(frames, time, 1), 0, 1);
        }

        double shown = layer.From <= 0 ? 1 : Progress(time, layer.From, layer.Fade);
        double gone = layer.To is { } to ? Progress(time, to, layer.Fade) : 0;
        return Math.Min(shown, 1 - gone);
    }

    /// <summary>The pointer at a moment.</summary>
    /// <param name="pointer">The pointer.</param>
    /// <param name="time">The moment.</param>
    /// <returns>Its place, and what it does.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pointer"/> is <see langword="null"/>.</exception>
    public static PointerMoment PointerAt(ScenePointer pointer, double time)
    {
        ArgumentNullException.ThrowIfNull(pointer);
        double? ring = null;
        foreach (double click in pointer.Clicks)
        {
            if (time >= click && time < click + RingTime)
            {
                ring = (time - click) / RingTime;
            }
        }

        return new PointerMoment(
            At(pointer.Path, time, 1),
            At(pointer.Path, time, 2),
            pointer.Until is not { } until || time < until,
            pointer.Key is not null && time >= pointer.KeyFrom && time < pointer.KeyTo,
            ring);
    }

    /// <summary>
    /// The arrow under the tiles that winks (the owner, 2026-12-29: "a winking arrow points or more details down"): it glides
    /// down, closes and opens like an eye, and comes back up.
    /// </summary>
    /// <param name="time">How long it has gone on, in milliseconds; it repeats every <see cref="WinkTime"/>.</param>
    /// <returns>How far below its place it is in DIPs, how high it is drawn (1 is open), and its opacity.</returns>
    public static (double Down, double Height, double Opacity) WinkAt(double time)
    {
        double share = Math.Max(0, time) % WinkTime / WinkTime;

        // Down until 42 %, the wink from there to 62 %, then up again. The way is eased, or the arrow would bounce like a ball.
        double down = share < 0.42 ? share / 0.42 : share < 0.62 ? 1 : 1 - ((share - 0.62) / 0.38);
        double closed = share is > 0.42 and < 0.62 ? 1 - (Math.Abs(share - 0.52) / 0.1) : 0;
        return (-3 + (8 * Ease(down)), 1 - (0.88 * Ease(closed)), 1 - (0.3 * closed));
    }

    /// <summary>
    /// The line under a scene at a moment, in English: a clip's own line for the moment, a look's name where the names do not
    /// stand beside the picture, else the scene's caption.
    /// </summary>
    /// <param name="scene">The scene.</param>
    /// <param name="time">The moment.</param>
    /// <param name="namesBesidePicture">Whether a <see cref="LooksScene"/> already shows its looks' names beside the picture.</param>
    /// <returns>The line; empty for none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static string CaptionAt(PictureScene scene, double time, bool namesBesidePicture)
    {
        ArgumentNullException.ThrowIfNull(scene);
        switch (scene)
        {
            case ClipScene clip:
                string line = clip.Caption;
                foreach (var caption in clip.Captions)
                {
                    if (time >= caption.From)
                    {
                        line = caption.Text;
                    }
                }

                return line;
            case LooksScene looks when !namesBesidePicture && looks.Looks[LookAt(looks, time)].Name is { Length: > 0 } name:
                return name;
            default:
                return scene.Caption;
        }
    }

    /// <summary>Which look of a <see cref="LooksScene"/> shows (or fades in) at a moment.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="time">The moment.</param>
    /// <returns>The look's index; the last one after all had their time.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
    public static int LookAt(LooksScene scene, double time)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Math.Clamp((int)(time / LooksScene.EachLook), 0, scene.Looks.Count - 1);
    }

    /// <summary>What a box sees of a clip where its keyframes alone have the camera.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="time">The moment.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The view.</returns>
    private static CameraView LookByKeyframes(ClipScene clip, double time, double boxWidth, double boxHeight)
    {
        var frames = IsCloseUp(boxWidth, boxHeight) && clip.CloseUp is { Count: > 0 } close ? close : clip.Camera;
        return Look(clip.Size[0], clip.Size[1], boxWidth, boxHeight, At(frames, time, 1), At(frames, time, 2), At(frames, time, 3));
    }

    /// <summary>
    /// How far the camera is out of its way at a moment, for the act of the pointer that was last and the one that comes next. It leaves
    /// and returns as softly as it moves between two keyframes, so the picture never jumps.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="pointer">Its pointer.</param>
    /// <param name="time">The moment.</param>
    /// <param name="boxWidth">The box's width, more than 0.</param>
    /// <param name="boxHeight">The box's height, more than 0.</param>
    /// <returns>The distance to the right and down, in the surface's pixels; 0 while the acts around are in sight anyway.</returns>
    private static (double X, double Y) DetourAt(ClipScene clip, ScenePointer pointer, double time, double boxWidth, double boxHeight)
    {
        var (last, next) = ActsAround(clip, pointer, time);
        double gap = next - last;
        bool carries = double.IsFinite(gap) && Carries(clip, last + (gap / 2));
        if (carries || gap < 2 * (ActRest + ActWay))
        {
            // With something in the pointer's hand the camera goes along with it, in the same time and as softly, however long that takes.
            // Else the two acts are too soon after one another to go back in between: straight from one to the other, or the picture would
            // sway, with a rest at both. Two in less than a second share what time there is, half of it for the way.
            double rest = carries ? 0 : Math.Min(ActRest, gap / 4);
            double way = Ease(Progress(time, last + rest, gap - (2 * rest)));
            var (fromX, fromY) = DetourTo(clip, pointer, last, boxWidth, boxHeight);
            var (toX, toY) = DetourTo(clip, pointer, next, boxWidth, boxHeight);

            // Not as two weighted shares: added up, two equal detours come out different in the last digit from moment to moment, and the
            // picture would never count as standing still.
            return (fromX + ((toX - fromX) * way), fromY + ((toY - fromY) * way));
        }

        // All of an act's detour around it, less and less on the way there and back, nothing once the camera is where its keyframes have it.
        double share = Math.Max(1 - Ease(Progress(time, last + ActRest, ActWay)), Ease(Progress(time, next - ActRest - ActWay, ActWay)));
        if (share <= 0)
        {
            return (0, 0);
        }

        var (x, y) = DetourTo(clip, pointer, time - last < next - time ? last : next, boxWidth, boxHeight);
        return (x * share, y * share);
    }

    /// <summary>
    /// When the pointer last did something that has to be seen, and when it does so next: a click, or a keyframe of its path while it
    /// carries something, where it stops or turns. In between it goes from one to the other as softly as the camera does.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="pointer">Its pointer.</param>
    /// <param name="time">The moment.</param>
    /// <returns>The two moments, the first not after <paramref name="time"/>; an endless distance away where there is none.</returns>
    private static (double Last, double Next) ActsAround(ClipScene clip, ScenePointer pointer, double time)
    {
        double last = double.NegativeInfinity;
        double next = double.PositiveInfinity;

        // By index: this runs for every frame drawn, and an enumerator of a list seen through its interface is garbage each time.
        for (int i = 0; i < pointer.Clicks.Count; i++)
        {
            Take(pointer.Clicks[i]);
        }

        for (int i = 0; i < pointer.Path.Count; i++)
        {
            if (Carries(clip, pointer.Path[i][0]))
            {
                Take(pointer.Path[i][0]);
            }
        }

        return (last, next);

        void Take(double act)
        {
            if (act <= time)
            {
                last = Math.Max(last, act);
            }
            else
            {
                next = Math.Min(next, act);
            }
        }
    }

    /// <summary>Whether the pointer carries something at a moment: a layer that follows it shows.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="time">The moment.</param>
    /// <returns><see langword="true"/> while something is in its hand.</returns>
    private static bool Carries(ClipScene clip, double time)
    {
        for (int i = 0; i < clip.Layers.Count; i++)
        {
            if (clip.Layers[i].Follows && OpacityAt(clip.Layers[i], time) > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// How far the camera has to go from where its keyframes have it to see an act: the pointer with room around it, and all of what it
    /// carries, as far as the box has room for that too.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="pointer">Its pointer.</param>
    /// <param name="act">When the pointer acts.</param>
    /// <param name="boxWidth">The box's width, more than 0.</param>
    /// <param name="boxHeight">The box's height, more than 0.</param>
    /// <returns>The distance to the right and down, in the surface's pixels: no more than it takes, and 0 for an act in sight.</returns>
    private static (double X, double Y) DetourTo(ClipScene clip, ScenePointer pointer, double act, double boxWidth, double boxHeight)
    {
        var view = LookByKeyframes(clip, act, boxWidth, boxHeight);

        // The pointer keeps its size on the screen better than the picture does, so in a tile it covers more of the surface.
        double size = PointerSize(view.Scale) / view.Scale;
        double toLeft = RoomBefore * size;
        double above = RoomBefore * size;
        double toRight = RoomAfter * size;
        double below = RoomBelow * size;
        for (int i = 0; i < clip.Layers.Count; i++)
        {
            var layer = clip.Layers[i];

            // A moment before the act: what is let go there is gone by then, and the camera would turn away from it too early.
            if (layer is { Follows: true, Size: [var width, var height] } && OpacityAt(layer, act - 1) > 0)
            {
                // A dragged card hangs from the pointer by its corner, much larger than the arrow.
                toLeft = Math.Max(toLeft, AroundCarried - layer.X);
                above = Math.Max(above, AroundCarried - layer.Y);
                toRight = Math.Max(toRight, layer.X + width + AroundCarried);
                below = Math.Max(below, layer.Y + height + AroundCarried);
            }
        }

        double left = InSight(view.Left, At(pointer.Path, act, 1), boxWidth / view.Scale, toLeft, toRight, clip.Size[0]);
        double top = InSight(view.Top, At(pointer.Path, act, 2), boxHeight / view.Scale, above, below, clip.Size[1]);
        return (left - view.Left, top - view.Top);
    }

    /// <summary>Where a view must begin, along one side, to have a place in sight with room before and after it.</summary>
    /// <param name="start">Where it begins now.</param>
    /// <param name="place">The place.</param>
    /// <param name="seen">How much of the surface is in sight.</param>
    /// <param name="before">The room before the place.</param>
    /// <param name="after">The room after it.</param>
    /// <param name="surface">The surface's whole length along this side.</param>
    /// <returns>
    /// <paramref name="start"/> where that will do, or nearly so (<see cref="NotWorthAMove"/>); else the nearest beginning that does, as far
    /// as the surface goes.
    /// </returns>
    private static double InSight(double start, double place, double seen, double before, double after, double surface)
    {
        // The room before the place last: a view too short for both still begins before the pointer's tip, and never after it.
        double moved = Math.Min(Math.Max(start, place + after - seen), place - before);
        return Math.Abs(moved - start) < NotWorthAMove ? start : OnSurface(moved, seen, surface);
    }

    /// <summary>Moves the beginning of a view back where the surface would begin or end inside it, so that no edge ever shows.</summary>
    /// <param name="start">Where the view begins.</param>
    /// <param name="seen">How much of the surface is in sight.</param>
    /// <param name="surface">The surface's whole length along this side.</param>
    /// <returns>The nearest beginning on the surface; 0 for a surface shorter than the view.</returns>
    private static double OnSurface(double start, double seen, double surface) => Math.Clamp(start, 0, Math.Max(0, surface - seen));
}
