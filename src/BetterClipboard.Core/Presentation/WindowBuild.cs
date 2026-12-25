using System.Diagnostics.CodeAnalysis;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Builds a window the app has one of, so that a request for it that arrives in the middle of its construction never makes a
/// second one: the request waits, and whoever builds the window carries it out. Use one for every window that work queued at
/// high priority can ask for (the shortcut's panel): a WinUI window's constructor runs such work before it returns.
/// </summary>
/// <remarks>
/// <para>
/// <b>What went wrong without it</b> (the owner's report of 2026-12-23: "I just updated and I pressed Win+V and somehow I had
/// TWO panels open"). The panel was filled with <c>flyout ??= new ClipboardFlyout(this)</c>. Three seconds after a start the
/// warm-up builds it, and a Win+V in that moment ran inside the constructor: the field was still empty, so the press built a
/// panel of its own and showed it, and then the warm-up's assignment took its place in the field. The app had lost the panel
/// on screen, so the next Win+V did not close it but opened the other one beside it. Reproduced with that build in 9 of 9
/// starts; five quick presses made six panels.
/// </para>
/// <para>
/// <b>Why a constructor runs other work.</b> Seen in native stacks of the running app: <c>Microsoft.UI.Xaml.Window</c>'s own
/// constructor creates windows, and the panel's <c>AppWindow.IsShownInSwitchers</c> waits for Explorer; in both, Windows hands
/// the thread the messages sent to it, and WinUI's dispatcher runs from such a message what is queued at high priority. Work at
/// normal or low priority and the rest of an awaiting method never ran there (none of 36 each, in the panel's and in
/// Settings' constructor, against 28 and 1 at high priority). So the shortcut, an exit Windows asks for and the panel's keys
/// can arrive inside any window's constructor, and nothing on the caller's side can keep them out; Settings and the
/// error-report window, asked for at normal priority only, never met a second request of their own there.
/// </para>
/// <para>
/// <b>The rule.</b> A request that comes while the window is being built is told so and kept, the newest one only: until the
/// window shows, every press of the shortcut means "open it", so one opening answers them all, where the user was last (the
/// silent restart keeps a press the same way, CLAUDE.md §2.46). Once the window is complete and stored, the builder carries
/// the kept request out in place of its own. Waiting costs nothing: finishing the window under construction is never slower
/// than building another one from the start.
/// </para>
/// <para>
/// UI thread only, like the windows; no locks. <c>CreateOnce</c> (in the Windows project) solves the same problem for objects
/// that are cheap to throw away, by making two and keeping one; a window is not.
/// </para>
/// </remarks>
public sealed class WindowBuild
{
    /// <summary>The newest request that came during the build that runs now; <see langword="null"/> otherwise.</summary>
    private Action? waiting;

    /// <summary>
    /// Whether the window is being built right now, which means the caller itself was reached from inside its constructor. Ask it
    /// wherever an empty field would be read as "there is no such window": the window is about to be there.
    /// </summary>
    public bool IsRunning { get; private set; }

    /// <summary>
    /// Gets the window for a request: the one <paramref name="field"/> holds, or a new one when it holds none.
    /// </summary>
    /// <typeparam name="T">The window's type.</typeparam>
    /// <param name="field">The field that holds the one window; filled here, emptied by its owner when the window closes.</param>
    /// <param name="build">
    /// Constructs the window. It may run other requests of the same thread before it returns; whatever must happen once per
    /// window (its <c>Closed</c> handler) belongs in it, since the caller may not get the window back.
    /// </param>
    /// <param name="request">
    /// Does the caller's work from the start, normally the calling method itself with the same arguments. Kept, if the window is
    /// being built, and run once it is there. <see langword="null"/> for a caller that wants nothing done then (the warm-up); it
    /// does not take the place of a request that waits already.
    /// </param>
    /// <param name="window">The window to go on with, or <see langword="null"/> when this returns <see langword="false"/>.</param>
    /// <returns>
    /// <see langword="true"/> when the caller goes on with the window. <see langword="false"/> when nothing is left for it to do:
    /// the window is being built, and its request waits; or this call built it, and a newer request that came meanwhile has been
    /// carried out in place of the caller's.
    /// </returns>
    /// <remarks>
    /// An exception from <paramref name="build"/> reaches the caller: the field stays empty, the next request tries again, and a
    /// request that waited is dropped, since the window it waited for never came. An exception from the request that waited
    /// reaches the caller too, with the window stored.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="build"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="build"/> returned <see langword="null"/>.</exception>
    public bool TryGet<T>(ref T? field, Func<T> build, Action? request, [NotNullWhen(true)] out T? window)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(build);
        window = field;
        if (window is not null)
        {
            return true;
        }

        if (IsRunning)
        {
            // Reached from inside the constructor. The newest request wins, but a caller without one leaves what waits alone.
            waiting = request ?? waiting;
            return false;
        }

        var built = Construct(ref field, build);
        if (CarryOutWaiting())
        {
            return false;
        }

        window = built;
        return true;
    }

    /// <summary>Runs the constructor with <see cref="IsRunning"/> set, and stores its window.</summary>
    /// <typeparam name="T">The window's type.</typeparam>
    /// <param name="field">The field to fill; untouched when the constructor fails.</param>
    /// <param name="build">Constructs the window.</param>
    /// <returns>The window.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="build"/> returned <see langword="null"/>.</exception>
    private T Construct<T>(ref T? field, Func<T> build)
        where T : class
    {
        bool complete = false;
        IsRunning = true;
        try
        {
            var built = build() ?? throw new InvalidOperationException("The build returned no window.");
            field = built;
            complete = true;
            return built;
        }
        finally
        {
            // Ended first, so the request that waited finds a window, not a build to wait for.
            IsRunning = false;
            if (!complete)
            {
                waiting = null;
            }
        }
    }

    /// <summary>Carries out the request that came during the build, if any: taken first, so it runs once.</summary>
    /// <returns><see langword="true"/> when there was one.</returns>
    private bool CarryOutWaiting()
    {
        if (waiting is not { } newest)
        {
            return false;
        }

        waiting = null;
        newest();
        return true;
    }
}
