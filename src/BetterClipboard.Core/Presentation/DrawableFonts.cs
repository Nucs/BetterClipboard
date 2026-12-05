namespace BetterClipboard.Core.Presentation;

/// <summary>
/// The font families this process can draw copied text in (CLAUDE.md §2.79): those Windows had at the process's first read
/// of its fonts, less those a later read found gone. Pure; not thread-safe (the app keeps it on its UI thread).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not every installed font.</b> WinUI reads Windows' fonts once per process: its
/// <c>DWriteFontAndScriptServices::EnsureSystemFontCollection</c> keeps the first system font collection for good, so XAML
/// and the text boxes cannot find a font installed later. Measured 2026-12-05 in a test desktop: a font installed while
/// BetterClipboard ran was listed by DirectWrite, and the cards picked into it fell back to Segoe UI, the interface font.
/// </para>
/// <para>
/// <b>A font uninstalled and installed again</b> stays out until a restart: its new file is not the one WinUI's collection
/// read. The first read stands for WinUI's own collection, made at the same start (when it laid out its first text); a font
/// installed in the fraction of a second between the two is judged by the read.
/// </para>
/// </remarks>
public sealed class DrawableFonts
{
    /// <summary>The names of the families that can be drawn, compared ignoring case as DirectWrite does; <see langword="null"/> before the first read.</summary>
    private HashSet<string>? names;

    /// <summary>
    /// Takes a read of Windows' fonts: the first read's names are the families that can be drawn, and every later read takes
    /// out the names it lacks (for good: a name it has again is not added back, nor is a family the first read lacked).
    /// </summary>
    /// <param name="readNames">Every name of every family the read found, in every language the fonts name themselves in.</param>
    /// <exception cref="ArgumentNullException"><paramref name="readNames"/> is <see langword="null"/>.</exception>
    public void Observe(IEnumerable<string> readNames)
    {
        ArgumentNullException.ThrowIfNull(readNames);
        if (names is null)
        {
            names = new HashSet<string>(readNames, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            // Keeps only the names this read still has; the set's own comparer decides, so letter case never matters.
            names.IntersectWith(readNames);
        }
    }

    /// <summary>Whether the process can draw a family by that name.</summary>
    /// <param name="family">The family name, in any of its names and any letter case (surrounding blanks ignored).</param>
    /// <returns>
    /// Whether it can be drawn; <see langword="null"/> before the first read (the caller then believes its own installed
    /// check, as the app does at its start).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="family"/> is <see langword="null"/>.</exception>
    public bool? CanDraw(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        return names?.Contains(family.Trim());
    }
}
