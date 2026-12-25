using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The place of a part of a page that is made after the page itself: empty and without a height until <see cref="Make"/>. For what
/// costs much to make and stands far below the first screen (Settings › Panel's looks, <c>SettingsWindow.LateLooks.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not <c>x:Load</c></b>, WinUI's own way: a part left out by it is made by its name (<c>FindName</c>), which a page and a
/// control have and a window has not. It compiles there, the bindings wait for the part, and nothing ever makes it (tried on
/// 2026-12-24: <c>FindName</c> on the window's root element finds nothing).
/// </para>
/// <para>
/// What is below it on the page moves down when it is made. Whoever needs places or texts of the page has to make it first.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class LateContent : ContentControl
{
    /// <summary>Creates the place, as wide as the page gives it room; never a stop of the Tab key itself.</summary>
    public LateContent()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
    }

    /// <summary>
    /// The part: a template of the page, whose bindings start at what <see cref="Make"/> is given. Not
    /// <see cref="ContentControl.ContentTemplate"/>, which WinUI would fill in with the page.
    /// </summary>
    public DataTemplate? Part { get; set; }

    /// <summary>Whether the part was asked for already.</summary>
    public bool IsMade => ContentTemplate is not null;

    /// <summary>Makes the part; it is there after the next layout. Does nothing a second time.</summary>
    /// <param name="source">What the part's bindings start at.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>: the part would stay empty.</exception>
    public void Make(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsMade)
        {
            Content = source;
            ContentTemplate = Part;
        }
    }
}
