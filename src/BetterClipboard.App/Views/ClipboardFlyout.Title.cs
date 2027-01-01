using BetterClipboard.App.Controls;
using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// Titles on cards (CLAUDE.md §2.73): the card menu's <i>Title…</i> (above <i>Edit</i>) and Ctrl+T open a dialog at the card
/// with a live preview, a text box, where the title goes (as Settings says, or a place of this card's own: the start of a line,
/// its end, or a line for itself, above the content or below it) and whether it shows instead of the app the content came from.
/// </summary>
/// <remarks>
/// <para>
/// The owner's request (2026-11-27): "Title will set the title in the card. in the title dialog you can pick either at the end
/// or at the start or a 2nd line (below 1st row of the card not clipboard text). and in addition to window its from or in
/// exclusion to. Titles are bold (checkable in config among other things such as the defaults offered)". Asked, the owner
/// chose "End follows the caption" (the start of the row is the default) and "With a live preview".
/// </para>
/// <para>
/// <b>What it starts with.</b> A card that has a title opens with its own text, place and choice; one without, with
/// Settings › Panel › Card titles' (<see cref="Core.Settings.AppSettings.CardTitlePlace"/>,
/// <see cref="Core.Settings.AppSettings.CardTitleHidesSource"/>), which the dialog never changes.
/// </para>
/// <para>
/// <b>As in Settings</b> is ticked until the user picks a circle: the title then goes where titles go, also when Settings moves
/// them later. A circle gives this card a place of its own and unticks the box; ticking it again lets go of the place.
/// </para>
/// <para>
/// <b>Saving.</b> Enter anywhere but on another button, or <i>Save</i>; a blank title takes the card's title away, as <i>Remove
/// title</i> does. A card that is not stored (an archived prompt, a shell command, an Everything pick) is kept as a history entry
/// first — as a pin or a group keeps it — and the entry gets the title. Saving through the history worker raises the card's
/// update, which redraws it.
/// </para>
/// <para>
/// <b>Keys.</b> The dialog is a popup of the panel: keys typed into it pass the panel's key model by (<see cref="IsPopupKey"/>),
/// Esc closes it, and a panel shown without the keyboard takes it for the text box (ClipboardFlyout.Focusless.cs), as a
/// group's name box does.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>The menu item's glyph: a text field with a caret ("Rename", E8AC; checked by rendering).</summary>
    private const string TitleGlyph = "\uE8AC";

    /// <summary>
    /// The dialog's content width (DIPs). With the presenter's padding (16 a side) and border the dialog shows 486 DIPs wide:
    /// 30% wider than the 374 of its first version (the owner, 2026-11-30: "The title edit panel needs 30% more width"). The
    /// first version's 340 was the least room its labels need in every language — the longest place and check box label, and
    /// <i>Remove title</i>, <i>Cancel</i> and <i>Save</i> on one row (measured with Segoe UI at 14 px, CLAUDE.md §2.73) — so
    /// the extra room goes to the preview's row and the text box.
    /// </summary>
    /// <remarks>
    /// Wider than WinUI lets a stock flyout be (<c>FlyoutThemeMaxWidth</c>, 456 DIPs with the padding and border): the dialog
    /// uses <c>TitleFlyoutPresenterStyle</c> (App.xaml), which lifts that limit. Without it the presenter would keep 456 DIPs
    /// and scroll the dialog sideways.
    /// </remarks>
    private const double TitleDialogWidth = 452;

    /// <summary>How the title dialog draws its circles while the title goes where Settings says: still to be read, and to be clicked.</summary>
    private const double FollowingOpacity = 0.5;

    /// <summary>
    /// Adds <i>Title…</i> to a card's menu, right where <i>Edit</i> follows (the owner: "usually above where Edit is offered").
    /// Every card can have a title, a picture included; the item opens the dialog after the menu has closed.
    /// </summary>
    /// <param name="menu">The card's menu.</param>
    /// <param name="item">The card.</param>
    private void AddTitleItem(MenuFlyout menu, ClipItemViewModel item) =>
        menu.Items.Add(MenuItem(UiText.Translate("Title…"), TitleGlyph, "Ctrl+T", () => DispatcherQueue.TryEnqueueGuarded(() => ShowTitleFlyout(item))));

    /// <summary>
    /// Opens the title dialog at a card (see the class remarks).
    /// </summary>
    /// <param name="item">The card.</param>
    private void ShowTitleFlyout(ClipItemViewModel item)
    {
        // At the card when it is on screen; a right-click passed the whole list as the menu's target.
        FrameworkElement anchor = ItemsList.ContainerFromItem(item) as FrameworkElement ?? ItemsList;
        var settings = controller.Settings.Current;
        var current = item.Title;

        // The place this card gets of its own, or null while it follows Settings.
        var own = current?.Place;
        bool startHides = current?.HidesSource ?? settings.CardTitleHidesSource;
        var preview = new TitlePreviewViewModel(item, current);

        var box = new TextBox
        {
            Text = current?.Text ?? string.Empty,
            PlaceholderText = UiText.Translate("Title for this card"),

            // In UTF-16 units: a title is at most CardTitles.MaxLength text elements, so a box this long never holds more.
            MaxLength = CardTitles.MaxLength,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
        };
        AutomationProperties.SetName(box, UiText.Translate("Title"));

        // Settings' own table of the places, dimmed while the title goes where Settings says: a circle there shows where that is.
        // The pick is bound at the end, once everything it changes is there.
        Action<TitlePlace>? picked = null;
        var follows = new CheckBox { Content = UiText.Translate("As in Settings"), IsChecked = own is null };
        var places = SettingsViewModel.TitlePlaceTable(place => picked?.Invoke(place));
        var table = new CircleTable { Source = places };

        var instead = new CheckBox { Content = UiText.Translate("Instead of the app it came from"), IsChecked = startHides };
        var remove = new Button
        {
            Content = UiText.Translate("Remove title"),
            Visibility = current is null ? Visibility.Collapsed : Visibility.Visible,
        };
        var cancel = new Button { Content = UiText.Translate("Cancel") };
        var save = new Button { Content = UiText.Translate("Save"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };

        var buttons = new Grid { ColumnSpacing = 8 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.Children.Add(remove);
        Grid.SetColumn(cancel, 1);
        buttons.Children.Add(cancel);
        Grid.SetColumn(save, 2);
        buttons.Children.Add(save);

        var panel = new StackPanel { Width = TitleDialogWidth, Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = UiText.Translate("Title"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(new TextBlock { Text = UiText.Translate("Preview"), FontSize = 12, Style = OverlayStyle("OverlaySecondaryTextStyle") });

        // The preview is the panel's template: its colors resolve in the flyout's theme, which is the panel's.
        panel.Children.Add(new ContentControl
        {
            Content = preview,
            ContentTemplate = (DataTemplate)Root.Resources["TitlePreviewTemplate"],
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsTabStop = false,
        });
        if (!item.ShowsTitles)
        {
            // The preview shows the title being typed all the same (ClipItemViewModel.WithTitle); the card will not.
            panel.Children.Add(new TextBlock
            {
                Text = UiText.Translate("Cards show no titles now. To see them, pick a place for Title in Settings › Panel › What cards show."),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Style = OverlayStyle("OverlaySecondaryTextStyle"),
            });
        }

        panel.Children.Add(box);
        panel.Children.Add(new StackPanel
        {
            Children = { new TextBlock { Text = UiText.Translate("Where it shows"), Margin = new Thickness(0, 0, 0, 2) }, follows, table },
        });
        panel.Children.Add(instead);
        panel.Children.Add(buttons);

        var flyout = new Flyout
        {
            Content = panel,
            Placement = FlyoutPlacementMode.Bottom,

            // A window of its own, as the update dialog's: the panel can be 320 DIPs tall, too short for the dialog, which a
            // flyout inside the panel's window then cut and scrolled (seen in the QA).
            ShouldConstrainToRootBounds = false,

            // Room for TitleDialogWidth, past the stock flyout's 456-DIP limit (see its remarks).
            FlyoutPresenterStyle = (Style)Application.Current.Resources["TitleFlyoutPresenterStyle"],
        };

        // What the inputs say now: the card's own place or Settings', the box's text normalized (blank: no title).
        CardTitle? FromInputs() => CardTitles.Normalize(box.Text) is { } text ? new CardTitle(text, own, instead.IsChecked == true) : null;

        // A circle: this card's own place from now on.
        void PickPlace(TitlePlace place)
        {
            own = place;
            follows.IsChecked = false;
            ShowPlace();
        }

        void ShowPlace()
        {
            SettingsViewModel.ShowTitlePlace(places, own ?? settings.CardTitlePlaceValue);
            table.Opacity = own is null ? FollowingOpacity : 1;
            preview.Show(FromInputs());
        }

        void Commit(CardTitle? title)
        {
            flyout.Hide();

            // Nothing to write when nothing changed (records compare by value): no update, no log line.
            if (title != current)
            {
                _ = SaveTitleAsync(item, title);
            }
        }

        box.TextChanged += (_, _) => preview.Show(FromInputs());
        follows.Checked += (_, _) =>
        {
            own = null;
            ShowPlace();
        };
        follows.Unchecked += (_, _) =>
        {
            // Unticked by hand, the title stays where it stands: that is its own place now.
            own ??= settings.CardTitlePlaceValue;
            ShowPlace();
        };
        instead.Checked += (_, _) => preview.Show(FromInputs());
        instead.Unchecked += (_, _) => preview.Show(FromInputs());
        save.Click += (_, _) => Commit(FromInputs());
        remove.Click += (_, _) => Commit(null);
        cancel.Click += (_, _) => flyout.Hide();

        // On the whole dialog, not the box alone: whoever just clicked a circle has the keyboard there, and means the same with
        // Enter. A button takes the key itself, so Cancel stays Cancel.
        panel.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                Commit(FromInputs());
            }
        };

        picked = PickPlace;
        ShowPlace();

        // Counted from Opening, before its window can take the activation (CLAUDE.md §4: a flyout that leaves the panel's
        // window); Closed gives the count back.
        flyout.Opening += (s, e) => Popup_Opened(s, e);
        flyout.Opened += (_, _) =>
        {
            // A title is typed: a panel shown without the keyboard takes it now (ClipboardFlyout.Focusless.cs).
            TakeKeyboard("the title box");
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(anchor);
    }

    /// <summary>
    /// Opens the title dialog for the selected card (Ctrl+T, from either key path: the panel's own and the hook's when it
    /// leaves the keyboard with the app).
    /// </summary>
    private void TitleSelectedCard()
    {
        if (Selected is { } item)
        {
            ShowTitleFlyout(item);
        }
    }

    /// <summary>
    /// Stores a card's title through the history worker (failures logged: the card then keeps the title it had). A card that
    /// is not stored is kept first; taking away a title it never had changes nothing.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="title">The title, or <see langword="null"/> to take it away.</param>
    /// <returns>A task completing when stored.</returns>
    private async Task SaveTitleAsync(ClipItemViewModel item, CardTitle? title)
    {
        try
        {
            bool stored = item.Pick is null && item.Command is null && item.Prompt is null;
            if (!stored && title is null)
            {
                return;
            }

            // Kept like a group keeps it (not pinned): the entry then takes the card's place in its tab.
            long? id = stored ? item.Id
                : item.Pick is { } pick ? (await controller.KeepPickAsync(pick, pin: false))?.Id
                : item.Command is { } command ? (await controller.KeepCommandAsync(command, pin: false))?.Id
                : item.Prompt is { } prompt ? (await controller.KeepPromptAsync(prompt, pin: false))?.Id
                : null;
            if (id is null)
            {
                // Kept out (paused for a pick, an ignored app, the size limit, forgotten forever): nothing to title.
                AppLog.Info("A card's title was not saved: the card could not be kept as a history entry.");
                return;
            }

            if (await controller.History.SetTitleAsync(id.Value, title) is null)
            {
                AppLog.Info($"A card's title was not saved: card {id.Value} is gone.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Saving a card's title failed: {ex.Message}");
        }
    }
}
