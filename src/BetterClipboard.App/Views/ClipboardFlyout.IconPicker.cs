using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace BetterClipboard.App.Views;

/// <summary>
/// The group icon picker (CLAUDE.md §2.11, §2.81): the "+" at the bottom of the groups column (a new group) and a group's
/// <i>Change icon…</i> open it. It lists the <see cref="GroupIconCatalog"/>'s 192 icons under their sections' headings, and
/// a search box at its top filters them as the user types (<see cref="GroupIconSearch"/>: names and search words, typos
/// forgiven, in the interface language and in English). Picking an icon creates the group or changes its icon at once.
/// </summary>
/// <remarks>
/// <para>
/// The owner's request (2026-12-05): "The + with icons, i want x2-5 more icons", then, asked with two rendered questions,
/// "x3 · 192" and "Sections + search", with "add search in the icon picking menu, fuzzily match, have each icon a bunch of
/// words matching it exactly or close to".
/// </para>
/// <para>
/// <b>Keys.</b> The search box has the keyboard when the picker opens (a panel shown without the keyboard takes it,
/// ClipboardFlyout.Focusless.cs). Enter picks the first result, which carries the keyboard ring to say so; Down moves to the
/// icons, where the arrow keys move between them (Up and Down by the grids' layout, <see cref="IconGridNavigation"/>, also
/// across sections and into rows scrolled out of view) and Enter or Space picks one; Esc empties a search first and closes
/// the picker after. In a new group's name box Enter moves on to the search box. The icons are one Tab stop.
/// </para>
/// <para>
/// <b>One size.</b> The icons' area keeps its height whatever a search lists, so the search box stays where it is while
/// the user types (<see cref="IconPickerScrollHeight"/>).
/// </para>
/// <para>
/// <b>No wait.</b> The search filters at every key, unlike the panel's (0.4 s, CLAUDE.md §2.76): it runs over 192 icons in
/// memory, under a millisecond for a typical search and about 1.5 ms at worst (measured, CLAUDE.md §5), and seeing the icons
/// narrow as one types is the point of an icon search.
/// </para>
/// <para>
/// <b>A window of its own</b> (<see cref="FlyoutBase.ShouldConstrainToRootBounds"/> off): the picker is taller than the
/// smallest panel (320 DIPs), which a flyout inside the panel's window would cut and scroll. So it is counted among the
/// panel's popups from <c>Opening</c>, before its window can take the activation (CLAUDE.md §4); it closes itself when the
/// user goes elsewhere (light dismiss), as every flyout of the panel does.
/// </para>
/// </remarks>
public sealed partial class ClipboardFlyout
{
    /// <summary>Icons per row: nine 38-DIP cells keep the picker under a stock flyout's 456-DIP width limit.</summary>
    private const int IconPickerColumns = 9;

    /// <summary>The size of one icon's cell (DIPs): the 36-DIP group button and a 2-DIP gap, as in the groups column.</summary>
    private const double IconCellSize = 38;

    /// <summary>
    /// The height of the icons' area (DIPs): about two sections in view. Fixed, not a maximum: the picker opens at its
    /// anchor's bottom edge and grows upward, so an area that shrank with a search moved the whole picker, its search box
    /// included, down the screen at every key (seen live, CLAUDE.md §2.81).
    /// </summary>
    private const double IconPickerScrollHeight = 380;

    /// <summary>Room right of the last column for the scroll bar, which WinUI draws over the content (DIPs).</summary>
    private const double IconPickerScrollGutter = 14;

    /// <summary>
    /// Opens the icon picker. For a new group it also asks for an optional name (default: the picked icon's name).
    /// </summary>
    /// <param name="anchor">Placement target (the "+" or the group's icon).</param>
    /// <param name="existing">The group whose icon changes, or <see langword="null"/> to create one.</param>
    private void ShowIconPicker(FrameworkElement anchor, ClipGroup? existing)
    {
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.RightEdgeAlignedBottom,

            // A window of its own (see the class remarks): the panel can be too short for the picker.
            ShouldConstrainToRootBounds = false,
        };

