using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// What a section title of the Settings page says about its section beyond its text: <c>controls:SettingsSection.Glyph</c>, the
/// icon the side menu shows for it (CLAUDE.md §2.93).
/// </summary>
/// <remarks>
/// On the title itself, so that the page stays the only place that lists its sections: the menu is read from the page like the
/// search's index (<c>SettingsWindow.Menu.cs</c>), and a new section needs its title with an icon and nothing else. A title
/// without one would leave a hole in the icon strip of a narrow window, where the icon is all there is; <c>SettingsPageSourceTests</c>
/// refuses it.
/// </remarks>
public static class SettingsSection
{
    /// <summary>Identifies the attached property <c>Glyph</c>.</summary>
    public static DependencyProperty GlyphProperty { get; } = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(SettingsSection), new PropertyMetadata(string.Empty));

    /// <summary>The icon of a section.</summary>
    /// <param name="title">The section's title on the page.</param>
    /// <returns>A Segoe Fluent Icons character, or an empty text when none was set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <see langword="null"/>.</exception>
    public static string GetGlyph(TextBlock title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return (string)title.GetValue(GlyphProperty);
    }

    /// <summary>Sets the icon of a section. For the markup: the menu reads it once, when the window is made.</summary>
    /// <param name="title">The section's title on the page.</param>
    /// <param name="value">A Segoe Fluent Icons character (<c>&amp;#xE713;</c>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <see langword="null"/>.</exception>
    public static void SetGlyph(TextBlock title, string value)
    {
        ArgumentNullException.ThrowIfNull(title);
        title.SetValue(GlyphProperty, value);
    }
}
