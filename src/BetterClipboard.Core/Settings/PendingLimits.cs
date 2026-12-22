using System.Globalization;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// The limits changed in the open Settings window that delete something as soon as they apply (CLAUDE.md §2.60): held back
/// until the window closes, then applied in one change.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Until 2026-12-22 every step of a limit's box applied at once, and what a limit deletes is gone for good. One
/// notch of the mouse wheel over <em>Maximum items</em> (0 = unlimited) made it 100 and deleted 300 of 400 items, with no
/// question and nothing to undo. The owner's rule: "it must happen after settings close". Until then a number can be tried,
/// read (Settings says what it will delete) and put back; and a crash with Settings open deletes nothing.
/// </para>
/// <para>
/// <see langword="null"/> means "not changed". Only limits that delete are here: the largest item and the screenshot
/// catch-ups decide about copies to come and apply at once, and temporary pictures go at a start.
/// </para>
/// </remarks>
public sealed record PendingLimits
{
    /// <summary>Nothing changed.</summary>
    public static PendingLimits None { get; } = new();

    /// <summary>The new <see cref="AppSettings.MaxItems"/>.</summary>
    public int? MaxItems { get; init; }

    /// <summary>The new <see cref="AppSettings.RetentionDays"/>.</summary>
    public int? RetentionDays { get; init; }

    /// <summary>The new <see cref="AppSettings.MaxTotalSizeMB"/>.</summary>
    public int? MaxTotalSizeMB { get; init; }

    /// <summary>The new <see cref="AppSettings.MaxKeptCmdCommands"/>.</summary>
    public int? MaxKeptCmdCommands { get; init; }

    /// <summary>The new <see cref="AppSettings.MaxHiddenCmdCommands"/>.</summary>
    public int? MaxHiddenCmdCommands { get; init; }

    /// <summary>The new <see cref="AppSettings.MaxHiddenPowerShellCommands"/>.</summary>
    public int? MaxHiddenPowerShellCommands { get; init; }

    /// <summary>The new <see cref="AppSettings.MaxHiddenEverythingPicks"/>.</summary>
    public int? MaxHiddenEverythingPicks { get; init; }

    /// <summary>Whether there is nothing to apply.</summary>
    public bool IsEmpty => this == None;

    /// <summary>
    /// The same changes without the ones that are none: a number put back to what the settings say is no change, and Settings
    /// must stop announcing it.
    /// </summary>
    /// <param name="saved">The settings in effect.</param>
    /// <returns>The changes that differ from <paramref name="saved"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="saved"/> is <see langword="null"/>.</exception>
    public PendingLimits Against(AppSettings saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return new PendingLimits
        {
            MaxItems = MaxItems == saved.MaxItems ? null : MaxItems,
            RetentionDays = RetentionDays == saved.RetentionDays ? null : RetentionDays,
            MaxTotalSizeMB = MaxTotalSizeMB == saved.MaxTotalSizeMB ? null : MaxTotalSizeMB,
            MaxKeptCmdCommands = MaxKeptCmdCommands == saved.MaxKeptCmdCommands ? null : MaxKeptCmdCommands,
            MaxHiddenCmdCommands = MaxHiddenCmdCommands == saved.MaxHiddenCmdCommands ? null : MaxHiddenCmdCommands,
            MaxHiddenPowerShellCommands = MaxHiddenPowerShellCommands == saved.MaxHiddenPowerShellCommands ? null : MaxHiddenPowerShellCommands,
            MaxHiddenEverythingPicks = MaxHiddenEverythingPicks == saved.MaxHiddenEverythingPicks ? null : MaxHiddenEverythingPicks,
        };
    }

    /// <summary>Puts the changes onto the settings; everything else stays as it is there.</summary>
    /// <param name="settings">The settings in effect when Settings closed.</param>
    /// <returns>The settings with the new limits.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is <see langword="null"/>.</exception>
    public AppSettings ApplyTo(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings with
        {
            MaxItems = MaxItems ?? settings.MaxItems,
            RetentionDays = RetentionDays ?? settings.RetentionDays,
            MaxTotalSizeMB = MaxTotalSizeMB ?? settings.MaxTotalSizeMB,
            MaxKeptCmdCommands = MaxKeptCmdCommands ?? settings.MaxKeptCmdCommands,
            MaxHiddenCmdCommands = MaxHiddenCmdCommands ?? settings.MaxHiddenCmdCommands,
            MaxHiddenPowerShellCommands = MaxHiddenPowerShellCommands ?? settings.MaxHiddenPowerShellCommands,
            MaxHiddenEverythingPicks = MaxHiddenEverythingPicks ?? settings.MaxHiddenEverythingPicks,
        };
    }

    /// <summary>
    /// The changes for the log, in English: what each limit was and is, so that "where did my items go" has an answer.
    /// </summary>
    /// <param name="saved">The settings before the changes.</param>
    /// <returns>E.g. <c>maximum items 0 to 500, days 0 to 30 (0 = unlimited)</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="saved"/> is <see langword="null"/>.</exception>
    public string Describe(AppSettings saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var changes = new List<string>();
        void Note(string name, int? next, int before)
        {
            if (next is { } value)
            {
                changes.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {before} to {value}"));
            }
        }

        Note("maximum items", MaxItems, saved.MaxItems);
        Note("days", RetentionDays, saved.RetentionDays);
        Note("size budget in MB", MaxTotalSizeMB, saved.MaxTotalSizeMB);
        Note("kept Cmd commands", MaxKeptCmdCommands, saved.MaxKeptCmdCommands);
        Note("hidden Cmd commands", MaxHiddenCmdCommands, saved.MaxHiddenCmdCommands);
        Note("hidden Pwsh commands", MaxHiddenPowerShellCommands, saved.MaxHiddenPowerShellCommands);
        Note("hidden Everything files", MaxHiddenEverythingPicks, saved.MaxHiddenEverythingPicks);
        return changes.Count == 0 ? "nothing" : string.Join(", ", changes) + " (0 = unlimited)";
    }
}