        var panel = new StackPanel
        {
            Width = (IconPickerColumns * IconCellSize) + IconPickerScrollGutter,
            Spacing = 10,

            // Arrow keys move between the icons (and from the first row up to the search box), as in a grid.
            XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled,
        };
        panel.Children.Add(new TextBlock
        {
            Text = existing is null ? UiText.Translate("New group") : UiText.Format($"Icon for {existing.Name}"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        });

        TextBox? nameBox = null;
        if (existing is null)
        {
            // No spelling checker (here and in the rename box): a group name is a label, and the checker, once a box with it
            // had the keyboard, would stay loaded in the app for good (CLAUDE.md §2.45).
            nameBox = new TextBox { PlaceholderText = UiText.Translate("Name (optional)"), MaxLength = ClipGroup.MaxNameLength, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
            AutomationProperties.SetName(nameBox, UiText.Translate("Group name"));
            panel.Children.Add(nameBox);
        }

        var searchBox = new TextBox { PlaceholderText = UiText.Translate("Search icons"), IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        AutomationProperties.SetName(searchBox, UiText.Translate("Search icons"));
        panel.Children.Add(searchBox);

        // The sections' buttons are made once per opening; a search lists other buttons (a button has one parent), made for
        // an icon the first time a search finds it and reused after.
        var sections = new StackPanel { Spacing = 2 };
        Button? currentChoice = null;
        foreach (var section in GroupIconCatalog.Sections)
        {
            var heading = new TextBlock
            {
                Text = UiText.Translate(GroupIconCatalog.TitleOf(section)),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Opacity = 0.75,
                Margin = new Thickness(2, sections.Children.Count == 0 ? 0 : 8, 0, 2),
            };

            // Screen readers can jump from section to section.
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            sections.Children.Add(heading);

            var grid = NewIconGrid();
            foreach (var icon in GroupIconCatalog.All)
            {
                if (icon.Section == section)
                {
                    var choice = NewIconChoice(icon);
                    if (existing?.Glyph == icon.Glyph)
                    {
                        currentChoice = choice;
                    }

                    grid.Children.Add(choice);
                }
            }

            sections.Children.Add(grid);
        }

        var results = NewIconGrid();
        results.Visibility = Visibility.Collapsed;
        var noMatch = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Visibility = Visibility.Collapsed, Margin = new Thickness(2, 4, 0, 4) };
        var body = new StackPanel
        {
            Padding = new Thickness(0, 0, IconPickerScrollGutter, 0),

            // One Tab stop for all the icons: Tab moves on past them, the arrow keys move within.
            TabFocusNavigation = KeyboardNavigationMode.Once,
        };
        body.Children.Add(sections);
        body.Children.Add(results);
        body.Children.Add(noMatch);

        // What the search box lists: the buttons made for icons a search found (reused by later searches) and the icons
        // found, best first (empty while the box is empty).
        var resultChoices = new Dictionary<GroupIcon, Button>();
        IReadOnlyList<GroupIcon> found = [];

        // Up and Down move between the icons' rows by the grids' own layout (IconGridNavigation), across the sections, in
        // the same column. Both ways WinUI offers failed live (CLAUDE.md §2.81): the scroll viewer took the two keys to
        // scroll before arrow-key navigation saw them, and that navigation, asked directly, considers only what is in view,
        // so Up from a section's first row skipped every row scrolled out above it and landed in the search box. Left and
        // Right stay WinUI's (XYFocusKeyboardNavigation above): a row's neighbors are always in view.
        body.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Up or VirtualKey.Down)
                || e.OriginalSource is not Button { Parent: VariableSizedWrapGrid grid } choice)
            {
                return;
            }

            // The grids the keys walk: the results while a search lists any, else the sections'.
            var grids = found.Count > 0 ? [results] : sections.Children.OfType<VariableSizedWrapGrid>().ToList();
            int gridIndex = grids.IndexOf(grid);
            if (gridIndex < 0)
            {
                return;
            }

