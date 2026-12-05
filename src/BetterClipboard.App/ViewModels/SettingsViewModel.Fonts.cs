using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterClipboard.App.ViewModels;

/// <summary>
/// Settings › Panel › Text font (CLAUDE.md §2.79): the font copied text is drawn in, and <i>Font per place</i>, a list per
/// place that starts with "Same as the text font". The lists are <see cref="TextFontList"/>'s rows: the default font and the
/// original font first, then every font Windows has (<see cref="AppController.InstalledFontList"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Saved at once.</b> A pick saves (<see cref="AppSettings.TextFont"/>, <see cref="AppSettings.TextFontsByPlace"/>), and
/// the controller hands the fonts to the panel at its settings change; the text viewer, the peek and the editor take them at
/// their next drawing.
/// </para>
/// <para>
/// <b>Lists that follow Windows.</b> <see cref="RefreshTextFonts"/> builds them again when the installed fonts changed while
/// Settings is open (<see cref="AppController.FontsChanged"/>, from Windows' font-change broadcast). A list is replaced only
/// when its rows changed, so a save of another setting never closes or rebuilds an open list. One
/// <see cref="FontOptionViewModel"/> stands for a font in all seven lists (<see cref="fontOptions"/>), so each name's font is
/// made once.
/// </para>
/// <para>
/// <b>A font installed while the app runs</b> is listed with "after restart" (<see cref="TextFontChoice.NeedsRestart"/>):
/// the app draws it only once it restarts. Picked, it shows <em>Restart now</em> (<see cref="IsTextFontRestartPending"/>);
/// the silent restart after Settings closes (CLAUDE.md §2.46) does it too.
/// </para>
/// </remarks>
public sealed partial class SettingsViewModel
{
    /// <summary>The lists' rows by what they stand for: the same font is one row object in all seven lists.</summary>
    private readonly Dictionary<TextFontChoice, FontOptionViewModel> fontOptions = [];

    /// <summary>The <i>Font per place</i> rows, made at their first use (<see cref="TextFontPlaceRows"/>).</summary>
    private TextFontPlaceRowViewModel[]? textFontPlaceRows;

    /// <summary>
    /// Settings › Panel › Text font's list: the default font, the original font, then every font Windows has, each name in its
    /// own font.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<FontOptionViewModel> TextFontOptions { get; private set; } = [];

    /// <summary>The picked row of <see cref="TextFontOptions"/>; -1 while the list has no selection (it is being replaced).</summary>
    [ObservableProperty]
    public partial int TextFontIndex { get; set; } = -1;

    /// <summary>
    /// <i>Font per place</i>'s rows, one per place copied text is drawn in (<see cref="TextFonts.Places"/>), each with its own
    /// list.
    /// </summary>
    public IReadOnlyList<TextFontPlaceRowViewModel> TextFontPlaceRows => textFontPlaceRows ??= TextFonts.Places
        .Select(place => new TextFontPlaceRowViewModel(place, PlaceLabel(place), SaveTextFontForPlace))
        .ToArray();

    /// <summary>
    /// Builds the lists again from the fonts Windows has now (UI thread; <see cref="AppController.FontsChanged"/>): a font
    /// installed while Settings is open shows up, and a picked font that went away shows as "missing". Saves nothing.
    /// </summary>
    public void RefreshTextFonts()
    {
        // Muted like Load: replacing a list moves its combo box's selection, which is no pick of the user's.
        bool wasLoading = loading;
        loading = true;
        try
        {
            LoadTextFonts(controller.Settings.Current);
        }
        finally
        {
            loading = wasLoading;
        }
    }

    /// <summary>
    /// Copies the fonts of a snapshot into the lists (called by <see cref="Load"/> and <see cref="RefreshTextFonts"/>, which
    /// mute saving): the rows for the fonts Windows has, and the picked row of each.
    /// </summary>
    /// <param name="settings">The snapshot.</param>
    private void LoadTextFonts(AppSettings settings)
    {
        string defaultFamily = controller.CopiedTextFonts.DefaultFamily;
        IReadOnlyList<InstalledFont> installed = controller.InstalledFontList?.Families ?? [];

        var rows = TextFontList.Build(defaultFamily, installed, settings.TextFont, forPlace: false, controller.IsFontInstalled, controller.IsFontDrawable);
        var options = OptionsFor(rows);
        int index = TextFontList.IndexOf(rows, settings.TextFont, defaultFamily, forPlace: false);
        if (!TextFontOptions.Select(option => option.Choice).SequenceEqual(rows))
        {
            // No selection first, then the list, then its row: a combo box handed a new list while it still holds an index
            // would select by the old one, and the index set after it would then change nothing it notices.
            TextFontIndex = -1;
            TextFontOptions = options;
        }

        TextFontIndex = index;

        foreach (var place in TextFontPlaceRows)
        {
            string? own = TextFonts.FontFor(settings.TextFontsByPlace, place.Place);
            var placeRows = TextFontList.Build(defaultFamily, installed, own, forPlace: true, controller.IsFontInstalled, controller.IsFontDrawable);
            place.Assign(OptionsFor(placeRows), TextFontList.IndexOf(placeRows, own, defaultFamily, forPlace: true));
        }

        UpdateTextFontRestart();
    }

