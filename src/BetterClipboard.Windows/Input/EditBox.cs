using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>
/// What an edit box of Windows holds, plain or rich, seen from outside its program: just enough to tell whether a Ctrl+V did anything to it
/// (CLAUDE.md §2.54).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> An edit box asks for the clipboard once. When another program has it open at that moment the box is turned away, and
/// the paste is gone without a word. Explorer opens the clipboard after every change of it, once for each open folder window, and
/// anywhere from 3 to 250 ms later: with three folders open 25 of 198 pastes into an edit box brought nothing, without any 0 of 322
/// (measured on 2026-12-25 with the version before this check). No moment for the keys avoids that. But a box pastes while it
/// handles the key, so its text or its caret has moved by then, or the keys may go in once more.
/// </para>
/// <para>
/// <b>The rich one as well</b>, Windows' box for formatted text: Notepad is made of it, and so are the fields of many programs. With seven folders open 6 of 74 ordinary pastes
/// into two of them brought nothing, and 10 of 50 cards let go on one (measured on 2026-12-26).
/// </para>
/// <para>
/// <b>Why only these kinds.</b> Browsers, Office, WPF and Windows' own newer boxes ask again by themselves, and many paste a while after
/// they have handled the key: from outside nobody can tell, and a second Ctrl+V could paste twice. The fields of File Explorer and of Windows' Settings are no such ones, and
/// are judged where cards were let go on them, through accessibility (<see cref="FieldAccessibility.StateOfFieldWithKeyboard"/>, CLAUDE.md §2.95).
/// </para>
/// </remarks>
internal static class EditBox
{
    /// <summary>The window class of a plain edit box; Windows gives it also for one that a framework calls something else.</summary>
    private const string PlainClass = "Edit";

    /// <summary>What the class names of the rich ones have in common, in all their versions and under the names frameworks give them.</summary>
    private const string RichClass = "RichEdit";

    /// <summary>How long a box may take to answer: it has just been at rest, and one that is not cannot be judged.</summary>
    private const uint AnswerTime = 50;

    /// <summary>What a paste changes of an edit box.</summary>
    /// <param name="Window">The box.</param>
    /// <param name="Length">How many characters it holds.</param>
    /// <param name="Start">
    /// Where its selection begins; the caret's place when nothing is selected. Only good for comparing: in a text of more than 65,535
    /// characters the box tells the lower half of the number, and a rich one nothing.
    /// </param>
    /// <param name="End">Where it ends, told in the same way. After a paste both are the place behind what was pasted.</param>
    internal readonly record struct State(nint Window, int Length, int Start, int End);

    /// <summary>Looks at a window that has the keyboard.</summary>
    /// <param name="window">The window, or 0.</param>
    /// <returns>
    /// What it holds; <see langword="null"/> for anything that cannot be judged: no edit box, one that takes no text, and one that
    /// does not answer.
    /// </returns>
    internal static State? Look(nint window)
    {
        if (window == 0 || !IsEditBox(window) || (GetWindowLong(window, GWL_STYLE) & (ES_READONLY | WS_DISABLED)) != 0
            || SendMessageTimeout(window, WM_GETTEXTLENGTH, 0, 0, SMTO_ABORTIFHUNG, AnswerTime, out nint length) == 0
            || SendMessageTimeout(window, EM_GETSEL, 0, 0, SMTO_ABORTIFHUNG, AnswerTime, out nint selection) == 0)
        {
            return null;
        }

        // Both places in one number of 32 bits, each in its half.
        uint places = unchecked((uint)selection);
        return new State(window, (int)length, (int)(places & 0xFFFF), (int)(places >> 16));
    }

    /// <summary>Whether a window is an edit box, whatever its program calls the class: Windows Forms and Delphi have names of their own.</summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> when one of Windows' two edit boxes does its work.</returns>
    private static unsafe bool IsEditBox(nint window)
    {
        const int room = 16;
        char* name = stackalloc char[room];
        uint length = RealGetWindowClass(window, name, room);
        return new ReadOnlySpan<char>(name, (int)length).Equals(PlainClass, StringComparison.OrdinalIgnoreCase)
            || MonitorLookup.ClassNameOf(window).Contains(RichClass, StringComparison.OrdinalIgnoreCase);
    }
}
