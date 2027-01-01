using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Windows.Input;

/// <summary>A field for text that its window draws itself.</summary>
/// <param name="Place">Where it is, in pixels of the screen.</param>
/// <param name="Buttons">
/// What lies on it and takes a click for itself: the cross that empties a search box, the parts of the path in File Explorer's address bar, which cover the
/// field under them until it is typed into. A click on one of those would leave the folder.
/// </param>
internal sealed record DrawnField(ScreenRect Place, IReadOnlyList<ScreenRect> Buttons);

/// <summary>
/// Where the fields for text are in windows that draw them themselves (XAML: File Explorer's address and search boxes, the Settings app):
/// for Windows there is one window with nothing in it, and only UI Automation tells of its fields (CLAUDE.md §2.95).
/// </summary>
/// <remarks>
/// <para>
/// <b>Never waited for.</b> The program answers on its own thread, in 16 to 36 ms when it has nothing else to do (File Explorer on a Windows 11
/// test desktop) and not at all when it hangs. So a question is asked on the thread pool as soon as the cards come over such a window, and until
/// the answer is there the window has no fields: the sign comes a look or two later.
/// </para>
/// <para>
/// <b>Asked again</b> while the cards stay over the window, for its content may move under them; but so rarely that the program spends no more
/// than a tenth of its time on it (<see cref="RestAfter"/>).
/// </para>
/// <para>
/// Only for some of the windows XAML draws into (<c>DropPlaces.DrawsItsFields</c> says which), never for a browser or a terminal: asked once, it turns on accessibility for all
/// its text, which costs it speed until it is closed, and it takes drops anyway.
/// </para>
/// <para>One object belongs to one drag; <see cref="At"/> is for the panel's thread.</para>
/// </remarks>
internal sealed class DrawnFields
{
    /// <summary>The shortest time from one question to the next.</summary>
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(1);

    /// <summary>1 once a question that failed was logged: one line a session.</summary>
    private static int loggedFailure;

    /// <summary>Asks a window for its fields; blocks until it has answered.</summary>
    private readonly Func<nint, IReadOnlyList<DrawnField>> ask;

    /// <summary>The time, on a clock that only goes forward.</summary>
    private readonly Func<TimeSpan> clock;

    /// <summary>What each window answered last.</summary>
    private readonly ConcurrentDictionary<nint, Answer> answers = new();

    /// <summary>The windows that are being asked right now: one question at a time, so a program that hangs costs one thread and no more.</summary>
    private readonly ConcurrentDictionary<nint, bool> asking = new();

    /// <summary>For a drag: asks through UI Automation.</summary>
    public DrawnFields()
        : this(AskThroughAccessibility, () => Stopwatch.GetElapsedTime(0))
    {
    }

    /// <summary>With the questions and the clock handed in, for tests.</summary>
    /// <param name="ask">Asks a window for its fields; runs on the thread pool, and may throw.</param>
    /// <param name="clock">The time.</param>
    internal DrawnFields(Func<nint, IReadOnlyList<DrawnField>> ask, Func<TimeSpan> clock)
    {
        this.ask = ask;
        this.clock = clock;
    }

    /// <summary>The field at a place, by what the window answered last. Returns at once, and sees to it that the window is asked in time.</summary>
    /// <param name="window">The window that draws its fields.</param>
    /// <param name="at">The place, in pixels of the screen.</param>
    /// <returns>
    /// The field; the smaller one when a field lies in another. <see langword="null"/> where there is none, and as long as the window has not
    /// answered.
    /// </returns>
    public DrawnField? At(nint window, ScreenPoint at)
    {
        answers.TryGetValue(window, out var answer);
        if ((answer is null || clock() - answer.At >= RestAfter(answer.Took)) && asking.TryAdd(window, true))
        {
            _ = Task.Run(() => AskAgain(window));
        }

        DrawnField? innermost = null;
        foreach (var field in answer?.Fields ?? [])
        {
            if (field.Place.Contains(at) && (innermost is null || SizeOf(field.Place) < SizeOf(innermost.Place)))
            {
                innermost = field;
            }
        }

        return innermost;

        static long SizeOf(ScreenRect place) => (long)place.Width * place.Height;
    }

    /// <summary>Whether a window has answered at all since the drag began.</summary>
    /// <param name="window">The window that draws its fields.</param>
    /// <returns><see langword="false"/> while <see cref="At"/> cannot know of any field in it.</returns>
    public bool HasAnswered(nint window) => answers.ContainsKey(window);

    /// <summary>Puts together which buttons lie on which field.</summary>
    /// <param name="fields">Where the fields are.</param>
    /// <param name="buttons">Where the window's buttons are.</param>
    /// <returns>The fields. A button that is as large as a field or larger lies around it, not on it.</returns>
    internal static IReadOnlyList<DrawnField> Compose(IReadOnlyList<ScreenRect> fields, IReadOnlyList<ScreenRect> buttons) =>
        [.. fields.Select(field => new DrawnField(field, [.. buttons.Where(button => button.Intersects(field) && button.Intersect(field) != field)]))];

    /// <summary>How long a window is left alone after a question.</summary>
    /// <param name="took">How long that took it.</param>
    /// <returns>A second; more for a window with much in it.</returns>
    internal static TimeSpan RestAfter(TimeSpan took) => took * 10 > AskEvery ? took * 10 : AskEvery;

    /// <summary>Asks a window and keeps its answer (thread pool). Never throws: nobody waits for it.</summary>
    /// <param name="window">The window.</param>
    private void AskAgain(nint window)
    {
        var began = clock();
        IReadOnlyList<DrawnField> fields = [];
        try
        {
            fields = ask(window);
        }
        catch (Exception ex)
        {
            // Everyday for a window that closes at that moment; without its fields it is a window that takes no drop, as before.
            if (Interlocked.Exchange(ref loggedFailure, 1) == 0)
            {
                AppLog.Info($"A window did not tell where its text fields are ({ex.GetType().Name} 0x{ex.HResult:X8}); logged once a session.");
            }
        }

        var now = clock();
        answers[window] = new Answer(fields, now, now - began);

        // After the answer is there: whoever finds the window free again asks only when this answer is old.
        asking.TryRemove(window, out _);
    }

    /// <summary>The fields of a window with the buttons on them. Waits for the window's program (<see cref="FieldAccessibility.PartsOf"/>).</summary>
    /// <param name="window">The window.</param>
    /// <returns>The fields.</returns>
    /// <exception cref="COMException">The window is gone, or did not answer in time.</exception>
    private static IReadOnlyList<DrawnField> AskThroughAccessibility(nint window)
    {
        using var accessibility = new FieldAccessibility();
        var (fields, buttons) = accessibility.PartsOf(window);
        return Compose(fields, buttons);
    }

    /// <summary>What a window answered.</summary>
    /// <param name="Fields">Its fields.</param>
    /// <param name="At">When.</param>
    /// <param name="Took">How long it took.</param>
    private sealed record Answer(IReadOnlyList<DrawnField> Fields, TimeSpan At, TimeSpan Took);
}
