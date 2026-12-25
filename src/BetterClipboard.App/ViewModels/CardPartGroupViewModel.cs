using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// One column of Settings › Panel › What cards show (CLAUDE.md §2.87): a group of card parts under a box that shows or hides all
/// of them at once, so issue #20's "hide the card header" is one click on <i>First line</i>.
/// </summary>
/// <remarks>
/// <para>
/// The group's box is ticked while all of its parts show, empty while none does, and shows a dash for a mix. The box has only
/// two states of its own (<c>IsThreeState</c> stays off): the dash is set here, and a click on it hides the whole group, the
/// next one shows it. A click therefore never leaves a mix behind.
/// </para>
/// <para>Settings' search finds the card by the group's name and by every part's (<see cref="ISearchableItem"/>).</para>
/// </remarks>
public sealed partial class CardPartGroupViewModel : ObservableObject, ISearchableItem
{
    /// <summary>Called when the user clicks the group's box: the group and whether its parts should show.</summary>
    private readonly Action<CardPartGroup, bool> shownChanged;

    /// <summary>Whether <see cref="Assign"/> is setting the box: its change is then no user's.</summary>
    private bool assigning;

    /// <summary>Creates a group with a box for each of its parts, all unticked until <see cref="Assign"/>.</summary>
    /// <param name="group">The group.</param>
    /// <param name="partChanged">Called when the user ticks or unticks one part's box.</param>
    /// <param name="shownChanged">Called when the user clicks the group's box: the group and whether its parts should show.</param>
    /// <exception cref="ArgumentNullException"><paramref name="partChanged"/> or <paramref name="shownChanged"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="group"/> has no label (<see cref="LabelOf"/>).</exception>
    public CardPartGroupViewModel(CardPartGroup group, Action<CardPart, bool> partChanged, Action<CardPartGroup, bool> shownChanged)
    {
        ArgumentNullException.ThrowIfNull(partChanged);
        ArgumentNullException.ThrowIfNull(shownChanged);
        Group = group;
        Label = LabelOf(group);
        this.shownChanged = shownChanged;
        Rows = CardParts.In(group).Select(part => new CardPartRowViewModel(part, partChanged)).ToArray();
    }

    /// <summary>The group.</summary>
    public CardPartGroup Group { get; }

    /// <summary>The group's name, in the interface language; also its box's name for screen readers.</summary>
    public string Label { get; }

    /// <summary>A box per part of the group, in Settings' order.</summary>
    /// <remarks>An array on purpose, like <see cref="SettingsViewModel.WorksWith"/>.</remarks>
    public IReadOnlyList<CardPartRowViewModel> Rows { get; }

    /// <summary>
    /// The group's box: ticked while all of its parts show, empty while none does, <see langword="null"/> (a dash) for a mix. The
    /// user's change is saved through the callback.
    /// </summary>
    [ObservableProperty]
    public partial bool? IsShown { get; set; } = false;

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => [Label, .. Rows.Select(row => row.Label)];

    /// <summary>A group's name in Settings.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The name, in the interface language.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="group"/> is no member Settings knows.</exception>
    public static string LabelOf(CardPartGroup group) => group switch
    {
        CardPartGroup.FirstLine => UiText.Translate("First line"),
        CardPartGroup.Added => UiText.Translate("What you added"),
        CardPartGroup.Content => UiText.Translate("Content"),
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "No label for it."),
    };

    /// <summary>Shows what is saved in the group's box and in each part's, without reporting it.</summary>
    /// <param name="shown">The parts cards show.</param>
    public void Assign(CardPartSet shown)
    {
        assigning = true;
        try
        {
            IsShown = CardParts.StateOf(shown, Group);
        }
        finally
        {
            assigning = false;
        }

        foreach (var row in Rows)
        {
            row.Assign(shown.Shows(row.Part));
        }
    }

    /// <summary>The user clicked the group's box: reports it, so Settings saves every part of the group as the box says.</summary>
    /// <param name="value">Whether the group should show; <see langword="null"/> never comes from a click.</param>
    partial void OnIsShownChanged(bool? value)
    {
        if (!assigning && value is { } shown)
        {
            shownChanged(Group, shown);
        }
    }
}
