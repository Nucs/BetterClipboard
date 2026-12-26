using System.Runtime.InteropServices;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Input;

/// <summary>What a paste changes of a field that its program draws itself, seen from outside (<see cref="FieldAccessibility.StateOfFieldWithKeyboard"/>).</summary>
/// <param name="Place">Where it is, by which it is told apart from the others of its window.</param>
/// <param name="Text">What it holds: the user's own words, only ever compared.</param>
/// <param name="Selected">
/// What is selected in it, as much of it as tells one selection from another. After a paste nothing is: File Explorer's address bar holds the same as before when its own path is
/// pasted over it.
/// </param>
internal readonly record struct DrawnFieldState(ScreenRect Place, string Text, string Selected)
{
    /// <summary>For a log or a debugger, without a word of what the field holds.</summary>
    /// <returns>How much it holds and how much of that is selected.</returns>
    public override string ToString() => $"{Text.Length} characters, {Selected.Length} selected";
}

/// <summary>
/// What UI Automation tells of the fields for text that a program draws itself (CLAUDE.md §2.95): where they are, which of them has the keyboard, and what that one holds.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every question waits for the program</b>, a second at most (<see cref="Patience"/>), so it is asked on the thread pool, which also belongs to COM's multithreaded part
/// already.
/// </para>
/// <para>
/// <b>Who may be asked</b> is for the caller to say: a browser or a terminal is slower from the first question on, until it is closed (<c>DropPlaces.DrawsItsFields</c>).
/// </para>
/// <para>
/// The interfaces are called by the places of their methods: they are no types of .NET, and the assembly that has them belongs to WPF, which the app does without.
/// </para>
/// </remarks>
internal sealed unsafe class FieldAccessibility : IDisposable
{
    /// <summary>
    /// How long UI Automation waits for a program before it gives a question up, in milliseconds. By itself it waits for 20 seconds, and a drag
    /// is long over by then.
    /// </summary>
    private const uint Patience = 1000;

    /// <summary>What a field is asked for by its kind: itself, and the kinds that take a click.</summary>
    private static readonly int[] Kinds = [UIA_Edit, UIA_Button, UIA_SplitButton, UIA_Hyperlink];

    /// <summary>The <c>IUIAutomation2</c>; 0 once disposed.</summary>
    private nint automation;

    /// <summary>How much of a selection is read: the user may have a whole book selected.</summary>
    private const int MostSelected = 256;

    /// <summary>What comes along with the field that has the keyboard, an <c>IUIAutomationCacheRequest</c>; made at the first question for it.</summary>
    private nint keyboardRequest;

    /// <summary>The same when what it holds is asked for as well.</summary>
    private nint stateRequest;

