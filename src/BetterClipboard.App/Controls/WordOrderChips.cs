using BetterClipboard.App.ViewModels;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BetterClipboard.App.Controls;

/// <summary>
/// The order of the words on a card's lines (Settings › Panel › What cards show › The lines, CLAUDE.md §2.87): a chip for each,
/// in that order, whose arrows move it one place earlier or later.
/// </summary>
/// <remarks>
/// <para>
/// The chips are places: a move swaps the words of two of them, and the keyboard follows the moved word, so the same arrow
/// pressed again moves it on (as <i>Buttons in the panel</i> does). Made in code: the arrows need the place they stand at, and
/// the focus the button of another place.
/// </para>
/// <para>
/// <b>They stand as the words on a card do:</b> from the right in a right-to-left language, whose lines read from there
/// (<see cref="UiText.JoinLine(string, IEnumerable{string})"/>), though the windows stay left to right. Otherwise an arrow would
/// move a word one way here and the other way on the card beside it.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class WordOrderChips : UserControl, ISearchableItem
{
    /// <summary>The chips from left to right: the word's text, and its two arrows.</summary>
    private readonly List<(TextBlock Word, Button Earlier, Button Later)> chips = [];

    /// <summary>The order shown.</summary>
    private CardWordOrder order = CardWordOrder.AsShipped;

    /// <summary>What a word is called on its chip and in its arrows' names.</summary>
    private WordOrderViewModel? source;

    /// <summary>Creates the chips' row, empty until <see cref="Source"/> is set.</summary>
    public WordOrderChips() => IsTabStop = false;

    /// <summary>What the chips show, set once by the page's x:Bind; they follow its changes afterwards.</summary>
    public WordOrderViewModel? Source
    {
        get => source;
        set
        {
            if (source is not null)
            {
                source.Changed -= Source_Changed;
            }

            source = value;
            Build();
            if (source is not null)
            {
                source.Changed += Source_Changed;
            }
        }
    }

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => source?.SearchTexts ?? [];

    /// <summary>Makes a chip for each word.</summary>
    private void Build()
    {
        chips.Clear();
        bool fromRight = UiText.Current.IsRightToLeft;
        var row = new WrapRowPanel
        {
            Spacing = 6,
            RowSpacing = 6,
            FlowDirection = fromRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Left, // under its heading, which starts there in every language
        };
        for (int place = 0; source is not null && place < source.Order.Parts.Count; place++)
        {
            int at = place;
            var word = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(2, 0, 2, 1) };
            AutomationProperties.SetAccessibilityView(word, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // its arrows say it

            // Glyphs do not turn round with the layout: each points to where its word goes.
            var earlier = Arrow(fromRight ? "\uE76C" : "\uE76B", at, later: false);
            var later = Arrow(fromRight ? "\uE76B" : "\uE76C", at, later: true);
            chips.Add((word, earlier, later));
            row.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["WordChipStyle"],
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { earlier, word, later } },
            });
        }

        Content = row;
        ShowOrder();
    }

    /// <summary>One arrow of a chip.</summary>
    /// <param name="glyph">Its glyph, checked by rendering: a chevron to the left (E76B) or to the right (E76C).</param>
    /// <param name="place">The chip it is on.</param>
    /// <param name="later">Whether it moves the word later.</param>
    /// <returns>The button.</returns>
    private Button Arrow(string glyph, int place, bool later)
    {
        var button = new Button { Content = glyph, Style = (Style)Application.Current.Resources["WordChipArrowStyle"] };
        button.Click += (_, _) => Move(place, later);
        return button;
    }

    /// <summary>An arrow was pressed: the word moves, and the keyboard goes along with it.</summary>
    /// <param name="place">The chip.</param>
    /// <param name="later">Whether the word goes later.</param>
    private void Move(int place, bool later)
    {
        if (source is null)
        {
            return;
        }

        source.Move(order.Parts[place], later);
        var (_, earlierArrow, laterArrow) = chips[Math.Clamp(place + (later ? 1 : -1), 0, chips.Count - 1)];

        // At the end of the row the arrow that brought it there is off, and the keyboard goes to the other one.
        var next = later ? laterArrow : earlierArrow;
        (next.IsEnabled ? next : later ? earlierArrow : laterArrow).Focus(FocusState.Programmatic);
    }

    /// <summary>Writes the words on the chips in the order that applies now, and names the arrows after them.</summary>
    private void ShowOrder()
    {
        if (source is null)
        {
            return;
        }

        order = source.Order;
        for (int place = 0; place < chips.Count; place++)
        {
            var (word, earlier, later) = chips[place];
            var part = order.Parts[place];
            word.Text = WordOrderViewModel.WordOf(part);
            earlier.IsEnabled = place > 0;
            later.IsEnabled = place < chips.Count - 1;
            foreach (var (button, isLater) in new[] { (earlier, false), (later, true) })
            {
                string name = WordOrderViewModel.MoveNameOf(part, isLater);
                AutomationProperties.SetName(button, name);
                ToolTipService.SetToolTip(button, name);
            }
        }
    }

    /// <summary>The order changed: the chips follow.</summary>
    /// <param name="sender">The view model.</param>
    /// <param name="e">Unused.</param>
    private void Source_Changed(object? sender, EventArgs e) => ShowOrder();
}