            // Handled whatever the move: left to it, the scroll viewer would scroll the focused icon out of view.
            e.Handled = true;
            var move = IconGridNavigation.Step(
                grids.Select(shown => shown.Children.Count).ToList(), IconPickerColumns, gridIndex, grid.Children.IndexOf(choice), down: e.Key == VirtualKey.Down);
            if (move.Kind == IconGridMoveKind.Above)
            {
                searchBox.Focus(FocusState.Keyboard);
            }
            else if (move.Kind == IconGridMoveKind.To && grids[move.Grid].Children[move.Index] is Button target)
            {
                target.Focus(FocusState.Keyboard);
                target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            }
        };

        var scroller = new ScrollViewer { Content = body, Height = IconPickerScrollHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(scroller);

        if (existing is null)
        {
            panel.Children.Add(new TextBlock { Text = UiText.Translate("Then drag cards onto the new icon to add them."), Opacity = 0.7, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        }

        // The search: the sections while the box is empty, else the matching icons best first, the first carrying the keyboard
        // ring (Enter picks it), or a line that nothing matches.
        void ApplySearch()
        {
            string text = searchBox.Text;
            results.Children.Clear();
            if (string.IsNullOrWhiteSpace(text))
            {
                found = [];
                sections.Visibility = Visibility.Visible;
                results.Visibility = Visibility.Collapsed;
                noMatch.Visibility = Visibility.Collapsed;
                return;
            }

            // A few user32 calls per character and pair of layouts (none with one layout); never throws.
            found = GroupIconSearch.Find(text, alternates: KeyboardLayouts.SearchAlternates(text));
            for (int i = 0; i < found.Count; i++)
            {
                var icon = found[i];
                if (!resultChoices.TryGetValue(icon, out var choice))
                {
                    choice = NewIconChoice(icon);
                    resultChoices[icon] = choice;
                }

                choice.Style = GroupStyle(selected: existing?.Glyph == icon.Glyph, keyboard: i == 0);
                results.Children.Add(choice);
            }

            sections.Visibility = Visibility.Collapsed;
            results.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            noMatch.Text = UiText.Format($"No icon matches “{text.Trim()}”.");
            noMatch.Visibility = found.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            scroller.ChangeView(null, 0, null, disableAnimation: true);
        }

        void Pick(GroupIcon icon)
        {
            flyout.Hide();
            _ = PickIconAsync(existing, icon, nameBox?.Text);
        }

        Button NewIconChoice(GroupIcon icon)
        {
            var choice = new Button { Style = GroupStyle(selected: existing?.Glyph == icon.Glyph), Content = icon.Glyph };

            // The catalog's names are English; shown, and used as a new group's default name, in the interface language.
            var iconName = UiText.Translate(icon.Name);
            ToolTipService.SetToolTip(choice, iconName);
            AutomationProperties.SetName(choice, iconName);
            choice.Click += (_, _) => Pick(icon);
            return choice;
        }

        searchBox.TextChanged += (_, _) => ApplySearch();
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                if (found.Count > 0)
                {
                    Pick(found[0]);
                }
            }
            else if (e.Key == VirtualKey.Down)
            {
                e.Handled = true;
                FirstShownChoice()?.Focus(FocusState.Keyboard);
            }
        };

        // Esc empties a search before it closes the picker: handled in the tunneling pass, it never reaches the flyout's own
        // Esc, which closes it (verified live, CLAUDE.md §5).
        searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && searchBox.Text.Length > 0)
            {
                e.Handled = true;
                searchBox.Text = string.Empty;
            }
        };

        if (nameBox is not null)
        {
            nameBox.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    e.Handled = true;
                    searchBox.Focus(FocusState.Keyboard);
                }
            };
        }

        Button? FirstShownChoice() => found.Count > 0
            ? results.Children.OfType<Button>().FirstOrDefault()
            : sections.Children.OfType<VariableSizedWrapGrid>().FirstOrDefault()?.Children.OfType<Button>().FirstOrDefault();

        flyout.Content = panel;

        // Counted from Opening, before its window can take the activation (CLAUDE.md §4: a flyout that leaves the panel's
        // window); Closed gives the count back.
        flyout.Opening += (s, e) => Popup_Opened(s, e);
        flyout.Opened += (_, _) =>
        {
            // Typing searches: a panel shown without the keyboard takes it now (ClipboardFlyout.Focusless.cs).
            TakeKeyboard("the icon picker's search box");
            searchBox.Focus(FocusState.Programmatic);

            // Changing an icon: the current one in view, mid-height (it carries the selected look).
            currentChoice?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
        };
        flyout.Closed += Popup_Closed;
        flyout.ShowAt(anchor);
    }

    /// <summary>A grid of icon cells, <see cref="IconPickerColumns"/> to a row.</summary>
    /// <returns>An empty grid.</returns>
    private static VariableSizedWrapGrid NewIconGrid() => new()
    {
        Orientation = Orientation.Horizontal,
        MaximumRowsOrColumns = IconPickerColumns,
        ItemWidth = IconCellSize,
        ItemHeight = IconCellSize,
    };

    /// <summary>Creates a group with the picked icon, or gives an existing one the new icon.</summary>
    /// <param name="existing">The group to change, or <see langword="null"/> to create.</param>
    /// <param name="icon">The picked icon.</param>
    /// <param name="typedName">The name typed for a new group (blank = the icon's name).</param>
    /// <returns>A task completing when stored (failures logged).</returns>
    private async Task PickIconAsync(ClipGroup? existing, GroupIcon icon, string? typedName)
    {
        try
        {
            if (existing is null)
            {
                string name = string.IsNullOrWhiteSpace(typedName) ? UiText.Translate(icon.Name) : typedName.Trim();
                await controller.History.CreateGroupAsync(name, icon.Glyph);
            }
            else if (existing.Glyph != icon.Glyph)
            {
                await controller.History.UpdateGroupAsync(existing.Id, name: null, glyph: icon.Glyph);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Saving a group icon failed: {ex.Message}");
        }
    }
}
