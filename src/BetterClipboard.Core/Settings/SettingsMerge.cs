using System.Collections.Frozen;
using System.Reflection;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// Puts the changes made on one settings snapshot onto another: what the user changed while BetterClipboard ran on the
/// defaults, because their own file could not be read, goes onto their own settings once it can
/// (<see cref="SettingsStore.TryAdoptUnreadFile"/>).
/// </summary>
/// <remarks>
/// <para>
/// Works on every settable member of <see cref="AppSettings"/> through reflection, so a new setting needs nothing here. A
/// member whose value did not change keeps the value of the settings the changes go onto.
/// </para>
/// <para>
/// A list of names (ignored apps, hidden tabs, …) is changed by what was added and removed, never replaced: while the
/// defaults ran, the list on screen lacked the user's own entries, and writing it over theirs would lose them. The two
/// lists whose order is their meaning are taken as they were left.
/// </para>
/// </remarks>
internal static class SettingsMerge
{
    /// <summary>
    /// Every member a snapshot is made of: public, readable and settable (the computed ones have no setter). The reset reads
    /// and sets settings by these too (<see cref="SettingsReset"/>).
    /// </summary>
    internal static readonly PropertyInfo[] Members =
        [.. typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p is { CanRead: true, CanWrite: true })];

    /// <summary>The lists that say an order, which "added" and "removed" cannot express.</summary>
    private static readonly FrozenSet<string> OrderLists =
        FrozenSet.ToFrozenSet([nameof(AppSettings.TabOrder), nameof(AppSettings.PanelButtonOrder)]);

    /// <summary>
    /// Returns <paramref name="onto"/> with every change that leads from <paramref name="before"/> to <paramref name="after"/>.
    /// </summary>
    /// <param name="before">The snapshot the changes were made on.</param>
    /// <param name="after">The snapshot with the changes.</param>
    /// <param name="onto">The snapshot that takes them; not changed itself.</param>
    /// <returns>A new snapshot; normalize it before use (<see cref="AppSettings.Normalize"/>), as a list may have outgrown its limits.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static AppSettings Apply(AppSettings before, AppSettings after, AppSettings onto)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(onto);
        var merged = onto with { };
        foreach (var member in Members)
        {
            object? old = member.GetValue(before);
            object? changed = member.GetValue(after);
            if (Same(old, changed))
            {
                continue;
            }

            // Reflection may set an init-only member; the copy is this method's own until it is returned.
            member.SetValue(
                merged,
                changed is IReadOnlyList<string> names && !OrderLists.Contains(member.Name)
                    ? MergeNames((IReadOnlyList<string>?)old ?? [], names, (IReadOnlyList<string>?)member.GetValue(onto) ?? [])
                    : changed);
        }

        return merged;
    }

    /// <summary>Whether two values of a member mean the same: lists and maps by their content, the rest by equality.</summary>
    /// <param name="left">One value.</param>
    /// <param name="right">The other value.</param>
    /// <returns><see langword="true"/> when nothing changed between them.</returns>
    internal static bool Same(object? left, object? right) => (left, right) switch
    {
        (IReadOnlyList<string> a, IReadOnlyList<string> b) => a.SequenceEqual(b, StringComparer.Ordinal),
        (IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
            a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out string? value) && value == pair.Value),
        _ => Equals(left, right),
    };

    /// <summary>Applies what was added to and removed from a list of names to another list, keeping that one's order.</summary>
    /// <param name="before">The list the change started from.</param>
    /// <param name="after">The list after it.</param>
    /// <param name="onto">The list that takes the change.</param>
    /// <returns>A new list; names are compared without regard to case, as every reader of these lists does.</returns>
    private static string[] MergeNames(IReadOnlyList<string> before, IReadOnlyList<string> after, IReadOnlyList<string> onto)
    {
        var removed = before.Except(after, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = after.Except(before, StringComparer.OrdinalIgnoreCase);
        return [.. onto.Where(name => !removed.Contains(name)).Concat(added).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
