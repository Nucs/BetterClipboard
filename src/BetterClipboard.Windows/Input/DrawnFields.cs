using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Diagnostics;
using static BetterClipboard.Windows.Interop.NativeMethods;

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
/// Only for windows XAML draws into (<c>DropPlaces.DrawsItsFields</c>): a browser that is asked turns on accessibility for all its pages,
/// which costs it speed until it is closed, and takes drops anyway.
/// </para>
/// <para>One object belongs to one drag; <see cref="At"/> is for the panel's thread.</para>
/// </remarks>
internal sealed class DrawnFields
{
    /// <summary>The shortest time from one question to the next.</summary>
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long UI Automation waits for a program before it gives a question up, in milliseconds. By itself it waits for 20 seconds, and a drag
    /// is long over by then.
    /// </summary>
    private const uint Patience = 1000;

    /// <summary>1 once a question that failed was logged: one line a session.</summary>
    private static int loggedFailure;

    /// <summary>What a field is asked for by its kind: itself, and the kinds that take a click.</summary>
    private static readonly int[] Kinds = [UIA_Edit, UIA_Button, UIA_SplitButton, UIA_Hyperlink];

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

    /// <summary>
    /// The fields of a window that are on the screen, can be typed into, and are not locked, with the buttons on them. Waits for the window's program.
    /// </summary>
    /// <remarks>
    /// Everything of all fields and buttons comes with one question. The interfaces are called by the places of their methods: they are no types of .NET, and
    /// the assembly that has them belongs to WPF, which the app does without.
    /// </remarks>
    /// <param name="window">The window.</param>
    /// <returns>The fields.</returns>
    /// <exception cref="COMException">The window is gone, or did not answer in time.</exception>
    private static unsafe IReadOnlyList<DrawnField> AskThroughAccessibility(nint window)
    {
        nint automation = 0, root = 0, condition = 0, request = 0, found = 0;
        nint* wanted = stackalloc nint[Kinds.Length];
        new Span<nint>(wanted, Kinds.Length).Clear();
        try
        {
            // On a thread of the pool, which belongs to COM's multithreaded part already.
            Marshal.ThrowExceptionForHR(CoCreateInstance(in CLSID_CUIAutomation8, 0, CLSCTX_INPROC_SERVER, in IID_IUIAutomation2, out automation));
            var set = (delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaSlots.PutConnectionTimeout);
            Marshal.ThrowExceptionForHR(set(automation, Patience));
            set = (delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaSlots.PutTransactionTimeout);
            Marshal.ThrowExceptionForHR(set(automation, Patience));

            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(automation, UiaSlots.ElementFromHandle))(automation, window, &root));
            for (int index = 0; index < Kinds.Length; index++)
            {
                var kind = new VARIANT_I4 { vt = VT_I4, value = Kinds[index] };
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int, VARIANT_I4, nint*, int>)Slot(automation, UiaSlots.CreatePropertyCondition))(
                    automation, UIA_ControlType, kind, wanted + index));
            }

            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int, nint*, int>)Slot(automation, UiaSlots.CreateOrConditionFromNativeArray))(
                automation, wanted, Kinds.Length, &condition));
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(automation, UiaSlots.CreateCacheRequest))(automation, &request));
            foreach (int property in (ReadOnlySpan<int>)[UIA_ControlType, UIA_BoundingRectangle, UIA_IsEnabled, UIA_IsOffscreen, UIA_ValueIsReadOnly])
            {
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(request, UiaSlots.AddProperty))(request, property));
            }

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

                    if (ValueOf(part, UIA_ControlType) is { vt: VT_I4, value: UIA_Edit })
                    {
                        if (IsTrue(part, UIA_IsEnabled) && !IsTrue(part, UIA_ValueIsReadOnly))
                        {
                            fields.Add(place);
                        }
                    }
                    else
                    {
                        buttons.Add(place);
                    }
                }
                finally
                {
                    Release(part);
                }
            }

            return Compose(fields, buttons);
        }
        finally
        {
            foreach (nint pointer in (ReadOnlySpan<nint>)[found, request, condition, .. new ReadOnlySpan<nint>(wanted, Kinds.Length), root, automation])
            {
                Release(pointer);
            }
        }

        static nint Slot(nint pointer, int slot) => (*(nint**)pointer)[slot];

        static void Release(nint pointer)
        {
            if (pointer != 0)
            {
                Marshal.Release(pointer);
            }
        }

        // Numbers, yes and no alone are asked for, which hold nothing that would have to be let go of.
        static VARIANT_I4 ValueOf(nint part, int property)
        {
            VARIANT_I4 answer = default;
            int result = ((delegate* unmanaged[Stdcall]<nint, int, VARIANT_I4*, int>)Slot(part, UiaSlots.GetCachedPropertyValue))(part, property, &answer);
            return result >= 0 ? answer : default;
        }

        // A property a part does not have comes as another type than yes or no, and counts as no.
        static bool IsTrue(nint part, int property) => ValueOf(part, property) is { vt: VT_BOOL } answer && (short)answer.value != 0;

        static ScreenRect? PlaceOf(nint part)
        {
            RECT place;
            int result = ((delegate* unmanaged[Stdcall]<nint, RECT*, int>)Slot(part, UiaSlots.CachedBoundingRectangle))(part, &place);
            return result >= 0 && place.Right > place.Left && place.Bottom > place.Top ? new ScreenRect(place.Left, place.Top, place.Right, place.Bottom) : null;
        }
    }

    /// <summary>What a window answered.</summary>
    /// <param name="Fields">Its fields.</param>
    /// <param name="At">When.</param>
    /// <param name="Took">How long it took.</param>
    private sealed record Answer(IReadOnlyList<DrawnField> Fields, TimeSpan At, TimeSpan Took);
}
