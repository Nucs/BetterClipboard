using System.ComponentModel;
using System.Diagnostics;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Content;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// The search box's caret and selection while the panel leaves the keyboard with the app the user types in (CLAUDE.md
/// §2.74). The owner's report (2026-11-27): "If user presses Ctrl+A, and there is text in the search box in the panel, then
/// it should capture the Ctrl+A event and select the text. If there is no text, then it goes through and bypasses. … there is
/// no cursor blinking in the text box."
/// </summary>
/// <remarks>
/// <para>
/// <b>The caret.</b> WinUI draws a text box's caret only while the box has the keyboard and its window has Windows' focus
/// (<c>CTextBoxView::GetShouldRenderCaret</c>, microsoft-ui-xaml), which the panel never has in this mode (CLAUDE.md §2.59):
/// typing reached the search, but nothing showed where. So the panel draws one: a bar in a layer over the box
/// (<see cref="SearchCaretLayer"/>, <see cref="SearchCaretBar"/>) at the end of the text, where typing goes
/// (<see cref="SearchTyping"/>), as wide as Windows' text cursor and blinking as WinUI's does (<see cref="CaretBlink"/>,
/// <see cref="SystemCaret"/>), in the text's own color (WinUI inverts what lies under its caret instead: black on the light
/// box where this one is the text's near-black). It shows while the panel takes the keys; it hides while a menu, a flyout or
/// the update dialog shows (the keys are dropped then), while the whole search is selected (a text box hides its caret over
/// a selection), and when the panel has the keyboard the usual way — WinUI draws its own then.
/// </para>
/// <para>
/// <b>WinUI's own caret after a click.</b> WinUI draws the box's caret while the box has XAML's focus and its island has
/// Windows' focus (<c>IsPluginFocused</c>), and a thread's focus is its own: a click on the panel gives the island the
/// panel's thread's focus although Windows does not activate the window and the app keeps the keyboard (measured
/// 2026-11-27: WinUI's black caret beside this one once a menu or the update dialog, opened by a click, gave the box back
/// XAML's focus). So this caret steps aside exactly while both hold (<see cref="islandFocus"/>, the box's
/// <see cref="UIElement.FocusState"/>), one caret showing either way: a plain click on a tab gives the island the focus but
/// leaves XAML's elsewhere (ClipboardFlyout.SearchFocus.cs refuses the tab the move), and WinUI then draws none. A pinned
/// panel that left the keys to the app keeps whatever WinUI draws there, as before this caret existed: letting go of the
/// thread's focus (<c>SetFocus(NULL)</c>) hid WinUI's caret but closed the pin's tip with it (tried 2026-11-27).
/// </para>
/// <para>
/// <b>Which side, which end.</b> Where WinUI's caret stands for the same text and the same keyboard
/// (<see cref="SearchCaret.AtEnd"/>, measured against it): the box takes its line's direction from its text, so a Hebrew search
/// reads right to left and a space typed after it stands at the line's left end, the caret with it; after a letter written
/// against the keyboard (Hebrew typed with an English keyboard, or the reverse) the caret goes to the line's end in the line's
/// direction, measured over every character (<see cref="LineEnd"/>). The bar always takes the side of its edge that the
/// character there reads toward, as WinUI's does (<see cref="SearchCaret.ElementReadsRightToLeft"/>): outside the last
/// character; at a line's end, inside the line over the first letter of a Hebrew run, outside it after Arabic digits drawn
/// there. The keyboard is the one of the app in front, which types
/// the search; with a right-to-left one the caret carries WinUI's flag (<see cref="SearchCaret.Shape"/>). Its direction is
/// checked at each turn of the caret's timer, every blink and then every second, so a switch of layouts moves the caret.
/// </para>
/// <para>
/// <b>Where.</b> <see cref="TextBox.GetRectFromCharacterIndex"/> answers in the coordinates of the box's text view, the
/// element RichEdit draws into (its transform carries the box's scrolling), with X and Y cut to whole DIPs on a trip through
/// the screen's pixels and the height a difference of two screen pixels (<c>CTextBox::GetRectFromCharacterIndex</c> converts
/// only the corner; read 2026-11-27). So the edge and its line's height are retraced to where RichEdit has them, where WinUI
/// draws its own caret (<see cref="ExactEdge"/>: the answer itself at 100 %; at 125 % up to two DIPs further), and mapped
/// through that view; the height then rounded to whole pixels, as layout rounds WinUI's caret element. An empty search has
/// no character to ask about: the caret stands at the start of the empty line, as high as the placeholder's line in whole
/// DIPs. A search too long for the box is scrolled to its end, as WinUI scrolls only a box that has the keyboard.
/// </para>
/// <para>
/// <b>Ctrl+A.</b> With text in the search, the panel's hook takes Ctrl+A (<see cref="FocuslessKeyRules.Takes"/>) and the
/// whole search is selected: the box's own selection, drawn although the box has no keyboard
/// (<c>SelectionHighlightColorWhenNotFocused</c>, App.xaml's SearchBoxTextBoxStyle). A character typed then replaces it,
/// Backspace and Delete clear it, as in a text box; the arrows, the tabs and the list leave it. With an empty search the hook
/// lets Ctrl+A through to the app (<see cref="FocuslessPanelInput.SearchIsEmpty"/>), which selects its own text.
/// </para>
/// <para>
/// <b>The box's own selection follows</b> what the keys did: collapsed at the end of the text, or all of it after Ctrl+A. So
/// it is right the moment the box gets the keyboard with Ctrl+F (measured: the whole search stays selected, and a typed
/// letter replaces it).
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>
    /// Whether Ctrl+A selected the whole search while the panel shows without the keyboard. Cleared by any change of the
    /// search text, when the panel takes the keyboard (the box keeps its selection then) and when it goes away.
    /// </summary>
    private bool searchAllSelected;

    /// <summary>Turns the drawn caret on and off as it blinks; created at its first blink.</summary>
    private DispatcherQueueTimer? caretTimer;

    /// <summary>How the drawn caret blinks: Windows' settings as they were when it last started to show.</summary>
    private CaretBlink caretBlink;

    /// <summary>When the drawn caret last changed (<see cref="Stopwatch.GetTimestamp"/>): its blink counts from there.</summary>
    private long caretChangedAt;

    /// <summary>The time since the change at which <see cref="caretTimer"/> is due: a tick that comes early acts as if on time.</summary>
    private TimeSpan caretDueAt;

    /// <summary>The opacity of the caret while it is on: 1 for a thin caret, WinUI's 0.7 for a wider one (it covers text).</summary>
    private double caretOnOpacity = 1.0;

    /// <summary>
    /// Whether the keyboard of the app in front wrote right to left when the caret was last placed: checked at every turn of
    /// the caret's timer, so a switch of layouts there (Alt+Shift, Win+Space) moves the caret and its flag within a blink.
    /// </summary>
    private bool caretKeyboardRightToLeft;

    /// <summary>
    /// How often the keyboard's direction is checked once the caret stopped blinking (or never blinks): the timer then only
    /// watches for a switch of layouts, and changes nothing on screen unless one happened.
    /// </summary>
    private static readonly TimeSpan KeyboardWatchInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The height of a line of the search, last measured on a character (DIPs): the caret's height when a line cannot be
    /// measured (no placeholder to read, an answer that is no line of this font).
    /// </summary>
    private double caretLineHeight;

    /// <summary>Whether a placement of the caret is queued (<see cref="QueueSearchCaretUpdate"/>): many requests, one placement.</summary>
    private bool caretUpdateQueued;

    /// <summary>Whether the queued placement must also start the blink over (the text changed, the caret began to show).</summary>
    private bool caretRestartAsked;

    /// <summary>Whether a failure of the caret was logged this session (once is enough).</summary>
    private bool caretFailureLogged;

    /// <summary>The search box's scroller (its template's <c>ContentElement</c>), found once its template is applied.</summary>
    private ScrollViewer? searchScroller;

    /// <summary>
    /// Windows' focus inside the panel's thread as the panel's XAML island holds it: WinUI draws the search box's own caret
    /// while the island has it and the box has XAML's focus (the class remarks), so the drawn one steps aside then. Found
    /// once the panel's content is loaded.
    /// </summary>
    private InputFocusController? islandFocus;

    /// <summary>
    /// Converts between the panel's XAML island and the screen, as WinUI's text box does on the way from RichEdit's positions
    /// to <see cref="TextBox.GetRectFromCharacterIndex"/>'s answers: what <see cref="ExactEdge"/> retraces. Found with
    /// <see cref="islandFocus"/>.
    /// </summary>
    private ContentCoordinateConverter? islandCoordinates;

    /// <summary>
    /// Wires what the drawn caret follows (constructor): the search text, the box's size and scrolling, and the display
    /// scale. Each only queues a placement; the panel's own changes of mode and popups queue theirs where they happen.
    /// </summary>
    private void InitializeSearchCaret()
    {
        ViewModel.PropertyChanged += ViewModel_PropertyChangedForCaret;
        SearchBox.SizeChanged += (_, _) => QueueSearchCaretUpdate(restartBlink: false);

        // XAML's focus on the box is one half of what makes WinUI draw its own caret (the class remarks): the drawn caret
        // follows it (the box's events bubble up from its inner text box).
        SearchBox.GotFocus += (_, _) => QueueSearchCaretUpdate(restartBlink: true);
        SearchBox.LostFocus += (_, _) => QueueSearchCaretUpdate(restartBlink: true);
        Root.Loaded += (_, _) =>
        {
            // Another monitor's scale changes the caret's width in DIPs and the text's pixels: placed again.
            if (Root.XamlRoot is { } root)
            {
                root.Changed += (_, _) => QueueSearchCaretUpdate(restartBlink: false);

                // WinUI's own caret comes and goes with the island's focus (a click on the panel gives it; putting the panel
                // away takes it): one caret shows either way, starting its blink afresh.
                if (islandFocus is null && root.ContentIsland is { } island)
                {
                    islandFocus = InputFocusController.GetForIsland(island);
                    islandFocus.GotFocus += (_, _) => QueueSearchCaretUpdate(restartBlink: true);
                    islandFocus.LostFocus += (_, _) => QueueSearchCaretUpdate(restartBlink: true);
                    islandCoordinates = island.CoordinateConverter;
                }
            }
        };
    }

    /// <summary>
    /// The search text changed (any way: typing without the keyboard, the binding from the box, a reset at a summon): the
    /// hook learns whether Ctrl+A may go to the app, a selection made with Ctrl+A is over (the text it covered is gone), and
    /// the caret moves to the new end and starts its blink over.
    /// </summary>
    /// <param name="sender">The view model.</param>
    /// <param name="e">Which property changed.</param>
    /// <remarks>
    /// Runs inside the change, before the key that made it is acknowledged to the hook (ClipboardFlyout.Focusless.cs,
    /// HandleFocuslessKey): the hook believes <see cref="FocuslessPanelInput.SearchIsEmpty"/> only once every key it handed
    /// over is acknowledged, so it always sees the flag of the newest text.
    /// </remarks>
    private void ViewModel_PropertyChangedForCaret(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FlyoutViewModel.SearchText))
        {
            return;
        }

        if (focuslessInput is { } input)
        {
            input.SearchIsEmpty = string.IsNullOrEmpty(ViewModel.SearchText);
        }

        searchAllSelected = false;
        QueueSearchCaretUpdate(restartBlink: true);
    }

    /// <summary>
    /// Ctrl+A while the panel shows without the keyboard: the whole search is selected, as in a text box. A search that is
    /// empty has nothing to select (the hook sent Ctrl+A on to the app; it reaches here only when a key was still on its way,
    /// and then does nothing).
    /// </summary>
    private void SelectWholeSearch()
    {
        if (string.IsNullOrEmpty(ViewModel.SearchText))
        {
            return;
        }

        searchAllSelected = true;
        QueueSearchCaretUpdate(restartBlink: false);
    }

    /// <summary>
    /// The selection Ctrl+A made is over without a change of the text (a typed replacement equal to it, the panel taking the
    /// keyboard, the panel going away): the caret comes back fresh where the mode still shows it.
    /// </summary>
    private void ForgetSearchSelection()
    {
        searchAllSelected = false;
        QueueSearchCaretUpdate(restartBlink: true);
    }

    /// <summary>
    /// Queues one placement of the caret (and of the box's own selection) after the current work: the box gets a new text from
    /// the binding only after the handlers that run before it, this one among them, so measuring now would measure the old
    /// text. Many requests before it runs cost one placement.
    /// </summary>
    /// <param name="restartBlink">Whether the caret starts its blink over (the text or the mode changed), or keeps it (a resize, a scroll).</param>
    private void QueueSearchCaretUpdate(bool restartBlink)
    {
        caretRestartAsked |= restartBlink;
        if (caretUpdateQueued)
        {
            return;
        }

        caretUpdateQueued = true;
        if (!DispatcherQueue.TryEnqueueGuarded(DispatcherQueuePriority.Normal, UpdateSearchCaret))
        {
            // The queue shuts down (the app exits): nothing is drawn any more.
            caretUpdateQueued = false;
        }
    }

    /// <summary>
    /// Places the caret, or hides it, for the panel's state now, and puts the box's own selection where the keys left it. A
    /// dispatcher callback: it never throws (a failure hides the caret and is logged once).
    /// </summary>
    private void UpdateSearchCaret()
    {
        caretUpdateQueued = false;
        bool restart = caretRestartAsked;
        caretRestartAsked = false;
        try
        {
            // Nor while the box is behind its glass (ClipboardFlyout.SearchPlace.cs): the first letter opens it, caret and all.
            if (!focusless || !presented || closingForExit || !SearchBoxShows || SearchFocusTarget() is not TextBox box)
            {
                HideSearchCaret();
                return;
            }

            MirrorSearchSelection(box);

            // Typing goes nowhere while the hook does not take the keys (a pinned panel left the keyboard to the app) or while
            // a menu, a flyout or the update dialog shows (keys are dropped then: HandleKeyWithoutFocus); a hover peek lets
            // them through (a key closes it and types). A selection hides a text box's caret.
            if (focuslessInput is not { IsTaking: true } || KeyTakingPopups() > 0 || searchAllSelected)
            {
                HideSearchCaret();
                return;
            }

            // WinUI draws the box's own caret while the box has XAML's focus and its island the panel's thread's focus (a
            // click on the panel gave it; the class remarks): at the same place, so this one steps aside rather than blink
            // out of step beside it. Either one missing, WinUI draws none, and this one shows.
            if (islandFocus is { HasFocus: true } && box.FocusState != FocusState.Unfocused)
            {
                HideSearchCaret();
                return;
            }

            if (!PlaceSearchCaret(box))
            {
                HideSearchCaret();
                return;
            }

            if (restart || SearchCaretBar.Visibility != Visibility.Visible)
            {
                StartCaretBlink();
            }
        }
        catch (Exception ex)
        {
            HideSearchCaret();
            if (!caretFailureLogged)
            {
                caretFailureLogged = true;
                AppLog.Warn($"Drawing the search box's caret failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// How many of the panel's open popups take the keys a panel without the keyboard is handed: every counted popup but the
    /// hover peeks, which a key closes before it acts (HandleKeyWithoutFocus).
    /// </summary>
    /// <returns>The count; 0 when typing reaches the search.</returns>
    private int KeyTakingPopups() =>
        openPopups - (peekPopup is null ? 0 : 1) - (textPeekPopup is null ? 0 : 1);

    /// <summary>
    /// Puts the search box's own selection where the panel's keys left it: all of the text after Ctrl+A, otherwise collapsed
    /// at its end, where typing adds. Unchanged selections are left alone (each change raises the box's events).
    /// </summary>
    /// <param name="box">The search box's text box.</param>
    private void MirrorSearchSelection(TextBox box)
    {
        int length = box.Text?.Length ?? 0;
        if (searchAllSelected)
        {
            if (box.SelectionStart != 0 || box.SelectionLength != length)
            {
                box.SelectAll();
            }
        }
        else if (box.SelectionStart != length || box.SelectionLength != 0)
        {
            box.Select(length, 0);
        }
    }

    /// <summary>
    /// Moves the caret to the end of the box's text, where the keyboard typing it puts a text box's caret (see the class
    /// remarks for how), shaped as WinUI's, scrolling a text the box cannot show whole to its end.
    /// </summary>
    /// <param name="box">The search box's text box, its text current.</param>
    /// <returns><see langword="false"/> when the box's parts are not there yet (its template not applied): the caret then hides.</returns>
    private bool PlaceSearchCaret(TextBox box)
    {
        searchScroller ??= FindScroller(box);
        if (searchScroller is not { } scroller || TextViewOf(scroller) is not { } view || box.ActualWidth <= 0)
        {
            return false;
        }

        // The text view's layout after the new text (its extent, so the scroller can reach the new end).
        box.UpdateLayout();

        // RichEdit makes its caret as wide as Windows' setting in its own units, whole DIPs of the view, and stands that far
        // left of an edge for a caret left of it (TxCreateCaret); layout then rounds WinUI's caret element to whole pixels,
        // half up (measured at 125 %: a 1-pixel bar, 1.25 pixels left of a Hebrew letter's edge).
        double scale = Scale > 0 ? Scale : 1.0;
        int widthPixels = SystemCaret.WidthPixels;
        double caretDips = widthPixels;
        double width = Math.Floor(widthPixels * scale + 0.5) / scale;
        caretOnOpacity = widthPixels > 1 ? 0.7 : 1.0;

        // The keyboard of the app in front types the search: its direction settles where the caret stands at a change of
        // direction, and gives it its flag. Remembered, so a switch of layouts places the caret again (CaretTimer_Tick).
        bool keyboardRightToLeft = SystemCaret.KeyboardReadsRightToLeft;
        caretKeyboardRightToLeft = keyboardRightToLeft;
        string text = box.Text ?? string.Empty;
        var place = SearchCaret.AtEnd(text, keyboardRightToLeft);
        double x = 0;
        double y = 0;
        double height;
        if (place == CaretPlace.LineStart)
        {
            // An empty line: its start, as high as a line of the box's font — the placeholder's, when it shows, rounded up to
            // whole DIPs as RichEdit's lines are (measured: 18.62 DIPs of placeholder, a 19-DIP line of text at 100 % and at
            // 125 %), so the caret keeps its height when the first letter comes. The scroll below goes back to the start too,
            // for a long search just erased.
            height = PlaceholderLineHeight(box) is > 0 and var placeholder ? Math.Ceiling(placeholder) : FallbackLineHeight(box);
        }
        else
        {
            // Beside the last character (its right edge; or its left edge, the caret then standing just left of it so it does
            // not cover a right-to-left letter), or at an end of the whole line, which only the line's characters tell. Each
            // edge, and the line's height, where RichEdit has them, not where WinUI's answer rounded them to (ExactEdge).
            var answer = box.GetRectFromCharacterIndex(SearchCaret.LastTextElementStart(text), trailingEdge: place != CaretPlace.LeftOfLast);
            var edge = ExactEdge(view, answer);
            y = edge.Top;
            x = place switch
            {
                CaretPlace.LeftOfLast => edge.X - caretDips,
                CaretPlace.LineRightEnd => LineEndBar(box, view, text, rightEnd: true, caretDips, answer),
                CaretPlace.LineLeftEnd => LineEndBar(box, view, text, rightEnd: false, caretDips, answer),
                _ => edge.X,
            };

            // An answer that is no line of this font (a WinUI that fixed what ExactEdge undoes, a font far taller than its
            // size) falls back to the line measured before.
            height = edge.Height;
            if (height < box.FontSize * 0.75 || height > box.FontSize * 3)
            {
                height = FallbackLineHeight(box);
            }
            else
            {
                caretLineHeight = height;
            }
        }

        // WinUI's caret is an element as high as RichEdit's line, so layout rounds its height to whole screen pixels (half up:
        // a 19-DIP line is 24 pixels at 125 %, measured), while its position stays where RichEdit has it.
        height = Math.Floor(height * scale + 0.5) / scale;

        // WinUI's outline: the bar, and with a right-to-left keyboard its flag, kept inside the text at the very start.
        var shape = SearchCaret.Shape(x, width, height, keyboardRightToLeft, scale);

        // WinUI scrolls a box to its caret only while the box has the keyboard: a long search typed without it would end
        // out of sight. Scrolled here in the view's own coordinates; the scroll's ViewChanged places the caret again.
        ScrollSearchTo(scroller, shape.Left, shape.FlagWidth + width);

        var topLeft = view.TransformToVisual(SearchCaretLayer).TransformPoint(new global::Windows.Foundation.Point(shape.Left, y));
        Canvas.SetLeft(SearchCaretBar, topLeft.X);
        Canvas.SetTop(SearchCaretBar, topLeft.Y);
        var corners = new PointCollection();
        foreach (var (cornerX, cornerY) in shape.Corners)
        {
            corners.Add(new global::Windows.Foundation.Point(cornerX, cornerY));
        }

        SearchCaretBar.Points = corners;
        return true;
    }

    /// <summary>
    /// Where the bar stands at an end of the search's line: on the side of the end that the character drawn there reads
    /// toward, as WinUI's bar stands beside any character (measured 2026-11-27: a caret's width left of the right end over the
    /// first letter of a Hebrew run, right of it over Arabic digits drawn there, at the left end itself over the first letter
    /// of a Latin run).
    /// </summary>
    /// <param name="box">The search box's text box.</param>
    /// <param name="view">The box's text view, whose coordinates the box answers in.</param>
    /// <param name="text">Its text, not empty.</param>
    /// <param name="rightEnd"><see langword="true"/> for the right end, <see langword="false"/> for the left one.</param>
    /// <param name="caretDips">
    /// How far left of an edge a caret that stands left of it begins: RichEdit's caret width, in whole DIPs (its own units).
    /// </param>
    /// <param name="answer">The box's answer for the last character: its line's top and height, which every edge shares.</param>
    /// <returns>The bar's left edge (DIPs), before any flag (<see cref="SearchCaret.Shape"/> adds that).</returns>
    /// <remarks>
    /// A character that takes its direction from around it (<see cref="SearchCaret.ElementReadsRightToLeft"/> unsure) counts
    /// as what an end holds when only letters stand there: the first letter of a right-to-left run at the right end, of a
    /// left-to-right run at the left end, which is what puts the caret at a line's end at all (<see cref="SearchCaret.AtEnd"/>).
    /// Only the end that wins is retraced to where RichEdit has it (<see cref="ExactEdge"/>): the ends compared are the box's
    /// answers, each cut the same way, so the outermost character stays the outermost.
    /// </remarks>
    private double LineEndBar(TextBox box, UIElement view, string text, bool rightEnd, double caretDips, global::Windows.Foundation.Rect answer)
    {
        var (end, element) = LineEnd(box, text, rightEnd);
        double exact = ExactEdge(view, new global::Windows.Foundation.Rect(end, answer.Y, 0, answer.Height)).X;
        return (SearchCaret.ElementReadsRightToLeft(text, element) ?? rightEnd) ? exact - caretDips : exact;
    }

    /// <summary>
    /// Where RichEdit really has an edge that <see cref="TextBox.GetRectFromCharacterIndex"/> answered for, and how high its
    /// line is, in whole DIPs of the box's text view: where and how tall WinUI draws its own caret for it.
    /// </summary>
    /// <param name="view">The box's text view, whose coordinates the answer is in.</param>
    /// <param name="answer">
    /// The box's answer: X and Y cut to whole DIPs, the height a difference of two screen pixels
    /// (<c>CTextBox::GetRectFromCharacterIndex</c> converts only the corner).
    /// </param>
    /// <returns>
    /// The edge's X, its line's top (the answer's) and its height (DIPs). At 100 %, or when nothing better is known, the
    /// answer itself, its height divided by the display scale.
    /// </returns>
    /// <remarks>
    /// <para>
    /// RichEdit keeps its positions in whole DIPs of the view, and WinUI draws its caret straight at them
    /// (<c>CTextBoxView::TxSetCaretPos</c>). <see cref="TextBox.GetRectFromCharacterIndex"/> instead asks RichEdit for screen
    /// pixels and maps them back (<c>CTextBoxBase::TextBoxToScreen</c>, then <c>ScreenToTextBox</c>; read 2026-11-27): the
    /// view's DIPs to the root's, cut to whole DIPs, to whole screen pixels through the island's converter, back to the root's
    /// DIPs, to the view's, cut again. At 100 % that loses nothing; at 125 % the answer came back short (measured: this caret
    /// 1.3 pixels left of WinUI's, and a pixel row shorter).
    /// </para>
    /// <para>
    /// So the same steps run here, through the same converter (<see cref="islandCoordinates"/>), for the whole DIPs around the
    /// answer's X, and the one that comes back as the answer is RichEdit's (the transforms only shift and scale, so X goes its
    /// own way). The round trip loses less than two DIPs, so the edge is the answer or one of the next two. Two DIPs a row
    /// apart can come back as one answer (about one position in four at 125 %): nothing tells them apart then, and the larger
    /// is taken, a DIP off at most, as the answer itself was.
    /// </para>
    /// <para>
    /// The top is the answer's: the box shows one line, the first, which starts at the top of RichEdit's area, and that comes
    /// back as it went (measured at 125 %: the top of WinUI's caret and of the drawn one on the same pixel row, while retracing
    /// it picked the DIP below as often as not). The line's bottom is the whole DIP that goes to the screen at the top's pixel
    /// plus the answer's height: a DIP a row is at least a screen pixel, so only one does.
    /// </para>
    /// </remarks>
    private (double X, double Top, double Height) ExactEdge(UIElement view, global::Windows.Foundation.Rect answer)
    {
        double scale = Scale > 0 ? Scale : 1.0;
        var plain = (answer.X, answer.Y, answer.Height / scale);
        if (islandCoordinates is not { } converter || scale == 1.0 || !IsPlausible(answer.X) || !IsPlausible(answer.Y)
            || !IsPlausible(answer.Height))
        {
            return plain;
        }

        var toRoot = view.TransformToVisual(null);
        if (toRoot.Inverse is not { } fromRoot)
        {
            return plain;
        }

        // CTextBoxBase::TextBoxToScreen: the view's point in the root's DIPs, cut to whole DIPs (TextBoxToClient's
        // static_cast<XINT32>), then to the screen's whole pixels.
        global::Windows.Graphics.PointInt32 ToScreen(int x, int y)
        {
            var inRoot = toRoot.TransformPoint(new global::Windows.Foundation.Point(x, y));
            return converter.ConvertLocalToScreen(new global::Windows.Foundation.Point((int)inRoot.X, (int)inRoot.Y));
        }

        int answerX = (int)answer.X;
        int top = (int)answer.Y;
        int x = answerX;

        // The answer or one of the next two DIPs (the remarks), and one more each way: a candidate that cannot be RichEdit's
        // never comes back as the answer, so the wider range costs nothing and covers a transform that rounds the other way.
        for (int step = -1; step <= 3; step++)
        {
            // CTextBoxBase::ScreenToTextBox: back to the root's DIPs, to the view's, cut again: what the box answers.
            var back = fromRoot.TransformPoint(converter.ConvertScreenToLocal(ToScreen(answerX + step, top)));
            if ((int)back.X == answerX)
            {
                x = answerX + step;
            }
        }

        // The bottom RichEdit gave in screen pixels is the top's plus the height; the whole DIP that goes there is the line's.
        int bottomPixel = ToScreen(x, top).Y + (int)Math.Round(answer.Height);
        int guess = top + (int)Math.Round(answer.Height / scale);
        for (int bottom = guess - 2; bottom <= guess + 2; bottom++)
        {
            if (bottom > top && ToScreen(x, bottom).Y == bottomPixel)
            {
                return (x, top, bottom - top);
            }
        }

        return (x, top, answer.Height / scale);
    }

    /// <summary>Whether a coordinate the box answered can be a place on screen: a number, and no farther out than any display.</summary>
    /// <param name="value">The coordinate (DIPs or pixels).</param>
    /// <returns><see langword="true"/> for a finite value within a million.</returns>
    private static bool IsPlausible(double value) => double.IsFinite(value) && Math.Abs(value) <= 1_000_000;

    /// <summary>
    /// The left or right end of the search's line, in the text view's coordinates: the outermost edge of any of its
    /// characters (the box shows one line), and which character is drawn there. Asked of every character, since in mixed
    /// text the character drawn outermost can stand anywhere in the text's order (the first letter of the run of opposite
    /// text the line ends with).
    /// </summary>
    /// <param name="box">The search box's text box.</param>
    /// <param name="text">Its text, not empty.</param>
    /// <param name="rightEnd"><see langword="true"/> for the right end, <see langword="false"/> for the left one.</param>
    /// <returns>
    /// The end's X (DIPs), and where the text element drawn there starts (UTF-16 index). Of elements sharing the end, one
    /// with a width wins over one without (a format character drawn at the end).
    /// </returns>
    /// <remarks>
    /// <para>
    /// WinUI's two answers for a character are its left and its right edge whichever way it reads
    /// (<c>trailingEdge</c> picks <c>TA_RIGHT</c> over <c>TA_LEFT</c>; measured: the right edge of a Hebrew letter comes with
    /// <see langword="true"/>), so they tell where a character is, not which way it reads; the text's characters tell that.
    /// </para>
    /// <para>
    /// Only a letter written against both the line and the keyboard asks for it (<see cref="SearchCaret.AtEnd"/>), and each
    /// answer is two RichEdit range lookups without a layout pass (<c>CTextBox::GetRectFromCharacterIndex</c>), so a search
    /// typed key by key stays cheap.
    /// </para>
    /// </remarks>
    private static (double X, int Element) LineEnd(TextBox box, string text, bool rightEnd)
    {
        double end = rightEnd ? double.MinValue : double.MaxValue;
        int element = 0;
        bool endHasWidth = false;
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            int start = elements.ElementIndex;
            double left = box.GetRectFromCharacterIndex(start, trailingEdge: false).X;
            double right = box.GetRectFromCharacterIndex(start, trailingEdge: true).X;
            double outer = rightEnd ? Math.Max(left, right) : Math.Min(left, right);
            bool hasWidth = left != right;

            // A character further out takes the end; at the same end, a character with a width replaces one without (a
            // format character drawn there says nothing about which way the end reads).
            bool further = rightEnd ? outer > end : outer < end;
            if (further || (outer == end && hasWidth && !endHasWidth))
            {
                end = outer;
                element = start;
                endHasWidth = hasWidth;
            }
        }

        return (end, element);
    }

    /// <summary>
    /// Scrolls the box's text so a caret from <paramref name="x"/> to <paramref name="x"/> + <paramref name="width"/> (the
    /// text view's coordinates) is inside its viewport: to the end of a text too long for it, back when the text shrank.
    /// </summary>
    /// <param name="scroller">The box's scroller.</param>
    /// <param name="x">The caret's left edge.</param>
    /// <param name="width">The caret's width.</param>
    private static void ScrollSearchTo(ScrollViewer scroller, double x, double width)
    {
        double offset = scroller.HorizontalOffset;
        double viewport = scroller.ViewportWidth;
        if (viewport <= 0)
        {
            return;
        }

        double target = offset;
        if (x + width > offset + viewport)
        {
            target = x + width - viewport;
        }
        else if (x < offset)
        {
            target = x;
        }

        // Half a DIP of slack: layout rounding moves the edges by less, and a scroll for nothing would place the caret again.
        if (Math.Abs(target - offset) >= 0.5)
        {
            scroller.ChangeView(Math.Max(0, target), null, null, disableAnimation: true);
        }
    }

    /// <summary>The height of the placeholder's line (the box's font, one line), or 0 when no placeholder shows.</summary>
    /// <param name="box">The search box's text box.</param>
    /// <returns>The height in DIPs.</returns>
    private static double PlaceholderLineHeight(TextBox box) =>
        FindNamed<ContentControl>(box, "PlaceholderTextContentPresenter") is { Visibility: Visibility.Visible } placeholder
            && FindDescendant<TextBlock>(placeholder) is { ActualHeight: > 0 } line
            ? line.ActualHeight
            : 0;

    /// <summary>
    /// A line's height when nothing better is known: the last one measured on a character, else Segoe UI's line spacing
    /// (1.33 times the font size) — the box's font.
    /// </summary>
    /// <param name="box">The search box's text box.</param>
    /// <returns>The height in DIPs.</returns>
    private double FallbackLineHeight(TextBox box) => caretLineHeight > 0 ? caretLineHeight : Math.Round(box.FontSize * 1.33);

    /// <summary>
    /// The box's scroller (its template's <c>ContentElement</c>), wired so that every scroll of the text places the caret
    /// again; <see langword="null"/> before the template is applied.
    /// </summary>
    /// <param name="box">The search box's text box.</param>
    /// <returns>The scroller.</returns>
    private ScrollViewer? FindScroller(TextBox box)
    {
        if (FindNamed<ScrollViewer>(box, "ContentElement") is not { } scroller)
        {
            return null;
        }

        scroller.ViewChanged += (_, _) => QueueSearchCaretUpdate(restartBlink: false);
        return scroller;
    }

    /// <summary>
    /// The box's text view: the element RichEdit draws the text into, which WinUI does not expose as a type of its own. The
    /// scroller's content; failing that, what its content presenter shows.
    /// </summary>
    /// <param name="scroller">The box's scroller.</param>
    /// <returns>The view, or <see langword="null"/> before it exists.</returns>
    private static FrameworkElement? TextViewOf(ScrollViewer scroller)
    {
        if (scroller.Content is FrameworkElement content)
        {
            return content;
        }

        return FindDescendant<ScrollContentPresenter>(scroller) is { } presenter && VisualTreeHelper.GetChildrenCount(presenter) > 0
            ? VisualTreeHelper.GetChild(presenter, 0) as FrameworkElement
            : null;
    }

    /// <summary>The first descendant of <paramref name="root"/> of type <typeparamref name="T"/> with this name (a template part).</summary>
    /// <typeparam name="T">The part's type.</typeparam>
    /// <param name="root">Where to look.</param>
    /// <param name="name">The part's <c>x:Name</c>.</param>
    /// <returns>The part, or <see langword="null"/>.</returns>
    private static T? FindNamed<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            if (FindNamed<T>(child, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>Shows the caret, on, and starts its blink from now (Windows' settings read again).</summary>
    private void StartCaretBlink()
    {
        caretBlink = SystemCaret.Blink;
        caretChangedAt = Stopwatch.GetTimestamp();
        SearchCaretBar.Opacity = caretOnOpacity;
        SearchCaretBar.Visibility = Visibility.Visible;
        ScheduleCaretBlink(TimeSpan.Zero);
    }

    /// <summary>
    /// Waits for the caret's next turn on or off after <paramref name="sinceChange"/>; once it no longer blinks, for the
    /// next check of the keyboard's direction (<see cref="KeyboardWatchInterval"/>).
    /// </summary>
    /// <param name="sinceChange">How long ago the caret changed, as the blink counts it.</param>
    private void ScheduleCaretBlink(TimeSpan sinceChange)
    {
        caretTimer?.Stop();
        TimeSpan wait;
        if (caretBlink.NextChangeAfter(sinceChange) is { } turn)
        {
            wait = turn;
            caretDueAt = sinceChange + turn;
        }
        else
        {
            // Steady now: the tick only checks the keyboard, and the caret stays on (IsOnAt is true from here on).
            wait = KeyboardWatchInterval;
            caretDueAt = TimeSpan.Zero;
        }

        if (caretTimer is null)
        {
            caretTimer = DispatcherQueue.CreateTimer();
            caretTimer.IsRepeating = false;
            caretTimer.Tick += CaretTimer_Tick;
        }

        caretTimer.Interval = wait;
        caretTimer.Start();
    }

    /// <summary>
    /// The caret's blink is due to turn: on or off by the time it counts (never earlier than due, so a tick that comes a
    /// little early does not leave the caret as it was), then the next turn is waited for. A switch of keyboard layouts in
    /// the app in front since the caret was placed places it again: its direction moves the caret at a change of direction
    /// and gives or takes its flag, as a text box's caret follows the keyboard.
    /// </summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">Unused.</param>
    private void CaretTimer_Tick(DispatcherQueueTimer sender, object args) => UiCallbacks.Run(() =>
    {
        sender.Stop();
        if (SearchCaretBar.Visibility != Visibility.Visible)
        {
            return;
        }

        if (SystemCaret.KeyboardReadsRightToLeft != caretKeyboardRightToLeft)
        {
            QueueSearchCaretUpdate(restartBlink: false);
        }

        var since = Stopwatch.GetElapsedTime(caretChangedAt);
        if (since < caretDueAt)
        {
            since = caretDueAt;
        }

        SearchCaretBar.Opacity = caretBlink.IsOnAt(since) ? caretOnOpacity : 0;
        ScheduleCaretBlink(since);
    });

    /// <summary>Hides the caret and stops its timer, its blink and its watch of the keyboard (nothing runs while it is hidden).</summary>
    private void HideSearchCaret()
    {
        caretTimer?.Stop();
        if (SearchCaretBar.Visibility != Visibility.Collapsed)
        {
            SearchCaretBar.Visibility = Visibility.Collapsed;
        }
    }
}
