// What a program says about the place under the pointer, asked in every way that needs no help from it: the question BetterClipboard
// has to answer before it may say "Paste here".
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Accessibility;

namespace DropHand;

/// <summary>Asks a place what it is.</summary>
internal static class What
{
    /// <summary>Asks Windows, the control itself, MSAA and UI Automation, each with the time it took.</summary>
    /// <param name="at">The place, in pixels of the screen.</param>
    /// <returns>Their answers.</returns>
    public static string Is((int X, int Y) at)
    {
        var window = Win.WindowFromPoint(new Win.POINT { X = at.X, Y = at.Y });
        var watch = Stopwatch.StartNew();
        SendMessageTimeout(window, 0x0087, IntPtr.Zero, IntPtr.Zero, 2, 300, out var code);
        string control = $"dlgcode={code.ToInt64():X} style={Win.GetWindowLongPtr(window, -16).ToInt64():X} {watch.Elapsed.TotalMilliseconds:0.0}ms";
        return $"{Win.Describe(window)} | {control} | {Msaa(at)} | {Uiautomation(at)}";
    }

    /// <summary>Microsoft Active Accessibility's answer.</summary>
    /// <param name="at">The place.</param>
    /// <returns>Role, state, rectangle and time.</returns>
    private static string Msaa((int X, int Y) at)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            int answer = AccessibleObjectFromPoint(new Win.POINT { X = at.X, Y = at.Y }, out var found, out object child);
            if (answer != 0 || found is null)
            {
                return $"msaa 0x{answer:X8} {watch.Elapsed.TotalMilliseconds:0.0}ms";
            }

            var role = found.get_accRole(child);
            var state = found.get_accState(child);
            found.accLocation(out int left, out int top, out int width, out int height, child);
            return $"msaa role={role} state={(state is int bits ? bits.ToString("X") : state)} {left},{top} {width}x{height} {watch.Elapsed.TotalMilliseconds:0.0}ms";
        }
        catch (Exception ex)
        {
            return $"msaa {ex.GetType().Name} {watch.Elapsed.TotalMilliseconds:0.0}ms";
        }
    }

    /// <summary>UI Automation's answer.</summary>
    /// <param name="at">The place.</param>
    /// <returns>Type, whether it takes the keyboard and can be written into, rectangle and time.</returns>
    private static string Uiautomation((int X, int Y) at)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var element = AutomationElement.FromPoint(new System.Windows.Point(at.X, at.Y));
            var now = element.Current;
            string writable = element.TryGetCurrentPattern(ValuePattern.Pattern, out object value) ? (((ValuePattern)value).Current.IsReadOnly ? "readonly" : "writable") : "novalue";
            return $"uia {now.ControlType.ProgrammaticName.Replace("ControlType.", string.Empty)} focusable={now.IsKeyboardFocusable} {writable} {now.FrameworkId} "
                + $"{now.BoundingRectangle.Left:0},{now.BoundingRectangle.Top:0} {now.BoundingRectangle.Width:0}x{now.BoundingRectangle.Height:0} {watch.Elapsed.TotalMilliseconds:0.0}ms";
        }
        catch (Exception ex)
        {
            return $"uia {ex.GetType().Name} {watch.Elapsed.TotalMilliseconds:0.0}ms";
        }
    }

    /// <summary>The accessible object at a place, whoever draws it.</summary>
    /// <param name="at">The place, in pixels of the screen.</param>
    /// <param name="found">Receives it.</param>
    /// <param name="child">Receives the number of its part there.</param>
    /// <returns>An HRESULT.</returns>
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromPoint(Win.POINT at, out IAccessible found, [MarshalAs(UnmanagedType.Struct)] out object child);

    /// <summary>Asks a window something and gives up when it does not answer.</summary>
    /// <param name="window">The window.</param>
    /// <param name="message">The question.</param>
    /// <param name="wide">Its first number.</param>
    /// <param name="small">Its second one.</param>
    /// <param name="flags">When to give up.</param>
    /// <param name="milliseconds">The longest wait.</param>
    /// <param name="answer">Receives the answer.</param>
    /// <returns>Zero without one.</returns>
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wide, IntPtr small, uint flags, uint milliseconds, out IntPtr answer);
}