    /// <summary>Gets ready to ask.</summary>
    /// <exception cref="COMException">Windows has no UI Automation here.</exception>
    public FieldAccessibility()
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(in CLSID_CUIAutomation8, 0, CLSCTX_INPROC_SERVER, in IID_IUIAutomation2, out automation));
        try
        {
            var set = (delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaSlots.PutConnectionTimeout);
            Marshal.ThrowExceptionForHR(set(automation, Patience));
            set = (delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaSlots.PutTransactionTimeout);
            Marshal.ThrowExceptionForHR(set(automation, Patience));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (nint pointer in (ReadOnlySpan<nint>)[stateRequest, keyboardRequest, automation])
        {
            Release(pointer);
        }

        (stateRequest, keyboardRequest, automation) = (0, 0, 0);
    }

    /// <summary>
    /// The fields of a window that are on the screen, can be typed into, and are not locked, and its buttons. Everything comes with one question.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>Where they are, in pixels of the screen.</returns>
    /// <exception cref="COMException">The window is gone, or did not answer in time.</exception>
    public (IReadOnlyList<ScreenRect> Fields, IReadOnlyList<ScreenRect> Buttons) PartsOf(nint window)
    {
        nint root = 0, condition = 0, request = 0, found = 0;
        nint* wanted = stackalloc nint[Kinds.Length];
        new Span<nint>(wanted, Kinds.Length).Clear();
        try
        {
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(automation, UiaSlots.ElementFromHandle))(automation, window, &root));
            for (int index = 0; index < Kinds.Length; index++)
            {
                var kind = new VARIANT_I4 { vt = VT_I4, value = Kinds[index] };
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int, VARIANT_I4, nint*, int>)Slot(automation, UiaSlots.CreatePropertyCondition))(
                    automation, UIA_ControlType, kind, wanted + index));
            }

            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int, nint*, int>)Slot(automation, UiaSlots.CreateOrConditionFromNativeArray))(
                automation, wanted, Kinds.Length, &condition));
            request = RequestFor([UIA_ControlType, UIA_BoundingRectangle, UIA_IsEnabled, UIA_IsOffscreen, UIA_ValueIsReadOnly]);
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int, nint, nint, nint*, int>)Slot(root, UiaSlots.FindAllBuildCache))(
                root, TreeScope_Descendants, condition, request, &found));

            int count = 0;
            if (found != 0)
            {
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(found, UiaSlots.Length))(found, &count));
            }

            var fields = new List<ScreenRect>();
            var buttons = new List<ScreenRect>(count);
            for (int index = 0; index < count; index++)
            {
                nint part = 0;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(found, UiaSlots.GetElement))(found, index, &part));
                try
                {
                    if (IsTrue(part, UIA_IsOffscreen) || PlaceOf(part) is not { } place)
                    {
                        continue;
                    }

                    if (!IsField(part))
                    {
                        buttons.Add(place);
                    }
                    else if (IsTrue(part, UIA_IsEnabled) && !IsTrue(part, UIA_ValueIsReadOnly))
                    {
                        fields.Add(place);
                    }
                }
                finally
                {
                    Release(part);
                }
            }

            return (fields, buttons);
        }
        finally
        {
            foreach (nint pointer in (ReadOnlySpan<nint>)[found, request, condition, .. new ReadOnlySpan<nint>(wanted, Kinds.Length), root])
            {
                Release(pointer);
            }
        }
    }

    /// <summary>
    /// Where the field for text is that has the keyboard. Asks the window in front, whoever's it is: the caller sees to it that it is one that may be asked.
    /// </summary>
    /// <returns>
    /// Its place in pixels of the screen; <see langword="null"/> when something else has the keyboard, and when nobody can tell just now: on its way from one part of a program to
    /// another it is nowhere for a moment.
    /// </returns>
    /// <exception cref="COMException">UI Automation could not get ready for the question.</exception>
    public ScreenRect? FieldWithKeyboard()
    {
        if (keyboardRequest == 0)
        {
            keyboardRequest = RequestFor([UIA_ControlType, UIA_BoundingRectangle]);
        }

        nint part = PartWithKeyboard(keyboardRequest);
        try
        {
            return part != 0 && IsField(part) ? PlaceOf(part) : null;
        }
        finally
        {
            Release(part);
        }
    }

    /// <summary>
    /// What the field for text holds that has the keyboard, to tell afterwards whether a paste did anything to it. Asks the window in front, as <see cref="FieldWithKeyboard"/> does.
    /// </summary>
    /// <returns>
    /// Its state; <see langword="null"/> for everything that cannot be judged: something else has the keyboard, a password, which nobody is told, a field that says nothing of its text
    /// or its selection, and a program that does not answer.
    /// </returns>
    public DrawnFieldState? StateOfFieldWithKeyboard()
    {
        nint part = 0, pattern = 0, ranges = 0, range = 0;
        try
        {
            if (stateRequest == 0)
            {
                stateRequest = RequestFor([UIA_ControlType, UIA_BoundingRectangle, UIA_IsPassword, UIA_HasValue, UIA_Value], UIA_TextPattern);
            }

            part = PartWithKeyboard(stateRequest);
            if (part == 0 || !IsField(part) || IsTrue(part, UIA_IsPassword) || !IsTrue(part, UIA_HasValue) || PlaceOf(part) is not { } place || TextOf(part, UIA_Value) is not { } text)
            {
                return null;
            }

            int count = 0;
            fixed (Guid* wanted = &IID_IUIAutomationTextPattern)
            {
                if (((delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)Slot(part, UiaSlots.GetCachedPatternAs))(part, UIA_TextPattern, wanted, &pattern) < 0 || pattern == 0
                    || ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pattern, UiaSlots.GetSelection))(pattern, &ranges) < 0 || ranges == 0
                    || ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(ranges, UiaSlots.Length))(ranges, &count) < 0)
                {
                    return null;
                }
            }

            // A field without a selection may have a range of no length, for its caret, or none at all.
            string selected = string.Empty;
            if (count > 0)
            {
                nint characters = 0;
                if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(ranges, UiaSlots.GetElement))(ranges, 0, &range) < 0 || range == 0
                    || ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(range, UiaSlots.GetText))(range, MostSelected, &characters) < 0)
                {
                    return null;
                }

                selected = TakeText(characters);
            }

            return new DrawnFieldState(place, text, selected);
        }
        catch (COMException)
        {
            // UI Automation could not get ready for the question: nobody can tell, as with any other window.
            return null;
        }
        finally
        {
            foreach (nint pointer in (ReadOnlySpan<nint>)[range, ranges, pattern, part])
            {
                Release(pointer);
            }
        }
    }

    /// <summary>The part of a program that has the keyboard, in the window in front.</summary>
    /// <param name="request">What comes along with it.</param>
    /// <returns>The part, the caller's to release; 0 when there is none, or its program did not answer.</returns>
    private nint PartWithKeyboard(nint request)
    {
        nint part = 0;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(automation, UiaSlots.GetFocusedElementBuildCache))(automation, request, &part) >= 0 ? part : 0;
    }

    /// <summary>What comes along with every part a question finds, so that nobody has to ask for it part by part.</summary>
    /// <param name="properties">The properties.</param>
    /// <param name="pattern">A pattern, or 0 for none.</param>
    /// <returns>The request; the caller's to release.</returns>
    /// <exception cref="COMException">UI Automation did not make it.</exception>
    private nint RequestFor(ReadOnlySpan<int> properties, int pattern = 0)
    {
        nint request = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(automation, UiaSlots.CreateCacheRequest))(automation, &request));
        int result = 0;
        foreach (int property in properties)
        {
            result = result < 0 ? result : ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(request, UiaSlots.AddProperty))(request, property);
        }

        if (pattern != 0 && result >= 0)
        {
            result = ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(request, UiaSlots.AddPattern))(request, pattern);
        }

        if (result < 0)
        {
            Release(request);
            Marshal.ThrowExceptionForHR(result);
        }

        return request;
    }

    /// <summary>A method of a COM interface.</summary>
    /// <param name="pointer">The interface.</param>
    /// <param name="slot">The method's place in it (<see cref="UiaSlots"/>).</param>
    /// <returns>Its address.</returns>
    private static nint Slot(nint pointer, int slot) => (*(nint**)pointer)[slot];

    /// <summary>Lets go of a COM object.</summary>
    /// <param name="pointer">The object, or 0.</param>
    private static void Release(nint pointer)
    {
        if (pointer != 0)
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>What came along of a part: numbers, yes and no, which hold nothing that would have to be let go of. Texts are <see cref="TextOf"/>'s.</summary>
    /// <param name="part">The part.</param>
    /// <param name="property">The property, one of its request.</param>
    /// <returns>The answer; an empty one when there is none.</returns>
    private static VARIANT_I4 ValueOf(nint part, int property)
    {
        VARIANT_I4 answer = default;
        int result = ((delegate* unmanaged[Stdcall]<nint, int, VARIANT_I4*, int>)Slot(part, UiaSlots.GetCachedPropertyValue))(part, property, &answer);
        return result >= 0 ? answer : default;
    }

    /// <summary>A text that came along of a part.</summary>
    /// <param name="part">The part.</param>
    /// <param name="property">The property, one of its request.</param>
    /// <returns>The text; <see langword="null"/> when the property is none.</returns>
    private static string? TextOf(nint part, int property) => ValueOf(part, property) is { vt: VT_BSTR } answer ? TakeText(answer.value) : null;

    /// <summary>Reads a text of COM's and frees it.</summary>
    /// <param name="characters">The <c>BSTR</c>, of which 0 is an empty one.</param>
    /// <returns>The text.</returns>
    private static string TakeText(nint characters)
    {
        if (characters == 0)
        {
            return string.Empty;
        }

        string text = Marshal.PtrToStringBSTR(characters);
        Marshal.FreeBSTR(characters);
        return text;
    }

    /// <summary>Whether a property is true. One that a part does not have comes as another type than yes or no, and counts as no.</summary>
    /// <param name="part">The part.</param>
    /// <param name="property">The property, one of its request.</param>
    /// <returns><see langword="true"/> for a yes.</returns>
    private static bool IsTrue(nint part, int property) => ValueOf(part, property) is { vt: VT_BOOL } answer && (short)answer.value != 0;

    /// <summary>Whether a part is a field for text, locked or not.</summary>
    /// <param name="part">The part, with its kind.</param>
    /// <returns><see langword="true"/> for one.</returns>
    private static bool IsField(nint part) => ValueOf(part, UIA_ControlType) is { vt: VT_I4 } answer && (int)answer.value == UIA_Edit;

    /// <summary>Where a part is.</summary>
    /// <param name="part">The part, with its rectangle.</param>
    /// <returns>The place in pixels of the screen; <see langword="null"/> when it has none.</returns>
    private static ScreenRect? PlaceOf(nint part)
    {
        RECT place;
        int result = ((delegate* unmanaged[Stdcall]<nint, RECT*, int>)Slot(part, UiaSlots.CachedBoundingRectangle))(part, &place);
        return result >= 0 && place.Right > place.Left && place.Bottom > place.Top ? new ScreenRect(place.Left, place.Top, place.Right, place.Bottom) : null;
    }
}
