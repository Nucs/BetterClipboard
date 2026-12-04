using System.Globalization;
using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.Presentation;

/// <summary>The panel's two hover peeks (Settings › Panel › Peek on hover, CLAUDE.md §2.77).</summary>
public enum HoverPeekKind
{
    /// <summary>The picture of an image card, shown big in the middle of the screen (ClipboardFlyout.ImagePreview.cs).</summary>
    Picture,

    /// <summary>The whole text of a card that shows less than its text, in the middle of the panel (ClipboardFlyout.TextPreview.cs).</summary>
    Text,
}

/// <summary>What the panel does about a hover peek once the mouse has rested on a card for the hover delay (<see cref="HoverPeek"/>).</summary>
public enum HoverPeekStep
{
    /// <summary>
    /// Nothing: this kind of peek is switched off in Settings (since the countdown started, too), or the wait for Shift
    /// lasted <see cref="HoverPeek.ShiftWait"/> without Shift going down.
    /// </summary>
    None,

    /// <summary>Open the peek now (the panel still checks that the mouse rests on the same card before it does).</summary>
    Open,

    /// <summary>
    /// Wait for Shift: Settings asks for it and it is not held. The peek opens once Shift goes down while the mouse still
    /// rests on the card, at most <see cref="HoverPeek.ShiftWait"/> later.
    /// </summary>
    WaitForShift,
}

/// <summary>
/// The rules of Settings › Panel › Peek on hover (CLAUDE.md §2.77): which hover peeks open by themselves, how long the
/// mouse must rest first, and whether Shift must be held for one to open. The owner's request of 2026-12-04, "add ability to
/// disable auto-preview, have for images, for text", and of the extras offered, the hover delay and the Shift key, "(The
/// shift part, off by default)".
/// </summary>
/// <remarks>
/// <para>
/// <b>The rest.</b> A peek's countdown starts when the mouse enters a card's picture or its text and starts again at every
/// real move (ClipboardFlyout.ImagePreview.cs, .TextPreview.cs); it ends once the mouse stayed still for the delay. That is
/// the rest, with or without Shift: the delay is also what keeps a mouse swept across the list with Shift held from opening a
/// peek on every card it crosses.
/// </para>
/// <para>
/// <b>Shift.</b> With <i>Only when Shift is held</i> on, a peek opens at the end of the rest when Shift is down, or as soon as
/// it goes down while the mouse still rests there (the panel polls the keyboard's state every <see cref="ShiftPollInterval"/>:
/// while the panel leaves the keyboard with the app it never sees Shift, and a pinned panel waiting behind the app sees no
/// keys at all). Releasing Shift does not close the peek: the mouse moving does, as always. A peek that closed with Shift
/// still held would also make the wheel scroll a text peek sideways (Shift+wheel), and the wheel is how it is read.
/// </para>
/// <para>Pure, so the rules are unit-tested; the panel keeps the timers.</para>
/// </remarks>
public static class HoverPeek
{
    /// <summary>
    /// How long the mouse rests before a peek opens until the user picks another delay: 450 ms, what both peeks waited from
    /// their start (2026-10-02 and 2026-11-13) until the delay became a setting.
    /// </summary>
    public const int DefaultDelayMs = 450;

    /// <summary>
    /// The shortest delay Settings offers: 100 ms. Shorter, a peek would open while the hand is still slowing down over a
    /// card it is passing.
    /// </summary>
    public const int MinDelayMs = 100;

    /// <summary>The longest delay Settings offers: 2 s. Longer is no hover any more; the eye and F3 open the viewers at once.</summary>
    public const int MaxDelayMs = 2000;

    /// <summary>The slider's step: 50 ms. A stored delay is kept on a step (<see cref="NormalizeDelay"/>).</summary>
    public const int DelayStepMs = 50;

