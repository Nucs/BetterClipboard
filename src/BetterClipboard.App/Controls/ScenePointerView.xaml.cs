using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The mouse pointer of a clip in the What's new window (CLAUDE.md §2.96): the arrow, a ring that opens where it clicks, and the
/// key held down meanwhile. Decoration for the eye: a screen reader gets the clip's line instead.
/// </summary>
/// <remarks>UI thread only. Moved by transforms alone, since it moves at every frame.</remarks>
public sealed partial class ScenePointerView : UserControl
{
    /// <summary>Makes a pointer, not yet anywhere.</summary>
    /// <param name="key">The key it can hold ("Ctrl"), as it stands on the cap; <see langword="null"/> for none.</param>
    public ScenePointerView(string? key)
    {
        InitializeComponent();
        KeyText.Text = key ?? string.Empty;
    }

    /// <summary>Shows it as it is at a moment.</summary>
    /// <param name="moment">What it does.</param>
    /// <param name="x">Where its tip is in the parent.</param>
    /// <param name="y">Where its tip is in the parent.</param>
    /// <param name="scale">
    /// The size the picture under it is drawn at. A pointer as small as its picture could not be seen in a tile, so it shrinks less:
    /// it is drawn at up to 1.7 times that size, and never larger than a real one.
    /// </param>
    public void Show(PointerMoment moment, double x, double y, double scale)
    {
        Opacity = moment.Shows ? 1 : 0;
        Move.TranslateX = x;
        Move.TranslateY = y;
        Move.ScaleX = Move.ScaleY = scale <= 0 ? 1 : scale * Math.Clamp(1 / scale, 1, 1.7);

        Ring.Opacity = moment.Ring is { } opened ? 1 - opened : 0;
        RingSize.ScaleX = RingSize.ScaleY = 0.45 + (moment.Ring ?? 0);
        var cap = moment.HoldsKey ? Visibility.Visible : Visibility.Collapsed;
        if (KeyCap.Visibility != cap)
        {
            KeyCap.Visibility = cap;
        }
    }
}
