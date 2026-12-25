using BetterClipboard.App.Controls;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// A row of Settings' side menu, a section's title or a setting's (CLAUDE.md §2.93), as the menu draws it. The window sets it from
/// <see cref="SettingsMenu"/>, which holds the rules; nothing here decides anything.
/// </summary>
public abstract partial class SettingsMenuEntryViewModel : ObservableObject
{
    /// <summary>Creates a row.</summary>
    /// <param name="place">What it goes to.</param>
    /// <param name="title">Its text: the title on the page, in the interface language.</param>
    protected SettingsMenuEntryViewModel(SettingsPlace place, string title)
    {
        Place = place;
        Title = title;
    }

    /// <summary>The section or setting this row goes to.</summary>
    public SettingsPlace Place { get; }

    /// <summary>The title, the same as on the page.</summary>
    public string Title { get; }

    /// <summary>Whether the page shows this place now.</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    /// <summary>Whether the row is there at all: a search leaves only what it found.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; } = true;

    /// <summary>What the place asks the user to look at; for a section, the most serious of its settings'.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMark), nameof(MarkStyle), nameof(DotStyle), nameof(Tip))]
    public partial SettingsMark Mark { get; set; }

    /// <summary>
    /// The mark in words: what the setting's own card says about it, so the menu needs no texts of its own and never says less than
    /// the card. Empty without a mark.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tip))]
    public partial string MarkText { get; set; } = string.Empty;

    /// <summary>Where the words of a search stand in the title, with the color that marks them; <see langword="null"/> without a search.</summary>
    [ObservableProperty]
    public partial SearchHighlight? Found { get; set; }

    /// <summary>Whether the row has a mark to draw.</summary>
    public bool HasMark => Mark != SettingsMark.None;

    /// <summary>
    /// The mark's look: WinUI's dot for something that waits, an exclamation mark for something that will be lost, a cross for
    /// something that does not work (App.xaml's own styles of the same badge). <see langword="null"/> without a mark.
    /// </summary>
    public Style? MarkStyle => Mark switch
    {
        // Whole styles: their colors are theme resources, which resolve in the window's own theme (CLAUDE.md, Conventions).
        SettingsMark.Attention => (Style)Application.Current.Resources["AttentionDotInfoBadgeStyle"],
        SettingsMark.Caution => (Style)Application.Current.Resources["CautionMarkStyle"],
        SettingsMark.Critical => (Style)Application.Current.Resources["CriticalMarkStyle"],
        _ => null,
    };

    /// <summary>The mark as a plain dot in the same color, for the strip of icons, where it stands on the icon. <see langword="null"/> without a mark.</summary>
    public Style? DotStyle => Mark switch
    {
        SettingsMark.Attention => (Style)Application.Current.Resources["AttentionDotInfoBadgeStyle"],
        SettingsMark.Caution => (Style)Application.Current.Resources["CautionDotInfoBadgeStyle"],
        SettingsMark.Critical => (Style)Application.Current.Resources["CriticalDotInfoBadgeStyle"],
        _ => null,
    };

    /// <summary>The row's tooltip: what its mark means, or <see langword="null"/> for none (a title that shows needs none).</summary>
    public virtual string? Tip => HasMark && MarkText.Length > 0 ? MarkText : null;
}

/// <summary>A setting's row, listed under its section while that is open.</summary>
public sealed partial class SettingsMenuSettingViewModel : SettingsMenuEntryViewModel
{
    /// <summary>Creates a setting's row.</summary>
    /// <param name="place">The setting.</param>
    /// <param name="title">The title of its card.</param>
    public SettingsMenuSettingViewModel(SettingsPlace place, string title)
        : base(place, title)
    {
    }
}

/// <summary>A section's row with the rows of its settings.</summary>
public sealed partial class SettingsMenuSectionViewModel : SettingsMenuEntryViewModel
{
    /// <summary>Creates a section's row.</summary>
    /// <param name="place">The section.</param>
    /// <param name="title">Its title on the page.</param>
    /// <param name="glyph">Its icon, a Segoe Fluent Icons character.</param>
    /// <param name="settings">Its settings' rows, in page order.</param>
    public SettingsMenuSectionViewModel(SettingsPlace place, string title, string glyph, IReadOnlyList<SettingsMenuSettingViewModel> settings)
        : base(place, title)
    {
        Glyph = glyph;
        Key = SettingsMenu.KeyOf(place.Section);
        Settings = settings;
    }

    /// <summary>The section's icon.</summary>
    public string Glyph { get; }

    /// <summary>The digit key that goes here, printed beside the title; empty from the eleventh section on.</summary>
    public string Key { get; }

    /// <summary>The settings' rows, in page order, the ones a search hides included.</summary>
    public IReadOnlyList<SettingsMenuSettingViewModel> Settings { get; }

    /// <summary>
    /// Whether the settings are listed under the title. The arrow writes it too (a two-way binding);
    /// <see cref="OpenChanged"/> tells the window, which asks <see cref="SettingsMenu"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListsSettings), nameof(ArrowGlyph))]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether the menu is a strip of icons now, in a narrow window: the title, its key and its settings do not show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWide), nameof(ListsSettings), nameof(ShowsKey), nameof(HasWideMark), nameof(HasCompactMark), nameof(Tip))]
    public partial bool IsCompact { get; set; }

    /// <summary>Whether the title shows beside the icon.</summary>
    public bool IsWide => !IsCompact;

    /// <summary>Whether the settings' rows show.</summary>
    public bool ListsSettings => IsOpen && IsWide;

    /// <summary>The arrow's icon: down over the listed settings, right while they are folded.</summary>
    public string ArrowGlyph => IsOpen ? "\uE70D" : "\uE76C";

    /// <summary>Whether the digit shows beside the title.</summary>
    public bool ShowsKey => IsWide && Key.Length > 0;

    /// <summary>Whether the mark stands at the end of the title.</summary>
    public bool HasWideMark => HasMark && IsWide;

    /// <summary>Whether the mark stands on the icon's corner instead: the strip has no other place for it.</summary>
    public bool HasCompactMark => HasMark && IsCompact;

    /// <summary>What a screen reader calls the arrow; "expanded" and "collapsed" it adds by itself.</summary>
    public string ArrowName => UiText.Format($"Settings in {Title}");

    /// <summary>In the strip, the title the icon stands for, and under it what its mark means; beside its title only the latter.</summary>
    public override string? Tip => IsWide ? base.Tip : base.Tip is { } mark ? $"{Title}\n{mark}" : Title;

    /// <summary>Raised when <see cref="IsOpen"/> changed, whoever changed it; the argument is the new value.</summary>
    public event EventHandler<bool>? OpenChanged;

    /// <summary>The arrow or the window changed the list: tells the window (see <see cref="OpenChanged"/>).</summary>
    /// <param name="value">Whether the settings are listed now.</param>
    partial void OnIsOpenChanged(bool value) => OpenChanged?.Invoke(this, value);

    /// <summary>A mark came or went: the two places it can stand in follow.</summary>
    /// <param name="e">The property that changed.</param>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(HasMark))
        {
            // The base class cannot name these in its attribute: they belong to a section's row only.
            OnPropertyChanged(nameof(HasWideMark));
            OnPropertyChanged(nameof(HasCompactMark));
        }
    }
}