    /// <summary>
    /// How long a rest waits for Shift before it gives up: 30 s. Long enough for a hand that goes to the keyboard after the
    /// rest; a resting mouse left for longer is no wish to peek, and the keyboard's state is no longer polled for it.
    /// </summary>
    public static readonly TimeSpan ShiftWait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How often a rest that waits for Shift looks at the keyboard: every 50 ms, quicker than a tap of Shift (about 80 ms
    /// and more), so a tap opens the peek. Only while a rest waits, at most <see cref="ShiftWait"/>.
    /// </summary>
    public static readonly TimeSpan ShiftPollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// A delay as Settings keeps it: within <see cref="MinDelayMs"/>..<see cref="MaxDelayMs"/>, on a
    /// <see cref="DelayStepMs"/> step (the nearest, a tie going to the longer one), so the slider shows what applies.
    /// </summary>
    /// <param name="delayMs">A delay in milliseconds, from the settings file (it may have been edited by hand) or the slider.</param>
    /// <returns>The delay to keep.</returns>
    public static int NormalizeDelay(int delayMs)
    {
        // Clamped first, so the arithmetic below never overflows (int.MinValue, int.MaxValue from a hand-edited file).
        int clamped = Math.Clamp(delayMs, MinDelayMs, MaxDelayMs);
        int steps = (int)Math.Round((clamped - MinDelayMs) / (double)DelayStepMs, MidpointRounding.AwayFromZero);
        return Math.Min(MaxDelayMs, MinDelayMs + (steps * DelayStepMs));
    }

    /// <summary>
    /// Decides whether a pointer event over a card starts a new rest (the countdown again, and the end of a wait for Shift),
    /// or belongs to the rest already under way.
    /// </summary>
    /// <param name="pending">Whether this peek's countdown runs, or its rest waits for Shift.</param>
    /// <param name="replayed">Whether WinUI marked the event as one of its replays (generated, not a move of the mouse).</param>
    /// <param name="cursorStill">Whether the cursor is exactly where it was when the rest under way started.</param>
    /// <returns>
    /// <see langword="true"/> when nothing is under way, or the event is a real move: the countdown starts (again).
    /// <see langword="false"/> when the event is no move: the rest goes on, and a wait for Shift keeps waiting.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Neither a replay nor an event at the rest's own spot is a move (CLAUDE.md §4: a pointer event is no proof that the
    /// mouse moved; the cursor's position is). Found in the live check of 2026-12-04 (CLAUDE.md §2.77): about a second into a
    /// rest, with the mouse lying still, WinUI sent the picture a pointer move that was not marked as a replay. It restarted the
    /// countdown, which ended the wait for Shift, so a Shift pressed in the next 450 ms opened nothing; and the text peek opened
    /// 266 ms late.
    /// </para>
    /// <para>A replay may still start a countdown when none is under way: the panel's other gates decide that.</para>
    /// </remarks>
    public static bool StartsNewRest(bool pending, bool replayed, bool cursorStill) => !pending || !(replayed || cursorStill);

    /// <summary>Decides what the end of a rest does: open the peek, wait for Shift, or nothing.</summary>
    /// <param name="peekOn">Whether this kind of peek is on in Settings (Pictures, or Long texts).</param>
    /// <param name="onlyWithShift">Whether Settings' <i>Only when Shift is held</i> is on.</param>
    /// <param name="shiftDown">Whether Shift is down at the end of the rest (either Shift key).</param>
    /// <returns>
    /// <see cref="HoverPeekStep.None"/> for a peek switched off; <see cref="HoverPeekStep.Open"/> when Shift is not asked for,
    /// or is down; <see cref="HoverPeekStep.WaitForShift"/> otherwise.
    /// </returns>
    public static HoverPeekStep AfterRest(bool peekOn, bool onlyWithShift, bool shiftDown) =>
        !peekOn ? HoverPeekStep.None
        : !onlyWithShift || shiftDown ? HoverPeekStep.Open
        : HoverPeekStep.WaitForShift;

    /// <summary>Decides what a rest that waits for Shift does at one look at the keyboard.</summary>
    /// <param name="shiftDown">Whether Shift is down now.</param>
    /// <param name="waited">How long the rest has waited for Shift so far (negative is read as none).</param>
    /// <returns>
    /// <see cref="HoverPeekStep.Open"/> when Shift is down; <see cref="HoverPeekStep.None"/> once <see cref="ShiftWait"/> has
    /// passed without it; <see cref="HoverPeekStep.WaitForShift"/> otherwise.
    /// </returns>
    public static HoverPeekStep WhileWaitingForShift(bool shiftDown, TimeSpan waited) =>
        shiftDown ? HoverPeekStep.Open
        : waited >= ShiftWait ? HoverPeekStep.None
        : HoverPeekStep.WaitForShift;

    /// <summary>
    /// The delay in words for Settings, under its slider and as the slider's help text for screen readers: "After 0.45 s", in
    /// the interface language, with the number in the user's own format (a comma in "0,45" where Windows' region writes one).
    /// </summary>
    /// <param name="delayMs">The delay in milliseconds (normalized first, as Settings keeps it).</param>
    /// <returns>The words.</returns>
    public static string DescribeDelay(int delayMs)
    {
        double seconds = NormalizeDelay(delayMs) / 1000.0;
        return UiText.Format($"After {seconds:0.##} s");
    }

    /// <summary>
    /// The settings for the log, in English (logs stay English, CLAUDE.md §2.37): "pictures on, long texts off, after 450 ms,
    /// only with Shift held".
    /// </summary>
    /// <param name="pictures">Whether the picture peek is on.</param>
    /// <param name="texts">Whether the text peek is on.</param>
    /// <param name="delayMs">The delay in milliseconds (normalized first).</param>
    /// <param name="onlyWithShift">Whether Shift must be held.</param>
    /// <returns>The description, without a final period.</returns>
    public static string DescribeForLog(bool pictures, bool texts, int delayMs, bool onlyWithShift) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"pictures {(pictures ? "on" : "off")}, long texts {(texts ? "on" : "off")}, after {NormalizeDelay(delayMs)} ms, {(onlyWithShift ? "only with Shift held" : "without Shift")}");
}
