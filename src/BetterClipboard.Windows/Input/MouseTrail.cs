using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// Follows the mouse for as long as its button is down, to tell exactly where it came up: where the user let dragged cards go (CLAUDE.md §2.95).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the panel's own looks do not do.</b> They come once a frame while its thread has time, and right after a drag has begun it has none. A quick hand's cards were let
/// go long after the last of them, and went in where the hand had only come by: at the beginning of the line instead of between two words (live check of 2026-12-26).
/// </para>
/// <para>
/// <b>Why not a hook.</b> Windows calls a hook at every move of every mouse and waits for it. A look every two milliseconds costs nobody anything, and is as near as the pixel or
/// two a hand makes in that time.
/// </para>
/// <para>Runs on a thread of its own from <see cref="Follow"/> until the button comes up, or until <see cref="Dispose"/>. Asked from any thread.</para>
/// </remarks>
public sealed class MouseTrail : IDisposable
{
    /// <summary>From one look to the next.</summary>
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(2);

    /// <summary>
    /// The longest <see cref="WhereLetGo"/> waits for the look that finds the button up: whoever asks may have seen it a moment earlier. Many steps, for a PC that is busy; the
    /// caller is the panel's thread, so not longer.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(20);

    /// <summary>Whether the button that clicks is down.</summary>
    private readonly Func<bool> isDown;

    /// <summary>Where the mouse is.</summary>
    private readonly Func<ScreenPoint?> cursor;

    /// <summary>Set once the button was found up, or nobody follows any more. Never disposed: whoever still waits on it would fail, and without its handle it holds nothing.</summary>
    private readonly ManualResetEventSlim over = new();

    /// <summary>Whether to stop before the button comes up (any thread).</summary>
    private volatile bool stopped;

    /// <summary>Where the button came up; written before <see cref="over"/> is set, and never after.</summary>
    private ScreenPoint? letGoAt;

    /// <summary>With the mouse handed in, for tests.</summary>
    /// <param name="isDown">Whether the button is down.</param>
    /// <param name="cursor">Where the mouse is.</param>
    internal MouseTrail(Func<bool> isDown, Func<ScreenPoint?> cursor)
    {
        this.isDown = isDown;
        this.cursor = cursor;
        new Thread(Run) { IsBackground = true, Name = "BetterClipboard mouse trail", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>Follows the mouse from now on; its button is down.</summary>
    /// <returns>The trail. Its thread ends by itself with the button; <see cref="Dispose"/> ends it sooner.</returns>
    public static MouseTrail Follow() => new(MouseState.IsPrimaryButtonDown, ScreenPointer.Cursor);

    /// <summary>Where the mouse was when its button came up. For a caller that knows it has: waits a few milliseconds at most for this thread to see it as well.</summary>
    /// <returns>
    /// The place; <see langword="null"/> when nobody knows: the button was up before the first look, the trail was ended before, or it is down still.
    /// </returns>
    public ScreenPoint? WhereLetGo() => over.Wait(Patience) ? letGoAt : null;

    /// <summary>Follows no longer. What was found before stays known.</summary>
    public void Dispose() => stopped = true;

    /// <summary>Looks until the button is up (this object's thread). Nothing may leave it: that would end the process.</summary>
    private void Run()
    {
        try
        {
            ScreenPoint? last = null;
            while (!stopped)
            {
                // The place first, the button after it: found down, it was down while the mouse was there. The other way around the hand may
                // have let go in between and gone on.
                var at = cursor();
                if (!isDown())
                {
                    letGoAt = last;
                    break;
                }

                last = at ?? last;
                PreciseDelay.Wait(Step);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Following the mouse for a card drag failed ({ex.GetType().Name} 0x{ex.HResult:X8}); the last look at it counts.");
        }
        finally
        {
            over.Set();
        }
    }
}
