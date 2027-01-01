using System.Globalization;
using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// The lines the What's new window puts together from a version's numbers and dates (CLAUDE.md §2.96), in the language the window
/// shows. The version's own words come translated from <see cref="WhatsNewCatalog"/>.
/// </summary>
/// <remarks>
/// Every line is told its language, never takes the interface's by itself: the window can show English in a program that speaks another
/// one (<see cref="WhatsNewLanguage"/>).
/// </remarks>
public static class WhatsNewText
{
    /// <summary>The line beside a version's number at the top of its page: "Updated today · 4 new, 4 fixed".</summary>
    /// <param name="release">The version.</param>
    /// <param name="updatedToday">
    /// Whether this PC got the version today: that says more to its user than the day it was published, and it is all there is to
    /// say of a version whose day is not known yet.
    /// </param>
    /// <param name="language">The language the window shows.</param>
    /// <param name="culture">Windows' culture, for its month names while it belongs to <paramref name="language"/> (defaults to the current UI culture).</param>
    /// <returns>The line; only the counts for a version without a day that did not come today.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="release"/> or <paramref name="language"/> is <see langword="null"/>.</exception>
    public static string Info(WhatsNewRelease release, bool updatedToday, UiLanguage language, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(release);
        var pieces = new List<string>(2);
        if (updatedToday)
        {
            pieces.Add(UiText.Translate("Updated today", language));
        }
        else if (release.Date is { } date)
        {
            pieces.Add(Day(date, "d MMM yyyy", language, culture));
        }

        var counts = new List<string>(2);
        if (release.NewCount > 0)
        {
            counts.Add(UiText.Plural(CultureInfo.CurrentCulture, release.NewCount, $"{release.NewCount:N0} new", $"{release.NewCount:N0} new", language));
        }

        if (release.FixCount > 0)
        {
            counts.Add(UiText.Plural(CultureInfo.CurrentCulture, release.FixCount, $"{release.FixCount:N0} fixed", $"{release.FixCount:N0} fixed", language));
        }

        if (counts.Count > 0)
        {
            pieces.Add(UiText.JoinLine(UiText.Translate(", ", language), counts, language));
        }

        return UiText.JoinLine(" · ", pieces, language);
    }

    /// <summary>The short date at a version's right in the list: "today", "25 Dec", or with its year when that is another one.</summary>
    /// <param name="date">The day it was released.</param>
    /// <param name="updatedToday">Whether this PC got it today.</param>
    /// <param name="today">The day it is now.</param>
    /// <param name="language">The language the window shows.</param>
    /// <param name="culture">Windows' culture (see <see cref="Info"/>).</param>
    /// <returns>The date; empty when there is nothing to say.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is <see langword="null"/>.</exception>
    public static string RowDate(DateOnly? date, bool updatedToday, DateOnly today, UiLanguage language, CultureInfo? culture = null) =>
        updatedToday ? UiText.Translate("today", language)
        : date is { } day ? Day(day, day.Year == today.Year ? "d MMM" : "d MMM yyyy", language, culture)
        : string.Empty;

    /// <summary>The last line of a version's contents in the list: what stands under its stories ("3 more, 41 fixes").</summary>
    /// <param name="release">The version.</param>
    /// <param name="language">The language the window shows.</param>
    /// <returns>The line; empty for a version that has nothing but stories.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="release"/> or <paramref name="language"/> is <see langword="null"/>.</exception>
    public static string LastRow(WhatsNewRelease release, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(release);
        var parts = new List<string>(2);
        if (release.Also.Count > 0)
        {
            parts.Add(UiText.Plural(CultureInfo.CurrentCulture, release.Also.Count, $"{release.Also.Count:N0} more", $"{release.Also.Count:N0} more", language));
        }

        if (release.FixCount > 0)
        {
            parts.Add(UiText.Plural(CultureInfo.CurrentCulture, release.FixCount, $"{release.FixCount:N0} fix", $"{release.FixCount:N0} fixes", language));
        }

        return UiText.JoinLine(UiText.Translate(", ", language), parts, language);
    }

    /// <summary>The heading over a group of fixes.</summary>
    /// <param name="area">The group's area in the language of the window; empty when the version's notes named none.</param>
    /// <param name="language">The language the window shows.</param>
    /// <returns>"Fixed: Pasting", or "Fixed" alone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is <see langword="null"/>.</exception>
    public static string FixesHeading(string area, UiLanguage language) =>
        string.IsNullOrEmpty(area) ? UiText.Translate("Fixed", language) : UiText.Format($"Fixed: {area}", language);

    /// <summary>Words a day by one of the catalogs' date patterns, as every other date of the app (<c>UpdateText.ReleaseHeading</c>).</summary>
    /// <param name="day">The day.</param>
    /// <param name="pattern">The pattern in English: a catalog entry, since a Chinese date is "12月25日".</param>
    /// <param name="language">The language the date stands in.</param>
    /// <param name="culture">Windows' culture; <see langword="null"/> for the current UI culture.</param>
    /// <returns>The date.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is <see langword="null"/>.</exception>
    private static string Day(DateOnly day, string pattern, UiLanguage language, CultureInfo? culture)
    {
        var dates = UiText.DateCulture(culture ?? CultureInfo.CurrentUICulture, language);
        try
        {
            return day.ToString(UiText.Translate(pattern, language), dates);
        }
        catch (FormatException)
        {
            // A pattern .NET refuses is a translator's slip the tests catch; a window with an English date beats none.
            return day.ToString(pattern, dates);
        }
    }
}
