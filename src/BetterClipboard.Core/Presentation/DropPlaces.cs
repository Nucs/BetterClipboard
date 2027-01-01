using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// What lies under cards in the user's hand that takes a paste, but no drop (CLAUDE.md §2.95): there BetterClipboard says "Paste
/// here" and pastes itself once they are let go.
/// </summary>
public enum DropPlaceKind
{
    /// <summary>
    /// None of these: a program that takes the cards by Windows' own drag, or a place nobody could paste into. Windows' drag goes its
    /// way there, its "no" sign included.
    /// </summary>
    None,

    /// <summary>
    /// A field for plain text: the name of a file being renamed, the Run box, a field of a dialog, File Explorer's address and search
    /// boxes. A click puts the caret where the cards were let go, and the paste lands there.
    /// </summary>
    TextBox,

    /// <summary>A field for formatted text whose program takes no drop. Like <see cref="TextBox"/>, and it takes a picture as well.</summary>
    RichTextBox,

    /// <summary>
    /// A window of the classic console. Texts go in at the prompt, and pictures and files as their paths, all on one line
    /// (<c>CommandLineText</c>), wherever in the window the cards are let go. Never after a click: that would begin a selection, which
    /// holds up the program that runs there.
    /// </summary>
    Console,

    /// <summary>
    /// The picture of another computer's screen. Nobody here knows what lies at a place in it; the click goes there as the user's own
    /// would, and what is pasted is that computer's affair.
    /// </summary>
    Screen,
}

/// <summary>What Windows tells of a window under the cards, enough to say whether a paste is wanted there (<see cref="DropPlaces.KindOf"/>).</summary>
/// <param name="Class">The name of its class.</param>
/// <param name="IsRegistered">
/// Whether it, and not only a window around it, asked Windows for drops. It may still refuse every one of them: nobody can tell
/// before the cards are over it, and hardly then.
/// </param>
/// <param name="IsEdit">
/// Whether it says of itself that it is a field whose text can be selected (<c>DLGC_HASSETSEL</c>): so do the fields of Windows and
/// of every toolkit built on them, whatever the class is called.
/// </param>
/// <param name="IsReadOnly">Whether such a field is locked: its text can be selected, and nothing pasted into it.</param>
public readonly record struct DropWindowTraits(string Class, bool IsRegistered, bool IsEdit, bool IsReadOnly);

/// <summary>
/// Which places take cards by a paste because they take no drop (CLAUDE.md §2.95). Without windows, so that every rule is tested;
/// what a place is made of is <c>DropPlaceFinder</c>'s to find out.
/// </summary>
/// <remarks>
/// <b>Rather one too few.</b> A place that is missing here behaves as Windows has it: the program takes the cards, or a "no" shows. One too
/// many would put BetterClipboard between the user and a program that knows better what to do with a drop.
/// </remarks>
public static class DropPlaces
{
    /// <summary>The class of a window of the classic console, whichever program runs in it.</summary>
    private const string ConsoleClass = "ConsoleWindowClass";

    /// <summary>
    /// How the class names of Windows Forms' own fields for formatted text begin. Each of them asks Windows for drops as soon as it is
    /// made, and refuses all of them unless its program says otherwise, which hardly one does.
    /// </summary>
    private const string WindowsFormsRichClass = "WindowsForms10.RichEdit";

    /// <summary>What the class names of Windows' field for formatted text, in all its versions and wherever it is built in, have in common.</summary>
    private const string RichClass = "RichEdit";

    /// <summary>
    /// How the class names of the windows begin in which Remote Desktop shows the other computer: the one that takes the mouse, the
    /// one that draws, and those around them. Windows' own program and the control other programs embed name them alike, some with an end of their own.
    /// </summary>
    private static readonly string[] ScreenClasses = ["IHWindowClass", "OPWindowClass", "OPContainerClass", "UIContainerClass", "UIMainClass"];

