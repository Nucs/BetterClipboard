using BetterClipboard.Core.Editing;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// What a card knows about the panel's editor (Edit, F2; ClipboardFlyout.Edit.cs, CLAUDE.md §2.71): whether its text can
/// be edited, the key an unsaved edit of it is kept under, and whether such an edit is waiting.
/// </summary>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// Whether the editor can open this card: text, links, colors, paths, formatted text that carries plain text, and file
    /// lists (<see cref="ClipEdits.CanEdit"/>, the owner's choice of 2026-11-27). The cards of the prompt, shell and
    /// Everything tabs qualify by their stand-in entries (text, or one file). Never a picture, and never formatted content
    /// without text.
    /// </summary>
    public bool CanEdit => ClipEdits.CanEdit(Entry);

    /// <summary>
    /// The key an unsaved edit of this card is kept under (<see cref="EditDrafts"/>): a stored entry by its id; an archived
    /// prompt, a shell command and an Everything pick by their content, since the cards that show them are made anew at every
    /// load and their ids mean nothing afterwards.
    /// </summary>
    /// <remarks>
    /// A stored entry's key follows the entry, whatever its text becomes; the others follow their text: once a prompt is
    /// sent again or a command typed again, the same key finds the draft.
    /// </remarks>
    public string EditKey => Prompt is { } prompt ? EditDrafts.PromptKey(prompt.Agent, prompt.TextHash)
        : Command is { } command ? EditDrafts.CommandKey(command.Shell, command.ContentHash)
        : Pick is { } pick ? EditDrafts.PickKey(pick.FilesHash)
        : EditDrafts.EntryKey(Id);

    /// <summary>
    /// Whether an edit of this card was left unsaved (the owner's "Keep the draft"): the card shows a mark, and Edit brings
    /// the changes back. Set by the panel when the card's row is prepared and whenever the drafts change
    /// (<see cref="AppController.EditDraftsChanged"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DraftVisibility))]
    public partial bool HasDraft { get; set; }

    /// <summary>The card's draft mark (a page with a pencil): shown while <see cref="HasDraft"/>.</summary>
    public Visibility DraftVisibility => HasDraft ? Visibility.Visible : Visibility.Collapsed;
}
