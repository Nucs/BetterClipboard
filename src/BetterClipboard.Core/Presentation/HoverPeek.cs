using System.Globalization;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Settings;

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
/// mouse must rest on each kind first, and whether Shift must be held for one to open. The owner's request of 2026-12-04,
/// "add ability to disable auto-preview, have for images, for text", and of the extras offered, the hover delay and the Shift
/// key, "(The shift part, off by default)"; and of 2026-12-05, "The time it take to hover text and for it to appear should be
/// separate in settings and should be disabled by default and be 2s by default".
/// </summary>
/// <remarks>
/// <para>
/// <b>The rest.</b> A peek's countdown starts when the mouse enters a card's picture or its text and starts again at every
/// real move (ClipboardFlyout.ImagePreview.cs, .TextPreview.cs); it ends once the mouse stayed still for that kind's delay
/// (<see cref="DelayMs"/>). That is the rest, with or without Shift: the delay is also what keeps a mouse swept across the
/// list with Shift held from opening a peek on every card it crosses.
/// </para>
/// <para>
/// <b>Each kind its own delay</b> (since 2026-12-05): a picture is taken in at a glance, so its peek keeps the 450 ms it has
/// had since 2026-10-02; a long text is read, so its peek waits 2 s by default and is off until the user turns it on (the
/// owner's request above). A mouse that merely passes over a card's text, or stops there for a moment on its way to a click,
/// no longer covers the panel with that text.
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
    /// How long the mouse rests on a picture before its peek opens until the user picks another delay: 450 ms, what both
    /// peeks waited from their start (2026-10-02 and 2026-11-13) until the delay became a setting.
    /// </summary>
    public const int DefaultPictureDelayMs = 450;

    /// <summary>
    /// How long the mouse rests on a long text before its peek opens until the user picks another delay: 2 s, the owner's
    /// "be 2s by default" (2026-12-05). The text peek is off by default as well, so this is the wait that switching it on
    /// starts from: long enough that a mouse resting on the list while its cards are read does not cover them with a peek.
    /// </summary>
    public const int DefaultLongTextDelayMs = 2000;

    /// <summary>
    /// The shortest delay Settings offers: 100 ms. Shorter, a peek would open while the hand is still slowing down over a
    /// card it is passing.
    /// </summary>
    public const int MinDelayMs = 100;

    /// <summary>
    /// The longest delay Settings offers: 5 s. Longer is no hover any more; the eye and F3 open the viewers at once. It was
    /// 2 s until the long texts got a delay of their own whose default is 2 s (2026-12-05): that default would have sat at
    /// the slider's end, with no longer wait to pick.
    /// </summary>
    public const int MaxDelayMs = 5000;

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
    /// The delay a kind of peek waits until the user picks another: <see cref="DefaultPictureDelayMs"/> for pictures,
    /// <see cref="DefaultLongTextDelayMs"/> for long texts.
    /// </summary>
    /// <param name="kind">The peek; a value that is no <see cref="HoverPeekKind"/> counts as <see cref="HoverPeekKind.Text"/>.</param>
    /// <returns>The default delay in milliseconds.</returns>
    public static int DefaultDelayMs(HoverPeekKind kind) => kind == HoverPeekKind.Picture ? DefaultPictureDelayMs : DefaultLongTextDelayMs;

    /// <summary>
    /// Whether a kind of peek may open by hovering in these settings: Settings › Panel › Peek on hover's <i>Pictures</i>
    /// (<see cref="AppSettings.PeekPicturesOnHover"/>, on by default) or <i>Long texts</i>
    /// (<see cref="AppSettings.PeekLongTextsOnHover"/>, off by default).
    /// </summary>
    /// <param name="settings">The settings, as the panel reads them at each hover.</param>
    /// <param name="kind">The peek; a value that is no <see cref="HoverPeekKind"/> counts as <see cref="HoverPeekKind.Text"/>.</param>
    /// <returns><see langword="true"/> when that peek is on.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static bool IsOn(AppSettings settings, HoverPeekKind kind)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return kind == HoverPeekKind.Picture ? settings.PeekPicturesOnHover : settings.PeekLongTextsOnHover;
    }

    /// <summary>
    /// How long the mouse must rest before a kind of peek opens in these settings, as Settings keeps it
    /// (<see cref="NormalizeDelay"/>, so a hand-edited value applies as the slider shows it): pictures wait
    /// <see cref="AppSettings.PicturePeekDelayMs"/>, long texts <see cref="AppSettings.LongTextPeekDelayMs"/>. Each kind's
    /// slider changes only its own.
    /// </summary>
    /// <param name="settings">The settings, as the panel reads them at each countdown's start.</param>
    /// <param name="kind">The peek; a value that is no <see cref="HoverPeekKind"/> counts as <see cref="HoverPeekKind.Text"/>.</param>
    /// <returns>The delay in milliseconds, within <see cref="MinDelayMs"/>..<see cref="MaxDelayMs"/> on a step.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static int DelayMs(AppSettings settings, HoverPeekKind kind)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return NormalizeDelay(kind == HoverPeekKind.Picture ? settings.PicturePeekDelayMs : settings.LongTextPeekDelayMs);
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
    /// A delay in words for Settings, next to its slider and as the slider's help text for screen readers: "After 0.45 s", in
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
    /// The settings for the log, in English (logs stay English, CLAUDE.md §2.37): "pictures on (after 450 ms), long texts off
    /// (after 2000 ms), without Shift". A peek that is off still names its delay: switching it on is what applies it.
    /// </summary>
    /// <param name="pictures">Whether the picture peek is on.</param>
    /// <param name="pictureDelayMs">The picture peek's delay in milliseconds (normalized first).</param>
    /// <param name="longTexts">Whether the text peek is on.</param>
    /// <param name="longTextDelayMs">The text peek's delay in milliseconds (normalized first).</param>
    /// <param name="onlyWithShift">Whether Shift must be held.</param>
    /// <returns>The description, without a final period.</returns>
    public static string DescribeForLog(bool pictures, int pictureDelayMs, bool longTexts, int longTextDelayMs, bool onlyWithShift) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"pictures {(pictures ? "on" : "off")} (after {NormalizeDelay(pictureDelayMs)} ms), long texts {(longTexts ? "on" : "off")} (after {NormalizeDelay(longTextDelayMs)} ms), {(onlyWithShift ? "only with Shift held" : "without Shift")}");

    /// <summary>
    /// These settings' peeks for the log (<see cref="DescribeForLog(bool, int, bool, int, bool)"/>): the panel logs them when
    /// they change, and at a start only when they differ from the defaults (<c>DescribeForLog(new AppSettings())</c>).
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The description, without a final period.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public static string DescribeForLog(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return DescribeForLog(settings.PeekPicturesOnHover, settings.PicturePeekDelayMs, settings.PeekLongTextsOnHover, settings.LongTextPeekDelayMs, settings.PeekOnlyWithShift);
    }
}
