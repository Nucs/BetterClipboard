using BetterClipboard.Core.Presentation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// One row of Settings › Panel › Text font › <i>Font per place</i> (CLAUDE.md §2.79): a place copied text is drawn in, and
/// its list of fonts, "Same as the text font" first.
/// </summary>
/// <remarks>
/// The list and its picked row are set together by <see cref="Assign"/>, which reports nothing: it only shows what is saved.
/// A row the user picks is reported through the constructor's callback, which saves it. A search finds the card by the
/// row's label (<see cref="ISearchableItem"/>), never by the fonts in its list (<see cref="FontOptionViewModel"/> says why).
/// </remarks>
public sealed partial class TextFontPlaceRowViewModel : ObservableObject, ISearchableItem
{
    /// <summary>Called when the user picks a row: the place, and the font to keep for it (<see langword="null"/>: the text font's).</summary>
    private readonly Action<TextFontPlace, string?> picked;

    /// <summary>Whether <see cref="Assign"/> is setting the list and its row: the combo box's changes are then no user's.</summary>
    private bool assigning;

    /// <summary>Creates a row with an empty list; <see cref="Assign"/> fills it.</summary>
    /// <param name="place">The place.</param>
    /// <param name="label">The place's name as Settings shows it, in the interface language.</param>
    /// <param name="picked">Called when the user picks a row: the place, and the font to keep for it (<see langword="null"/>: the text font's).</param>
    /// <exception cref="ArgumentNullException"><paramref name="label"/> or <paramref name="picked"/> is <see langword="null"/>.</exception>
    public TextFontPlaceRowViewModel(TextFontPlace place, string label, Action<TextFontPlace, string?> picked)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(picked);
        Place = place;
        Label = label;
        this.picked = picked;
    }

    /// <summary>The place.</summary>
    public TextFontPlace Place { get; }

    /// <summary>The place's name ("Cards", "Hover peek").</summary>
    public string Label { get; }

    /// <summary>The place's fonts: "Same as the text font", the default, the original, then every installed font.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FontOptionViewModel> Options { get; private set; } = [];

    /// <summary>The picked row of <see cref="Options"/>; -1 while the list has no selection (it is being replaced).</summary>
    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => [Label];

    /// <summary>
    /// Shows a list and its picked row, without reporting a pick. The list is replaced only when its rows changed, so an open
    /// list is not rebuilt under the user by a save of another setting.
    /// </summary>
    /// <param name="options">
    /// The list's rows (<see cref="TextFontList.Build"/> for a place), as Settings shares them between its lists: the same
    /// font is one row object in all seven, so each name's font is made once.
    /// </param>
    /// <param name="index">The picked row's index (<see cref="TextFontList.IndexOf"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public void Assign(IReadOnlyList<FontOptionViewModel> options, int index)
    {
        ArgumentNullException.ThrowIfNull(options);
        assigning = true;
        try
        {
            if (!Options.Select(option => option.Choice).SequenceEqual(options.Select(option => option.Choice)))
            {
                // No selection first: a combo box handed a new list while it still holds an index would select by the old
                // one, and the index set after it would then change nothing it notices.
                SelectedIndex = -1;
                Options = options;
            }

            SelectedIndex = index;
        }
        finally
        {
            assigning = false;
        }
    }

    /// <summary>Reports the user's pick (never <see cref="Assign"/>'s, nor the cleared selection while a list is replaced).</summary>
    /// <param name="value">The picked row's index.</param>
    partial void OnSelectedIndexChanged(int value)
    {
        if (!assigning && value >= 0 && value < Options.Count)
        {
            picked(Place, TextFontList.StoredValue(Options[value].Choice, forPlace: true));
        }
    }
}
