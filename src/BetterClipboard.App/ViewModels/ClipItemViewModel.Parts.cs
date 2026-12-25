using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Which of its parts a card shows (Settings › Panel › What cards show, CLAUDE.md §2.87; issue #20): the user's choice, the first
/// line without the hidden pieces, and the look the card template binds.
/// </summary>
/// <remarks>
/// Only what is drawn changes. A card's name for screen readers (<see cref="AutomationName"/>), its menu, its keys and what it
/// pastes never depend on the parts.
/// </remarks>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// The parts every card made from now on shows (<see cref="Core.Settings.AppSettings.HiddenCardParts"/>): set by the panel
    /// when it is made and whenever the setting changes (<see cref="FlyoutViewModel.ApplyCardParts"/>), which also tells the
    /// cards that exist already. UI thread only, like every card; shared for the reason <see cref="DefaultCardLines"/> gives.
    /// </summary>
    public static CardPartSet DefaultParts { get; set; } = CardPartSet.Everything;

    /// <summary>This card's parts: <see cref="DefaultParts"/> when the card was made, then whatever <see cref="ApplyParts"/> sets.</summary>
    private CardPartSet parts = DefaultParts;

    /// <summary>
    /// Whether the constructor has filled the card. Until then a property that changes works no look out: the others it would
    /// read are not there yet.
    /// </summary>
    private bool isBuilt;

    /// <summary>
    /// What the card draws and where (<see cref="CardLook"/>): the card template binds every element's visibility and cell to it.
    /// Worked out again whenever something it depends on changes (<see cref="RefreshLook"/>).
    /// </summary>
    [ObservableProperty]
    public partial CardLook Look { get; private set; } = CardLook.For(default);

    /// <summary>
    /// Shows other parts on this card from now on (the setting changed): its first line is worded again without the hidden
    /// pieces and its look follows, also while the panel shows. Nothing happens for the parts the card has.
    /// </summary>
    /// <param name="shown">The parts (<see cref="Core.Settings.AppSettings.CardPartsShown"/>).</param>
    public void ApplyParts(CardPartSet shown)
    {
        if (parts == shown)
        {
            return;
        }

        parts = shown;
        Line = BuildCaption();

        // The line may read the same (only an icon or the content was hidden), which raises nothing.
        RefreshLook();
    }

    /// <summary>Works <see cref="Look"/> out from what the card holds now; the generated setter announces only a look that changed.</summary>
    private void RefreshLook()
    {
        if (isBuilt)
        {
            var facts = new CardFacts(Kind, Line.HasWords, Line.SecondLine.Length > 0, HasDraft, GroupBadges.Length > 0, IsPinned, IsCutOff);
            Look = CardLook.For(CardLayout.For(facts, parts));
        }
    }

    /// <summary>The first line changed: words may have come or gone, and with them the line itself.</summary>
    /// <param name="value">The new line.</param>
    partial void OnLineChanged(CaptionLine value) => RefreshLook();

    /// <summary>The pin came or went.</summary>
    /// <param name="value">Whether the card is pinned.</param>
    partial void OnIsPinnedChanged(bool value) => RefreshLook();

    /// <summary>The card joined or left a group.</summary>
    /// <param name="value">The group icons.</param>
    partial void OnGroupBadgesChanged(string value) => RefreshLook();

    /// <summary>An edit was left unsaved, or saved or thrown away.</summary>
    /// <param name="value">Whether a draft waits.</param>
    partial void OnHasDraftChanged(bool value) => RefreshLook();

    /// <summary>The card started or stopped showing less than its text: the dotted line and the eye come or go.</summary>
    /// <param name="value">Whether text is cut off.</param>
    partial void OnIsCutOffChanged(bool value) => RefreshLook();

    /// <summary>
    /// The look changed: a picture that shows now, on a card that was on screen without it, is read at last
    /// (<see cref="EnsureThumbnail"/>).
    /// </summary>
    /// <param name="value">The new look.</param>
    partial void OnLookChanged(CardLook value)
    {
        if (thumbnailWanted)
        {
            EnsureThumbnail();
        }
    }

    /// <summary>
    /// The pieces of the card's first line, every one of them, worded for now: a command's, a prompt's or a pick's own, else the
    /// entry's (<see cref="CaptionPieces"/>).
    /// </summary>
    /// <returns>The pieces, in the line's order.</returns>
    private IReadOnlyList<CaptionPiece> Pieces()
    {
        var now = DateTimeOffset.UtcNow;
        return Command is { } command ? CaptionPieces.ForCommand(command, now)
            : Prompt is { } prompt ? CaptionPieces.ForPrompt(prompt, now)
            : Pick is { } pick ? CaptionPieces.ForPick(pick, now)
            : CaptionPieces.ForEntry(Entry, newerTime, now);
    }

    /// <summary>
    /// Builds the card's first line with the card's own title (<see cref="ClipEntry.Title"/>) and without the parts the user
    /// hides: "Source · 5 min ago · extra", the title at its start, at its end or on a line of its own, with the source or
    /// instead of it (CLAUDE.md §2.73).
    /// </summary>
    /// <returns>The line, split around its title, and the second line's title.</returns>
    private CaptionLine BuildCaption() => CardCaption.Compose(Entry.Title, Pieces(), parts);
}
