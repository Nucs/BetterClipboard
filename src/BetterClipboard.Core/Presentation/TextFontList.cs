namespace BetterClipboard.Core.Presentation;

/// <summary>A font family Windows has, as DirectWrite lists it (CLAUDE.md §2.79).</summary>
/// <param name="Name">
/// The family's English name where it has one, else its first name: what the settings keep, and what XAML and RichEdit find
/// the font by.
/// </param>
/// <param name="DisplayName">The family's name in the user's language (Windows' region setting), else <paramref name="Name"/>: what Settings' list shows.</param>
/// <param name="IsMonospaced">Every character of its regular face is as wide as the next: tables and code line up in it.</param>
/// <param name="IsSymbol">A symbol font (Wingdings, Webdings, Marlett): its letters are pictures, so Settings draws its name in the interface font.</param>
public sealed record InstalledFont(string Name, string DisplayName, bool IsMonospaced, bool IsSymbol);

/// <summary>What a row of Settings' font lists stands for (<see cref="TextFontList.Build"/>).</summary>
public enum TextFontChoiceKind
{
    /// <summary>A place's first row: the place draws in the text font (nothing of its own is kept).</summary>
    SameAsTextFont,

    /// <summary>The default font on this PC (<see cref="TextFonts.DefaultFamily"/>): the current font, the owner's "which is default".</summary>
    Default,

    /// <summary>The original font, <see cref="TextFonts.Original"/>: the cards and the Formatted view's font until 2026-11-16.</summary>
    Original,

    /// <summary>A font the settings name that the list has no row for: one uninstalled since it was picked, or a name written by hand.</summary>
    Picked,

    /// <summary>A font family Windows has.</summary>
    Installed,
}

/// <summary>One row of Settings' font lists.</summary>
/// <param name="Kind">What the row stands for.</param>
/// <param name="Family">
/// The font family the row draws in, as the settings keep it; <see langword="null"/> for
/// <see cref="TextFontChoiceKind.SameAsTextFont"/>.
/// </param>
/// <param name="Name">The name the row shows (the family's name in the user's language for an installed family); empty for <see cref="TextFontChoiceKind.SameAsTextFont"/>, whose words the interface gives.</param>
/// <param name="IsInstalled">Whether Windows has the family (a picked font may not).</param>
/// <param name="IsMonospaced">Whether the family is monospaced (only known for an installed family's row).</param>
/// <param name="IsSymbol">Whether the family is a symbol font, whose letters are pictures (only known for an installed family's row).</param>
/// <param name="NeedsRestart">
/// Whether Windows has the family but the app cannot draw it until it restarts: it was installed (or installed again) after
/// the process started, and WinUI reads Windows' fonts once per process (CLAUDE.md §2.79). Settings marks the row "after
/// restart", and a place that picks it keeps drawing in the font it falls back to until then.
/// </param>
public sealed record TextFontChoice(TextFontChoiceKind Kind, string? Family, string Name, bool IsInstalled, bool IsMonospaced, bool IsSymbol, bool NeedsRestart = false);

/// <summary>
/// The rows of Settings › Panel › Text font's lists (CLAUDE.md §2.79): the owner's "have our original font and current font
/// (which is default) proposed at the top of the fonts dropdown and then the fonts are the ones in the operation system".
/// Pure: the installed families and the installed check are the caller's.
/// </summary>
/// <remarks>
/// <para>
/// <b>The text font's list:</b> the default font (the current one), the original font, a picked font the list would
/// otherwise lack, then every installed family but those two, in the order given (sorted by their shown names).
/// </para>
/// <para>
/// <b>A place's list</b> (<i>Font per place</i>): "Same as the text font" first, then the same rows. Its default row keeps
/// the default font's name for the place, so the place stays in it whatever the text font is; the text font's default row
/// keeps nothing (<see cref="StoredValue"/>), so the text font follows the default of whichever PC the settings are on.
/// </para>
/// <para>
/// <b>A font the app cannot draw yet</b> (<see cref="TextFontChoice.NeedsRestart"/>): one Windows has, but did not have when
/// the process started. It is listed (the owner asked for the fonts Windows has), and its row says that it is drawn after a
/// restart.
/// </para>
/// </remarks>
public static class TextFontList
{
    /// <summary>Builds a list's rows.</summary>
    /// <param name="defaultFamily">The default font on this PC (<see cref="TextFonts.DefaultFamily"/>).</param>
    /// <param name="installed">The installed families, in the order the list shows them (none before the first read).</param>
    /// <param name="picked">The font the settings keep for this list (<see cref="Settings.AppSettings.TextFont"/>, or a place's), or <see langword="null"/>.</param>
    /// <param name="forPlace">Whether the list is a place's (it then starts with "Same as the text font").</param>
    /// <param name="isInstalled">Whether Windows has a family by that name, in any of its names (must not throw).</param>
    /// <param name="canDraw">
    /// Whether the app can draw a family Windows has (must not throw): <see langword="false"/> for one installed after the
    /// process started, whose row then needs a restart (<see cref="TextFontChoice.NeedsRestart"/>). <see langword="null"/>:
    /// every installed family can be drawn.
    /// </param>
    /// <returns>The rows, in order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="defaultFamily"/>, <paramref name="installed"/> or <paramref name="isInstalled"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<TextFontChoice> Build(string defaultFamily, IReadOnlyList<InstalledFont> installed, string? picked, bool forPlace, Func<string, bool> isInstalled, Func<string, bool>? canDraw = null)
    {
        ArgumentNullException.ThrowIfNull(defaultFamily);
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(isInstalled);

        var rows = new List<TextFontChoice>(installed.Count + 4);
        if (forPlace)
        {
            rows.Add(new TextFontChoice(TextFontChoiceKind.SameAsTextFont, null, string.Empty, IsInstalled: true, IsMonospaced: false, IsSymbol: false));
        }

        // The two the owner asked for at the top, drawn from the installed list when it has them (their flags and shown names).
        rows.Add(Proposed(TextFontChoiceKind.Default, defaultFamily, installed, isInstalled, canDraw));
        if (!Same(defaultFamily, TextFonts.Original))
        {
            rows.Add(Proposed(TextFontChoiceKind.Original, TextFonts.Original, installed, isInstalled, canDraw));
        }

        // A kept font no row stands for (gone from Windows, or a name written by hand in another language): its own row, so
        // the list shows what is kept instead of pretending another font is picked.
        var kept = TextFonts.NormalizeName(picked);
        if (kept is not null && !Same(kept, defaultFamily) && !Same(kept, TextFonts.Original) && !installed.Any(font => Same(font.Name, kept)))
        {
            bool keptInstalled = isInstalled(kept);
            rows.Add(new TextFontChoice(TextFontChoiceKind.Picked, kept, kept, keptInstalled, IsMonospaced: false, IsSymbol: false, NeedsRestart(kept, keptInstalled, canDraw)));
        }

        foreach (var font in installed)
        {
            if (!Same(font.Name, defaultFamily) && !Same(font.Name, TextFonts.Original))
            {
                rows.Add(new TextFontChoice(TextFontChoiceKind.Installed, font.Name, font.DisplayName, IsInstalled: true, font.IsMonospaced, font.IsSymbol, NeedsRestart(font.Name, installedNow: true, canDraw)));
            }
        }

        return rows;
    }