    /// <summary>
    /// Whether a picked font is one Windows installed after BetterClipboard started (<see cref="TextFontChoice.NeedsRestart"/>):
    /// Settings then shows <em>Restart now</em> next to the text font's list, because the app draws such a font only once it
    /// restarts (WinUI reads Windows' fonts once per process, CLAUDE.md §2.79).
    /// </summary>
    [ObservableProperty]
    public partial bool IsTextFontRestartPending { get; set; }

    /// <summary>
    /// Settings' <em>Restart now</em> next to the text font: restarts BetterClipboard so a picked font Windows installed while
    /// it ran is drawn (<see cref="AppController.RestartAsync"/>). The new process opens Settings again.
    /// </summary>
    /// <returns>A task completing when the restart was started, or failed (then this process keeps running).</returns>
    public async Task RestartForFontsAsync()
    {
        if (!await controller.RestartAsync())
        {
            // The log has the reason; the card keeps offering the restart, so the user can try again or restart by hand.
            IsTextFontRestartPending = true;
        }
    }

    /// <summary>
    /// Shows <em>Restart now</em> while the text font's or a place's picked row waits for a restart (after a load, a refresh
    /// and every pick).
    /// </summary>
    private void UpdateTextFontRestart()
    {
        static bool Waits(IReadOnlyList<FontOptionViewModel> options, int index) =>
            index >= 0 && index < options.Count && options[index].Choice.NeedsRestart;

        IsTextFontRestartPending = Waits(TextFontOptions, TextFontIndex)
            || TextFontPlaceRows.Any(row => Waits(row.Options, row.SelectedIndex));
    }

    /// <summary>The row objects for a list's rows: each made once, then shared by every list that shows the same font.</summary>
    /// <param name="rows">The list's rows.</param>
    /// <returns>Their row objects, in order.</returns>
    private FontOptionViewModel[] OptionsFor(IReadOnlyList<TextFontChoice> rows)
    {
        var options = new FontOptionViewModel[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            if (!fontOptions.TryGetValue(rows[i], out var option))
            {
                option = new FontOptionViewModel(rows[i]);
                fontOptions[rows[i]] = option;
            }

            options[i] = option;
        }

        return options;
    }

    /// <summary>
    /// Saves the text font the user picked (<see cref="AppSettings.TextFont"/>): nothing for the default row, so the text font
    /// follows the default of whichever PC the settings are on, else the family. Not while loading, nor for the cleared
    /// selection while a list is replaced.
    /// </summary>
    /// <param name="value">The picked row's index.</param>
    partial void OnTextFontIndexChanged(int value)
    {
        if (loading || value < 0 || value >= TextFontOptions.Count)
        {
            return;
        }

        string? font = TextFontList.StoredValue(TextFontOptions[value].Choice, forPlace: false);
        if (!string.Equals(font, controller.Settings.Current.TextFont, StringComparison.Ordinal))
        {
            Update(s => s with { TextFont = font });
        }

        UpdateTextFontRestart();
    }

    /// <summary>
    /// Saves a place's font (<see cref="AppSettings.TextFontsByPlace"/>; a place row's pick, <see cref="TextFontPlaceRowViewModel"/>):
    /// <see langword="null"/> takes the place back to the text font.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="font">The font to keep for it, or <see langword="null"/>.</param>
    private void SaveTextFontForPlace(TextFontPlace place, string? font)
    {
        if (!string.Equals(font, TextFonts.FontFor(controller.Settings.Current.TextFontsByPlace, place), StringComparison.Ordinal))
        {
            Update(s => s with { TextFontsByPlace = TextFonts.WithPlaceFont(s.TextFontsByPlace, place, font) });
        }

        UpdateTextFontRestart();
    }

    /// <summary>A place's name in <i>Font per place</i>, in the interface language.</summary>
    /// <param name="place">The place.</param>
    /// <returns>Its name.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="place"/> is no place.</exception>
    private static string PlaceLabel(TextFontPlace place) => place switch
    {
        TextFontPlace.Cards => UiText.Translate("Cards"),
        TextFontPlace.Formatted => UiText.Translate("Text viewer: formatted text"),
        TextFontPlace.Code => UiText.Translate("Text viewer: code and tables"),
        TextFontPlace.AsCopied => UiText.Translate("Text viewer: as copied"),
        TextFontPlace.Peek => UiText.Translate("Hover peek"),
        TextFontPlace.Editor => UiText.Translate("Editor"),
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, "No such place."),
    };
}
