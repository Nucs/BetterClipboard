using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>One example beside an area's choices: a card under a few words that say what it is of (CLAUDE.md §2.87).</summary>
/// <param name="Caption">What the example is of (<see cref="CardSample.Caption"/>).</param>
/// <param name="Card">The card, held when the mouse is drawn on it.</param>
/// <param name="UnderMouse">Whether the mouse is drawn on it.</param>
public sealed record CardExampleViewModel(string Caption, ClipItemViewModel Card, bool UnderMouse);

/// <summary>
/// What can be done to one area of Settings › Panel's looks, or to several at once: Reset, Shuffle and Undo, and whether there is
/// anything to do (CLAUDE.md §2.87; the owner's "below each example have reset and shuffle and undo", 2026-12-24).
/// </summary>
/// <remarks>
/// The rules are <see cref="PanelAreas"/>' and <see cref="PanelLookHistory"/>'s; the settings are changed through the
/// constructor's callback. The buttons are always there and off while they would do nothing, so that nothing beside them moves.
/// UI thread only.
/// </remarks>
public sealed partial class LookAreaViewModel : ObservableObject, ISearchableItem
{
    /// <summary>What a button asks for.</summary>
    public enum Act
    {
        /// <summary>The areas as they ship.</summary>
        Reset,

        /// <summary>The areas rolled by chance.</summary>
        Shuffle,

        /// <summary>The last change in any of the areas taken back.</summary>
        Undo,
    }

    /// <summary>Called when a button is pressed: what it asks for, and the areas it acts on.</summary>
    private readonly Action<Act, IReadOnlyList<PanelArea>> act;

    /// <summary>Creates the buttons of some areas, all off until <see cref="Show"/>.</summary>
    /// <param name="name">What they act on, for screen readers, in the interface language: every area has the same three words.</param>
    /// <param name="areas">The areas they act on.</param>
    /// <param name="act">Called when one is pressed.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public LookAreaViewModel(string name, IReadOnlyList<PanelArea> areas, Action<Act, IReadOnlyList<PanelArea>> act)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(act);
        Areas = areas;
        this.act = act;
        bool many = areas.Count > 1;
        ResetText = many ? UiText.Translate("Reset all") : UiText.Translate("Reset");
        ShuffleText = many ? UiText.Translate("Shuffle all") : UiText.Translate("Shuffle");
        ShuffleVisibility = areas.All(PanelAreas.OfCards.Contains) ? Visibility.Visible : Visibility.Collapsed;
        ResetName = UiText.Format($"{name}: {ResetText}");
        ShuffleName = UiText.Format($"{name}: {ShuffleText}");
        UndoName = UiText.Format($"{name}: {UndoText}");
    }

    /// <summary>The areas the buttons act on.</summary>
    public IReadOnlyList<PanelArea> Areas { get; }

    /// <summary>The words on Reset.</summary>
    public string ResetText { get; }

    /// <summary>The words on Shuffle.</summary>
    public string ShuffleText { get; }

    /// <summary>The words on Undo.</summary>
    public string UndoText { get; } = UiText.Translate("Undo");

    /// <summary>Reset's name for screen readers, with the area.</summary>
    public string ResetName { get; }

    /// <summary>Shuffle's name for screen readers.</summary>
    public string ShuffleName { get; }

    /// <summary>Undo's name for screen readers.</summary>
    public string UndoName { get; }

    /// <summary>Whether there is a Shuffle: only for the areas of the cards (<see cref="PanelAreas.OfCards"/>).</summary>
    public Visibility ShuffleVisibility { get; }

    /// <summary>Whether any of the areas is not as it ships.</summary>
    [ObservableProperty]
    public partial bool CanReset { get; private set; }

    /// <summary>Whether anything was changed in any of the areas since the window opened, and not taken back.</summary>
    [ObservableProperty]
    public partial bool CanUndo { get; private set; }

    /// <summary>The examples beside the area's choices; empty for an area that shows small panels, and for several areas.</summary>
    public IReadOnlyList<CardExampleViewModel> Examples { get; init; } = [];

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => ShuffleVisibility == Visibility.Visible ? [ResetText, ShuffleText, UndoText] : [ResetText, UndoText];

    /// <summary>Turns the buttons on or off for the settings of now.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="history">What was changed since the window opened.</param>
    public void Show(AppSettings settings, PanelLookHistory history)
    {
        var shipped = new AppSettings();
        CanReset = Areas.Any(area => !PanelAreas.Same(settings, shipped, area));
        CanUndo = history.CanUndo([.. Areas]);
    }

    /// <summary>Reset was pressed.</summary>
    public void Reset() => act(Act.Reset, Areas);

    /// <summary>Shuffle was pressed.</summary>
    public void Shuffle() => act(Act.Shuffle, Areas);

    /// <summary>Undo was pressed.</summary>
    public void Undo() => act(Act.Undo, Areas);
}
