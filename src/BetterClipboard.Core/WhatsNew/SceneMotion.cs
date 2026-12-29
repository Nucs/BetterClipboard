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
        double seenWidth = boxWidth / scale;
        double seenHeight = boxHeight / scale;
        return new CameraView(
            scale,
            Math.Clamp(left, 0, Math.Max(0, surfaceWidth - seenWidth)),
            Math.Clamp(top, 0, Math.Max(0, surfaceHeight - seenHeight)));
    }

    /// <summary>What a box sees of a clip at a moment, with the close-up's camera in a small box.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="time">The moment.</param>
    /// <param name="boxWidth">The box's width.</param>
    /// <param name="boxHeight">The box's height.</param>
    /// <returns>The view.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clip"/> is <see langword="null"/>.</exception>
    public static CameraView Look(ClipScene clip, double time, double boxWidth, double boxHeight)
    {
        ArgumentNullException.ThrowIfNull(clip);
        var frames = IsCloseUp(boxWidth, boxHeight) && clip.CloseUp is { Count: > 0 } close ? close : clip.Camera;
        return Look(clip.Size[0], clip.Size[1], boxWidth, boxHeight, At(frames, time, 1), At(frames, time, 2), At(frames, time, 3));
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

        // Between two keyframes the width seen goes from one to the other without a detour: the extremes are the keyframes'.
        return frames.Max(frame => Look(clip, frame[0], boxWidth, boxHeight).Scale);
    }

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
}
