using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Read from the sources: a bitmap handed to WinUI's <c>SoftwareBitmapSource</c> is never disposed (CLAUDE.md, Conventions › WinUI and the
/// panel). WinUI keeps it instead of a copy: a second after a picture has left the window it gives its own surface back, and draws a
/// new one from the bitmap when the picture returns, or after the graphics device was lost.
/// </summary>
/// <remarks>
/// With a disposed bitmap everything looks right at first, in every photo and in every other test. Then the app ends (0xC000027B),
/// half a minute after the What's new window opened, in the second round of its first story, whose scenes leave and come back.
/// </remarks>
public sealed class KeptBitmapSourceTests
{
    /// <summary>
    /// No file that hands a bitmap over disposes it, neither with <c>using</c> nor by hand. A bitmap that never had a name cannot be
    /// disposed by anybody, so such calls pass.
    /// </summary>
    [Fact]
    public void App_NeverDisposesABitmapWinUiDrawsFrom()
    {
        var given = WindowBuildSourceTests.AppSources()
            .SelectMany(source => Regex.Matches(source.Code, @"\.\s*SetBitmapAsync\s*\(\s*(\w+)\s*\)").Select(match => (source.Code, Name: match.Groups[1].Value)))
            .ToList();
        Assert.NotEmpty(given);
        Assert.All(given, bitmap =>
        {
            Assert.DoesNotMatch($@"\busing\s*\(?\s*[\w?<>]+\s+{bitmap.Name}\b", bitmap.Code);
            Assert.DoesNotMatch($@"\b{bitmap.Name}\s*\??\.\s*Dispose\s*\(", bitmap.Code);
        });
    }
}
