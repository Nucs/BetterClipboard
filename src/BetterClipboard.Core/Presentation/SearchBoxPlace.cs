namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Where the panel's search box is (Settings › Panel › Search box, CLAUDE.md §2.92): behind a magnifying glass until it is
/// needed, or always there. Asked for in issue #20 ("hide the search bar and open it by clicking on the magnifying glass icon");
/// the owner made it the default and both ways of opening a choice (2026-12-24: "Both configurable, In the header the default").
/// </summary>
/// <remarks>
/// Stored by name (<see cref="SearchBoxPlaces.Name"/>) and read leniently (<see cref="SearchBoxPlaces.Parse"/>), never written as
/// an enum, for <see cref="PanelButton"/>'s reason. Whatever it is, typing in the panel searches: the box opens by itself.
/// </remarks>
public enum SearchBoxPlace
{
    /// <summary>
    /// Behind the glass; opens in the header, in place of the name and the buttons, so no card moves. The buttons are away while
    /// it is open. The default.
    /// </summary>
    InHeader,

    /// <summary>Behind the glass; opens in a row of its own under the header, where the cards make room for it.</summary>
    UnderHeader,

    /// <summary>Always there, in its row under the header, without a glass: the panel of before the choice.</summary>
    Always,
}

/// <summary>Reading and writing <see cref="SearchBoxPlace"/> in the settings file.</summary>
public static class SearchBoxPlaces
{
    /// <summary>The place's name as the settings file stores it.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The member's name; the default's for a value that is no place.</returns>
    public static string Name(SearchBoxPlace place) => (Enum.IsDefined(place) ? place : SearchBoxPlace.InHeader).ToString();

    /// <summary>
    /// Reads a place's name, ignoring case and surrounding spaces. Names only: <see cref="Enum.TryParse{TEnum}(string, bool, out
    /// TEnum)"/> would also take numbers and lists, which this app never writes.
    /// </summary>
    /// <param name="name">The stored name; may be <see langword="null"/> or anything a hand-edited file holds.</param>
    /// <returns>The place; <see cref="SearchBoxPlace.InHeader"/> for a blank or unknown name (never an exception).</returns>
    public static SearchBoxPlace Parse(string? name) =>
        Enum.GetValues<SearchBoxPlace>().FirstOrDefault(place => string.Equals(place.ToString(), name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the header has a magnifying glass, which stands for the box while it is closed.</summary>
    /// <param name="place">The place.</param>
    /// <returns><see langword="true"/> unless the box is always there.</returns>
    public static bool HasGlass(SearchBoxPlace place) => place != SearchBoxPlace.Always;
}
