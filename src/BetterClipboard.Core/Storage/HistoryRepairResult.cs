namespace BetterClipboard.Core.Storage;

/// <summary>
/// What a repair of the history saved and what it could not (<see cref="ClipStore.Repair"/>): counts only, never content, for
/// the message to the user and the log.
/// </summary>
/// <param name="Whole">History entries brought over with everything they had.</param>
/// <param name="Reduced">
/// Entries whose content was saved while something about them was not: the title, the source app or the thumbnail of an entry
/// whose own row was damaged, or a second format next to the one that was saved.
/// </param>
/// <param name="Lost">Entries that are known to have been there and of which nothing could be read.</param>
/// <param name="Prompts">Archived prompts brought over.</param>
/// <param name="PromptsLost">Archived prompts that could not be read.</param>
/// <param name="LostIsMinimum">Whether more may be lost than the two counts say: the damage took the lists that name every item too.</param>
/// <param name="ListsIncomplete">
/// Whether some rows of the smaller lists may be missing (groups, the "Forget forever" list, deleted items, integration state).
/// </param>
/// <param name="DamagedPath">Where the damaged database was set aside, complete with its working files. Never deleted by the app.</param>
/// <param name="Duration">How long the repair took.</param>
public sealed record HistoryRepairResult(
    long Whole,
    long Reduced,
    long Lost,
    long Prompts,
    long PromptsLost,
    bool LostIsMinimum,
    bool ListsIncomplete,
    string DamagedPath,
    TimeSpan Duration)
{
    /// <summary>History entries the repaired history holds.</summary>
    public long Saved => Whole + Reduced;

    /// <summary>The counts as one content-free line for the log.</summary>
    /// <returns>E.g. <c>398 of 400 entries whole, 2 without some of their details, 0 lost; …</c>.</returns>
    public string Describe() =>
        $"{Whole:N0} of {Saved + Lost:N0} entries whole, {Reduced:N0} without some of their details, {(LostIsMinimum ? "at least " : string.Empty)}{Lost:N0} lost; " +
        $"{Prompts:N0} archived prompts, {PromptsLost:N0} lost; the smaller lists {(ListsIncomplete ? "may miss some rows" : "are complete")}; {Duration.TotalSeconds:N1} s";
}
