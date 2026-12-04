using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The PC's keyboard layouts as FUZZ's "wrong keyboard layout" level reads them (CLAUDE.md §2.78;
/// <see cref="KeyboardLayouts"/>). Read-only: the layouts already loaded for the user are read, none is loaded or added (a
/// test must never touch the user's input languages).
/// </summary>
public sealed class KeyboardLayoutsTests
{
    /// <summary>
    /// Every layout loaded for the user is read, and a key a layout gives for a character types that character back in the
    /// same layout (the round trip the conversion rests on), for the letters — capitals with Shift — and digits of each layout
    /// that has them.
    /// </summary>
    [Fact]
    public void Installed_RoundTripsTheirOwnKeys()
    {
        var layouts = KeyboardLayouts.Installed();
        Assert.NotEmpty(layouts);
        foreach (var layout in layouts)
        {
            foreach (char c in "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789")
            {
                // Only keys reached with nothing but Shift: a character behind AltGr, or a layout's own modifiers (bits 8
                // and up), is no key this test can press for sure.
                if (layout.KeyOf(c) is { Shift: 0 or 1 } key)
                {
                    Assert.Equal(c.ToString(), layout.TextOf(key));
                }
            }
        }
    }

    /// <summary>
    /// The readings of a search never hold the search itself, and with one layout there are none; a blank search has none.
    /// </summary>
    [Fact]
    public void SearchAlternates_NeverTheSearch()
    {
        var readings = KeyboardLayouts.SearchAlternates("akuo");
        Assert.DoesNotContain("akuo", readings);
        if (KeyboardLayouts.Installed().Count < 2)
        {
            Assert.Empty(readings);
        }

        Assert.Empty(KeyboardLayouts.SearchAlternates("   "));
        Assert.Empty(KeyboardLayouts.SearchAlternates(null));
    }
}