    /// <summary>
    /// The classes of the windows that programs draw as a whole with Windows' newer way (XAML): their fields are no windows of their own,
    /// and only accessibility tells where they are. File Explorer's address bar and the Settings app are made so.
    /// </summary>
    /// <remarks>
    /// <b>Not <c>Windows.UI.Composition.DesktopWindowContentBridge</c></b>, which holds the newer parts of Notepad and Paint and all of Windows Terminal. Windows never names it under the
    /// pointer, only the main window around it, so it would find nothing here. And a terminal must not be asked: from the first question on it reports every change of its text to
    /// accessibility, and the thread of its window did five times the work until its tab was closed (measured with something running in it). Such fields are told by the text
    /// pointer (<c>DropPlaceFinder.ByPointerShape</c>).
    /// </remarks>
    private static readonly string[] DrawnClasses = ["Microsoft.UI.Content.DesktopChildSiteBridge", "Windows.UI.Core.CoreWindow"];

    /// <summary>What kind of place a window is.</summary>
    /// <param name="window">The innermost window under the pointer.</param>
    /// <returns>
    /// The kind; <see cref="DropPlaceKind.None"/> for a field that asked for drops itself, since such a field nearly always takes them, and
    /// with a caret that follows the pointer.
    /// </returns>
    /// <exception cref="ArgumentNullException">The class is <see langword="null"/>.</exception>
    public static DropPlaceKind KindOf(DropWindowTraits window)
    {
        ArgumentNullException.ThrowIfNull(window.Class);
        if (window.Class == ConsoleClass)
        {
            return DropPlaceKind.Console;
        }

        if (Array.Exists(ScreenClasses, start => window.Class.StartsWith(start, StringComparison.Ordinal)))
        {
            return DropPlaceKind.Screen;
        }

        if (!window.IsEdit || window.IsReadOnly)
        {
            return DropPlaceKind.None;
        }

        if (window.IsRegistered)
        {
            return window.Class.StartsWith(WindowsFormsRichClass, StringComparison.OrdinalIgnoreCase) ? DropPlaceKind.RichTextBox : DropPlaceKind.None;
        }

        return window.Class.Contains(RichClass, StringComparison.OrdinalIgnoreCase) ? DropPlaceKind.RichTextBox : DropPlaceKind.TextBox;
    }

    /// <summary>Whether a window draws its fields itself, so that only accessibility knows them.</summary>
    /// <param name="windowClass">The name of its class.</param>
    /// <returns><see langword="true"/> for the windows XAML draws into.</returns>
    public static bool DrawsItsFields(string windowClass) => Array.IndexOf(DrawnClasses, windowClass) >= 0;

    /// <summary>
    /// Whether a paste of these cards does anything at a place. Where it would not, the drag stays Windows': the Run box takes a
    /// dropped file by its path, while a pasted one is nothing to it.
    /// </summary>
    /// <remarks>
    /// A console takes dropped files by itself, but of several only the first, and nothing says that the others are missing. So every
    /// choice of cards is pasted there, one file included: what goes in looks the same however many there are.
    /// </remarks>
    /// <param name="kind">The place.</param>
    /// <param name="cards">The cards in the user's hand.</param>
    /// <returns><see langword="true"/> to paste there when they are let go.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> is <see langword="null"/>.</exception>
    public static bool Takes(this DropPlaceKind kind, IReadOnlyList<ChosenCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return kind switch
        {
            DropPlaceKind.TextBox => HasText(cards),
            DropPlaceKind.RichTextBox => cards.Any(card => !card.IsFile || card is { IsStored: true, Entry.Kind: ClipKind.Image }),
            DropPlaceKind.Console or DropPlaceKind.Screen => cards.Count > 0,
            _ => false,
        };
    }

    /// <summary>Whether any of the cards is a text. Only then is a place that shows Windows' text pointer worth a paste.</summary>
    /// <param name="cards">The cards in the user's hand.</param>
    /// <returns><see langword="false"/> when all of them go as files.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cards"/> is <see langword="null"/>.</exception>
    public static bool HasText(IReadOnlyList<ChosenCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Any(card => !card.IsFile);
    }

    /// <summary>Whether the paste comes after a click where the cards were let go; in a console it must not (<see cref="DropPlaceKind.Console"/>).</summary>
    /// <param name="kind">The place.</param>
    /// <returns><see langword="true"/> for every place in which the pointer says where the paste goes.</returns>
    public static bool NeedsClick(this DropPlaceKind kind) => kind is DropPlaceKind.TextBox or DropPlaceKind.RichTextBox or DropPlaceKind.Screen;
}
