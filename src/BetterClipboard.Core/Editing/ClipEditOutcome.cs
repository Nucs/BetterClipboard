using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Editing;

/// <summary>An edit to save (<see cref="Services.ClipHistoryService.SaveEditAsync"/>).</summary>
/// <param name="Capture">
/// The edited content as a capture: its formats (<see cref="ClipEdits.TextFormats"/> or <see cref="ClipEdits.FileFormats"/>),
/// the save time, <see cref="ClipOrigin.Edited"/>, and the original card's source app and title, which a new card keeps.
/// </param>
/// <param name="EntryId">
/// The stored card that was edited, or <see langword="null"/> for a card that is not stored (an archived prompt, a live shell
/// command, an Everything pick), whose edit always becomes a new card.
/// </param>
/// <param name="AsCopy">
/// Save as a new card even where the card could change in place (the editor's Save as copy). A card that must not change in
/// place (<see cref="ClipEdits.MustSaveAsCopy"/>) becomes a new card whatever this says.
/// </param>
public sealed record ClipEditRequest(ClipCapture Capture, long? EntryId, bool AsCopy);

/// <summary>What saving an edit did.</summary>
public enum ClipEditOutcomeKind
{
    /// <summary>The card's text was replaced where it is: its place, pin and groups kept, marked as edited.</summary>
    InPlace,

    /// <summary>
    /// The edited text was another card's already (a content hash is unique): that card holds it now, with the edited
    /// card's pin and groups added, and the edited card is gone.
    /// </summary>
    Merged,

    /// <summary>The edit was stored as a new card, or moved up the card that held exactly that text already.</summary>
    Copied,

    /// <summary>The text is the one the card holds: nothing was written.</summary>
    Unchanged,

    /// <summary>Refused: the text is forgotten forever (Settings › Privacy › Forgotten forever).</summary>
    Forgotten,

    /// <summary>Refused: larger than the largest item the settings allow.</summary>
    TooLarge,

    /// <summary>Refused: nothing but white space (an empty card is not kept, CLAUDE.md §2.3).</summary>
    Empty,

    /// <summary>Refused: not content the history can store (no text, no files).</summary>
    NotStorable,
}

/// <summary>The result of <see cref="Services.ClipHistoryService.SaveEditAsync"/>.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Entry">The card that holds the edit now (for the saved kinds), or <see langword="null"/>.</param>
/// <param name="RemovedId">The card a merge removed (the edited one), or <see langword="null"/>.</param>
public sealed record ClipEditOutcome(ClipEditOutcomeKind Kind, ClipEntry? Entry = null, long? RemovedId = null)
{
    /// <summary>Whether the edit is in the history now (saved, or already there).</summary>
    public bool Saved => Kind is ClipEditOutcomeKind.InPlace or ClipEditOutcomeKind.Merged or ClipEditOutcomeKind.Copied or ClipEditOutcomeKind.Unchanged;
}
