using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// What a card shows of itself and where (Settings › Panel › What cards show, CLAUDE.md §2.87; issue #20): the user's choice,
/// the lines of words above and below the content, and the look the card template binds.
/// </summary>
/// <remarks>
/// <para>
/// Only what is drawn changes. A card's name for screen readers (<see cref="AutomationName"/>), its menu, its keys and what it
/// pastes never depend on the parts.
/// </para>
/// <para>
/// <b>At rest and under the mouse.</b> What waits for the user to come to the card shows while the card is held
/// (<see cref="SetHeld"/>): the panel says which card that is, one at a time. Both sets of lines are worded together, so that
/// coming to a card costs no more than showing the other one, and nothing at all while no part waits.
/// </para>
/// </remarks>
public sealed partial class ClipItemViewModel
{
    /// <summary>
    /// How every card made from now on is arranged (<see cref="Core.Settings.AppSettings.CardArrangement"/>): set by the panel when it
    /// is made and whenever the setting changes (<see cref="FlyoutViewModel.ApplyCardArrangement"/>), which also tells the cards
    /// that exist already. UI thread only, like every card; shared for the reason <see cref="DefaultCardLines"/> gives.
    /// </summary>
    public static CardArrangement DefaultArrangement { get; set; } = CardArrangement.AsShipped;

    /// <summary>This card's arrangement: <see cref="DefaultArrangement"/> when the card was made, then whatever <see cref="ApplyArrangement"/> sets.</summary>
    private CardArrangement arrangement = DefaultArrangement;

    /// <summary>The lines on a card nobody is on.</summary>
    private CardLines restLines = Core.Presentation.CardLines.None;

    /// <summary>The lines while the user is on the card: the same object while nothing waits for that.</summary>
    private CardLines heldLines = Core.Presentation.CardLines.None;

    /// <summary>Whether the user is on the card (<see cref="SetHeld"/>).</summary>
    private bool isHeld;

    /// <summary>
    /// Whether the constructor has filled the card. Until then a property that changes works no look out: the others it would
    /// read are not there yet.
    /// </summary>
    private bool isBuilt;

    /// <summary>
    /// The card's lines of words, above and below its content, each split around the title when it is in it (the card template
    /// draws the parts as runs of one text block through Views.CaptionInlines): without what the user hides, and without what
    /// waits for the mouse until it comes. Worded again on every flyout show (the time), and when the entry changes
    /// (<see cref="Update"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Caption))]
    public partial CardLines Lines { get; private set; } = Core.Presentation.CardLines.None;

    /// <summary>
    /// What the card draws and where (<see cref="CardLook"/>): the card template binds every element's visibility to it, and the
    /// card panel places them by it. Worked out again whenever something it depends on changes (<see cref="RefreshLook"/>).
    /// </summary>
    [ObservableProperty]
    public partial CardLook Look { get; private set; } = CardLook.For(default);

    /// <summary>
    /// Arranges this card another way from now on (the setting changed): its lines are worded again and its look follows, also
    /// while the panel shows. Nothing happens for the arrangement the card has.
    /// </summary>
    /// <param name="wanted">The arrangement (<see cref="Core.Settings.AppSettings.CardArrangement"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="wanted"/> is <see langword="null"/>.</exception>
    public void ApplyArrangement(CardArrangement wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (arrangement != wanted)
        {
            arrangement = wanted;
            RefreshLines();
        }
    }

    /// <summary>
    /// The user came to the card, with the mouse or the arrow keys, or left it: what waits for that (the circles <i>On hover</i>)
    /// shows inside the card meanwhile. Nothing changes on a card where nothing waits.
    /// </summary>
    /// <param name="held">Whether the user is on the card.</param>
    public void SetHeld(bool held)
    {
        if (isHeld != held)
        {
            isHeld = held;
            ShowLines();
        }
    }

    /// <summary>
    /// Words the card's lines for now, at rest and under the mouse, and shows the ones that apply: "Source · 5 min ago · extra",
    /// each piece on the line its part stands on, with the card's own title (<see cref="ClipEntry.Title"/>) where it goes and the
    /// source or instead of it (CLAUDE.md §2.73).
    /// </summary>
    private void RefreshLines()
    {
        var pieces = Pieces();
        restLines = CardCaption.Compose(Entry.Title, pieces, arrangement);
        heldLines = arrangement.Places.AnyOnHover ? CardCaption.Compose(Entry.Title, pieces, arrangement, held: true) : restLines;
        ShowLines();
    }

    /// <summary>Shows the lines for whether the user is on the card, and the look that goes with them.</summary>
    private void ShowLines()
    {
        Lines = isHeld ? heldLines : restLines;

        // Also when these lines read the same: an icon or the content may come or go alone, and what the other lines hold
        // decides which icons keep room (CardLayout).
        RefreshLook();
    }

    /// <summary>Works <see cref="Look"/> out from what the card holds now; the generated setter announces only a look that changed.</summary>
    private void RefreshLook()
    {
        if (isBuilt)
        {
            var facts = new CardFacts(Kind, HasDraft, GroupBadges.Length > 0, IsPinned, IsCutOff);
            Look = CardLook.For(CardLayout.For(facts, arrangement, LineFacts.Of(restLines), LineFacts.Of(heldLines), isHeld));
        }
    }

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
    /// The pieces of the card's lines, every one of them, worded for now: a command's, a prompt's or a pick's own, else the
    /// entry's (<see cref="CaptionPieces"/>).
    /// </summary>
    /// <returns>The pieces, in the order they ship in.</returns>
    private IReadOnlyList<CaptionPiece> Pieces()
    {
        var now = DateTimeOffset.UtcNow;
        return Command is { } command ? CaptionPieces.ForCommand(command, now)
            : Prompt is { } prompt ? CaptionPieces.ForPrompt(prompt, now)
            : Pick is { } pick ? CaptionPieces.ForPick(pick, now)
            : CaptionPieces.ForEntry(Entry, newerTime, now);
    }
}
