namespace BetterClipboard.Core.WhatsNew;

/// <summary>What happened to a <see cref="PictureRun"/> when time passed or the user pressed ‹ or ›.</summary>
public enum PictureStep
{
    /// <summary>The same picture goes on.</summary>
    None,

    /// <summary>Another picture of the feature shows now (<see cref="PictureRun.Index"/>), or the only one began again.</summary>
    Changed,
}

/// <summary>
/// Where a <see cref="PictureRun"/> is: what the same feature's pictures in another language need to go on from there, so that a change
/// of language changes the words and nothing else (<see cref="PictureRun.GoOn"/>).
/// </summary>
/// <param name="Index">The picture that shows.</param>
/// <param name="Time">How long it has shown, in milliseconds.</param>
/// <param name="IsPaused">Whether the user holds it.</param>
public readonly record struct PictureMoment(int Index, double Time, bool IsPaused);

/// <summary>
/// Which of a feature's pictures shows and how far it is (CLAUDE.md §2.96): the pictures run on by themselves, ‹ and › go by
/// hand, and the pause button holds them. The view asks it at every frame and draws what it says.
/// </summary>
/// <remarks>
/// <b>Two reasons to stand still, kept apart.</b> <see cref="IsPaused"/> is the user's (the pause button) and outlives
/// everything, a scroll away and back included; <see cref="IsRunning"/> is the window's (the story is out of sight, another tile
/// plays). One flag for both would start a picture the user had stopped as soon as it came back into sight.
/// </remarks>
public sealed class PictureRun
{
    private readonly IReadOnlyList<double> lengths;
    private readonly IReadOnlyList<double> stills;

    /// <summary>Creates a run over a feature's scenes, at the first one's still moment, not running.</summary>
    /// <param name="scenes">The scenes; at least one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="scenes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no scene.</exception>
    public PictureRun(IReadOnlyList<PictureScene> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentOutOfRangeException.ThrowIfZero(scenes.Count);
        lengths = [.. scenes.Select(scene => scene.Length)];
        stills = [.. scenes.Select(scene => scene.Still)];
        Time = stills[0];
    }

    /// <summary>How many pictures there are.</summary>
    public int Count => lengths.Count;

    /// <summary>The picture that shows.</summary>
    public int Index { get; private set; }

    /// <summary>How long it has shown, in milliseconds: the moment to draw.</summary>
    public double Time { get; private set; }

    /// <summary>Whether the window lets it run (see the class remarks).</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Whether the user paused it (see the class remarks), or Windows' animations are off, which begins it paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Where it is, for the run that takes over from it (<see cref="GoOn"/>).</summary>
    public PictureMoment Moment => new(Index, Time, IsPaused);

    /// <summary>How much of the picture's time is over, 0 to 1: its bar under the picture.</summary>
    public double Share => lengths[Index] <= 0 ? 1 : Math.Clamp(Time / lengths[Index], 0, 1);

    /// <summary>The pause button: holds the picture at this moment, whatever the window does meanwhile.</summary>
    public void Pause() => IsPaused = true;

    /// <summary>
    /// The pause button once more: the picture goes on from where it was held. One that stood on its still moment (it was paused
    /// before it ever ran) starts from its beginning, or only the end of a clip would be seen.
    /// </summary>
    public void Play()
    {
        IsPaused = false;
        if (Time == stills[Index])
        {
            Time = 0;
        }
    }

    /// <summary>
    /// Lets it run from the beginning of the picture that shows. Nothing when it runs already, so a scroll event for a story
    /// that is still the one in sight does not start its clip over.
    /// </summary>
    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;

        // A paused picture keeps the moment its user stopped it at.
        if (!IsPaused)
        {
            Time = 0;
        }
    }

    /// <summary>Stops it on the picture's still moment, the one that says what it is about; a paused one stays where it is.</summary>
    public void Rest()
    {
        IsRunning = false;
        if (!IsPaused)
        {
            Time = stills[Index];
        }
    }

    /// <summary>
    /// Goes on where another run of the same scenes is: at its picture, at its moment, and held if its user held it. Whether it runs
    /// stays as it is, since that is the window's to say.
    /// </summary>
    /// <remarks>
    /// Without it a change of language would start every picture over, and set one in motion that the user had stopped. A moment these
    /// scenes do not have is moved to the nearest one they do have.
    /// </remarks>
    /// <param name="moment">Where the other one is.</param>
    public void GoOn(PictureMoment moment)
    {
        Index = Math.Clamp(moment.Index, 0, Count - 1);
        IsPaused = moment.IsPaused;

        // One that rests stands on its telling moment, whatever the other one was doing: out of sight nothing goes on.
        Time = IsRunning || IsPaused ? Math.Clamp(moment.Time, 0, lengths[Index]) : stills[Index];
    }

    /// <summary>Lets time pass.</summary>
    /// <param name="milliseconds">How much; a long gap (a window that was minimized) counts as one frame, so nothing jumps.</param>
    /// <returns>Whether another picture shows now.</returns>
    public PictureStep Advance(double milliseconds)
    {
        if (!IsRunning || IsPaused || milliseconds <= 0)
        {
            return PictureStep.None;
        }

        Time += Math.Min(milliseconds, 100);
        if (Time < lengths[Index])
        {
            return PictureStep.None;
        }

        Index = (Index + 1) % Count;
        Time = 0;
        return PictureStep.Changed;
    }

    /// <summary>‹ or ›: the picture before or after, going round at the ends.</summary>
    /// <param name="direction">Negative for the one before, positive for the one after.</param>
    /// <returns><see cref="PictureStep.Changed"/>; <see cref="PictureStep.None"/> when there is only one.</returns>
    public PictureStep Step(int direction) => Count == 1 ? PictureStep.None : Show(((Index + Math.Sign(direction)) % Count + Count) % Count);

    /// <summary>Shows one picture (its bar was clicked), from its beginning while it runs, else at its still moment.</summary>
    /// <param name="index">Which one.</param>
    /// <returns><see cref="PictureStep.Changed"/>, also for the one that shows: it begins again.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such picture.</exception>
    public PictureStep Show(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        Index = index;

        // A picture gone to by hand while paused stands on its telling moment: at its beginning a clip often shows nothing yet.
        Time = IsRunning && !IsPaused ? 0 : stills[index];
        return PictureStep.Changed;
    }
}
