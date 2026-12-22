using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Settings › Panel › What cards show (CLAUDE.md §2.87; issue #20): a box for every part of a card in three groups, and sample
/// cards above them that show the choice at once (the owner's "Boxes + sample cards", 2026-12-22).
/// </summary>
/// <remarks>
/// The samples are cards like the panel's (<see cref="ClipItemViewModel"/>), so what a box does to them is what it does to every
/// card: the same rules lay both out. They follow the cards' font and Card titles' <i>Bold titles</i> too.
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>The groups with their boxes, made at their first use (<see cref="CardPartGroups"/>).</summary>
    private CardPartGroupViewModel[]? cardPartGroups;

    /// <summary>The sample cards, made at their first use (<see cref="CardSampleCards"/>).</summary>
    private ClipItemViewModel[]? cardSampleCards;

    /// <summary>The three groups of boxes, from left to right.</summary>
    public IReadOnlyList<CardPartGroupViewModel> CardPartGroups => cardPartGroups ??= CardParts.Groups
        .Select(group => new CardPartGroupViewModel(group, SetCardPartShown, SetCardPartGroupShown))
        .ToArray();

    /// <summary>The left column: where the copy came from and when. A property of its own: x:Bind cannot index this kind of list.</summary>
    public CardPartGroupViewModel FirstLineParts => CardPartGroups[(int)CardPartGroup.FirstLine];

    /// <summary>The middle column: what the user put on the card.</summary>
    public CardPartGroupViewModel AddedParts => CardPartGroups[(int)CardPartGroup.Added];

    /// <summary>The right column: the copied content and what lies on it.</summary>
    public CardPartGroupViewModel ContentParts => CardPartGroups[(int)CardPartGroup.Content];

    /// <summary>The sample cards, in <see cref="CardSamples"/>'s order: one of every kind the panel lists.</summary>
    public IReadOnlyList<ClipItemViewModel> CardSampleCards => cardSampleCards ??= CardSamples.All(DateTimeOffset.UtcNow).Select(SampleCard).ToArray();

    /// <summary>
    /// Draws the sample cards in the cards' font of now (UI thread; <see cref="AppController.CopiedTextFontsChanged"/>): a font
    /// picked further down the page shows on them as it does on the panel's cards.
    /// </summary>
    public void RefreshCardSampleFonts()
    {
        var font = ClipItemViewModel.UseCardFont(controller.CopiedTextFonts);
        foreach (var card in CardSampleCards)
        {
            card.ApplyCardFont(font);
        }
    }

    /// <summary>
    /// Copies a snapshot's hidden parts into the boxes and onto the sample cards, saving nothing (called by <see cref="Load"/>,
    /// and at once after the user's own change, so the group's box and its parts never show two different things).
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void LoadCardParts(AppSettings settings)
    {
        var shown = settings.CardPartsShown;
        foreach (var group in CardPartGroups)
        {
            group.Assign(shown);
        }

        foreach (var card in CardSampleCards)
        {
            card.ApplyParts(shown);
            card.ApplyTitlesBold(settings.BoldCardTitles);
        }

        RefreshCardSampleFonts();
    }

    /// <summary>
    /// Persists one ticked or unticked part, keeping the others as stored; the controller then applies it to the panel, also
    /// while it shows (<c>ClipboardFlyout.ApplyCardParts</c>).
    /// </summary>
    /// <param name="part">The part.</param>
    /// <param name="shown">Whether cards show it.</param>
    private void SetCardPartShown(CardPart part, bool shown)
    {
        Update(s => s with { HiddenCardParts = CardParts.WithShown(s.HiddenCardParts, part, shown) });
        LoadCardParts(controller.Settings.Current);
    }

    /// <summary>Persists a whole group shown or hidden, keeping the other groups as stored.</summary>
    /// <param name="group">The group.</param>
    /// <param name="shown">Whether cards show its parts.</param>
    private void SetCardPartGroupShown(CardPartGroup group, bool shown)
    {
        Update(s => s with { HiddenCardParts = CardParts.WithShown(s.HiddenCardParts, group, shown) });
        LoadCardParts(controller.Settings.Current);
    }

    /// <summary>A sample as a card: a prompt and a command through the same makers their tabs use, the others as entries.</summary>
    /// <param name="sample">The sample.</param>
    /// <param name="index">Its place, which gives a prompt or a command a negative id of its own (the entries bring theirs).</param>
    /// <returns>The card, showing the sample's own number of lines.</returns>
    private static ClipItemViewModel SampleCard(CardSample sample, int index)
    {
        long id = -1 - index;
        var card = sample.Prompt is { } prompt ? ClipItemViewModel.ForPrompt(prompt, id)
            : sample.Command is { } command ? ClipItemViewModel.ForCommand(command, id)
            : new ClipItemViewModel(sample.Entry!, _ => Task.FromResult<byte[]?>(null), groupId => sample.Groups.FirstOrDefault(group => group.Id == groupId));
        card.ApplyCardLines(sample.Lines);
        card.HasDraft = sample.HasDraft;
        return card;
    }
}
