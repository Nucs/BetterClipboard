using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// The pause between the click that puts the caret where cards were let go and the Ctrl+V that pastes them there (CLAUDE.md §2.95): until the field has the caret and the keyboard.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why there is one.</b> In a plain window the click and the keys stand in one queue, and come out in their order. A program that draws its fields hears of the two by different
/// ways: File Explorer's address and search boxes had the keyboard 28 to 45 ms after the click, while their window had answered at once, and without a pause the Ctrl+V comes some 45 ms
/// after that answer: a dead heat, and whoever had the keyboard before gets the keys when it is lost (measured on 2026-12-26).
/// </para>
/// <para>
/// <b>A plain window only has to be done with the click</b>, which takes one that is not busy a fiftieth of a second. The keys would wait for that by themselves, but whether they pasted
/// anything is told by the caret (<see cref="EditBox"/>), and that must stand where the click has put it when it is looked at first.
/// </para>
/// <para>
/// <b>The field is asked</b> where its program was asked before, during the drag. The fields nobody knows more of than the pointer's shape, and those on the screen of another
/// computer, get a fixed pause (<see cref="Blind"/>).
/// </para>
/// </remarks>
public static class FieldKeyboard
{
    /// <summary>
    /// The longest a field is waited for. One that has not taken the keyboard by then gets the paste all the same: it may have it, and its program say otherwise.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    /// <summary>From one question to the next.</summary>
    private static readonly TimeSpan AskAgain = TimeSpan.FromMilliseconds(5);

    /// <summary>What a field gets that cannot be asked: twice the time File Explorer's needed, besides what a paste waits in any case.</summary>
    private static readonly TimeSpan Blind = TimeSpan.FromMilliseconds(80);

    /// <summary>Waits until a place that was just clicked has dealt with it and has the keyboard. Blocks (thread pool), a second or two at most.</summary>
    /// <param name="place">The place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="place"/> is <see langword="null"/>.</exception>
    public static void WaitFor(DropPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (place.IsToldByPointer || place.Kind == DropPlaceKind.Screen)
        {
            PreciseDelay.Wait(Blind);
        }
        else if (place.IsDrawn)
        {
            long began = Stopwatch.GetTimestamp();
            try
            {
                using var accessibility = new FieldAccessibility();

                // Never the window of somebody else that has come to the front: it may be one that must not be asked. The paste itself sees to it that this one gets no keys.
                if (!Wait(
                    place.Area, () => ForegroundHelper.IsForeground(place.Window) ? accessibility.FieldWithKeyboard() : null, () => Stopwatch.GetElapsedTime(began), PreciseDelay.Wait))
                {
                    AppLog.Info("The field cards were let go on had not taken the keyboard a second after the click; they are pasted all the same.");
                }
            }
            catch (COMException ex)
            {
                AppLog.Info($"Nobody could tell whether a field has the keyboard ({ex.GetType().Name} 0x{ex.HResult:X8}); a moment is waited instead.");
                PreciseDelay.Wait(Blind);
            }
        }
        else if (place.Kind.NeedsClick())
        {
            _ = InputThreadWatch.WaitUntilTaken(place.Control);
        }
    }

    /// <summary>Waits until the field at a place has the keyboard.</summary>
    /// <param name="place">The place that was clicked.</param>
    /// <param name="ask">
    /// Tells where the field is that has the keyboard; <see langword="null"/> while none has it. It may be another one of the same window for a moment yet, the one the user typed in
    /// before.
    /// </param>
    /// <param name="elapsed">How long this has waited.</param>
    /// <param name="sleep">Waits a little.</param>
    /// <returns><see langword="false"/> when it has not taken it in time.</returns>
    internal static bool Wait(ScreenRect place, Func<ScreenRect?> ask, Func<TimeSpan> elapsed, Action<TimeSpan> sleep)
    {
        while (true)
        {
            // By any part of it: File Explorer's path lies on a wider bar than the field that opens in its place.
            if (ask() is { } field && field.Intersects(place))
            {
                return true;
            }

            if (elapsed() >= Patience)
            {
                return false;
            }

            sleep(AskAgain);
        }
    }
}