    /// <summary>The row a kept font stands at: the list's answer to "which row is picked".</summary>
    /// <param name="rows">The list's rows (<see cref="Build"/>, with the same <paramref name="forPlace"/>).</param>
    /// <param name="picked">The font the settings keep, or <see langword="null"/>.</param>
    /// <param name="defaultFamily">The default font on this PC.</param>
    /// <param name="forPlace">Whether the list is a place's.</param>
    /// <returns>The row's index; -1 when no row stands for it (rows built for another font).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> or <paramref name="defaultFamily"/> is <see langword="null"/>.</exception>
    public static int IndexOf(IReadOnlyList<TextFontChoice> rows, string? picked, string defaultFamily, bool forPlace)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(defaultFamily);
        var kept = TextFonts.NormalizeName(picked);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            bool match = kept is null
                ? row.Kind == (forPlace ? TextFontChoiceKind.SameAsTextFont : TextFontChoiceKind.Default)
                : row.Family is not null && Same(row.Family, kept);
            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// What the settings keep when a row is picked: nothing for a place's "Same as the text font" and for the text font's
    /// default row (the default follows the PC), else the row's family.
    /// </summary>
    /// <param name="row">The row picked.</param>
    /// <param name="forPlace">Whether the list is a place's.</param>
    /// <returns>The font name to keep, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="row"/> is <see langword="null"/>.</exception>
    public static string? StoredValue(TextFontChoice row, bool forPlace)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Kind switch
        {
            TextFontChoiceKind.SameAsTextFont => null,
            TextFontChoiceKind.Default when !forPlace => null,
            _ => row.Family,
        };
    }

    /// <summary>One of the two proposed rows, with the installed list's shown name and flags when it has the family.</summary>
    /// <param name="kind">Default or original.</param>
    /// <param name="family">The family.</param>
    /// <param name="installed">The installed families.</param>
    /// <param name="isInstalled">The installed check.</param>
    /// <param name="canDraw">The drawing check (<see cref="Build"/>'s), or <see langword="null"/>.</param>
    /// <returns>The row.</returns>
    private static TextFontChoice Proposed(TextFontChoiceKind kind, string family, IReadOnlyList<InstalledFont> installed, Func<string, bool> isInstalled, Func<string, bool>? canDraw)
    {
        var font = installed.FirstOrDefault(each => Same(each.Name, family));
        if (font is null)
        {
            bool there = isInstalled(family);
            return new TextFontChoice(kind, family, family, there, IsMonospaced: false, IsSymbol: false, NeedsRestart(family, there, canDraw));
        }

        return new TextFontChoice(kind, font.Name, font.DisplayName, IsInstalled: true, font.IsMonospaced, font.IsSymbol, NeedsRestart(font.Name, installedNow: true, canDraw));
    }

    /// <summary>
    /// Whether a family's row needs a restart (<see cref="TextFontChoice.NeedsRestart"/>): Windows has it, but the app cannot
    /// draw it yet. A family Windows lacks is "missing" instead, never both.
    /// </summary>
    /// <param name="family">The family.</param>
    /// <param name="installedNow">Whether Windows has it.</param>
    /// <param name="canDraw">The drawing check (<see cref="Build"/>'s), or <see langword="null"/> (then every installed family can be drawn).</param>
    /// <returns>Whether the row waits for a restart.</returns>
    private static bool NeedsRestart(string family, bool installedNow, Func<string, bool>? canDraw) =>
        installedNow && canDraw is not null && !canDraw(family);

    /// <summary>Whether two font names are the same family's (DirectWrite compares ignoring case).</summary>
    /// <param name="a">A name.</param>
    /// <param name="b">Another.</param>
    /// <returns>Whether they match.</returns>
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
