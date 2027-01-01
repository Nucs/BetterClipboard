using BetterClipboard.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace BetterClipboard.App.Controls;

/// <summary>
/// Draws a table of circles (<see cref="CircleTableViewModel"/>): the headings over the columns, a label at the start of each
/// row, and a radio button in every cell that has one. Settings › Panel's places, sides and titles, and the title dialog
/// (CLAUDE.md §2.73, §2.87).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why made in code.</b> The columns are as wide as their headings, which differ by language ("On hover", "При наведении"),
/// and every row must follow them: rows made from a template would each measure their own.
/// </para>
/// <para>
/// <b>The whole cell is the target.</b> A radio button without words is a circle 20 DIPs wide; its cell takes the click around it.
/// </para>
/// <para>
/// <b>Keyboard:</b> each choice is one stop of Tab, at its chosen circle, as a group of radio buttons is; Left and Right choose the
/// circle beside it, Up and Down go to the row above or below (in a table of one choice they choose there). WinUI would stop at
/// every circle, eighty times in Settings › Panel.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class CircleTable : Grid, ISearchableItem
{
    /// <summary>The least width of a column, in DIPs: a circle with room around it to hit.</summary>
    private const double MinColumnWidth = 46;

    /// <summary>The most a heading takes before it wraps, in DIPs: longer ones would leave the labels no room.</summary>
    private const double MaxHeadingWidth = 74;

    /// <summary>How far the rows under a heading row stand to the right of it, in DIPs.</summary>
    private const double Indent = 12;

    /// <summary>Numbers the tables, so the radio buttons of two never belong to one group.</summary>
    private static int tables;

    /// <summary>Which circle a radio button is, kept in its <see cref="FrameworkElement.Tag"/>.</summary>
    /// <param name="Row">Its row.</param>
    /// <param name="Column">Its column.</param>
    private sealed record Cell(int Row, int Column);

    /// <summary>The circles by row and column; <see langword="null"/> where a row has none.</summary>
    private RadioButton?[,] circles = new RadioButton?[0, 0];

    /// <summary>What the table shows, or <see langword="null"/> before it is set.</summary>
    private CircleTableViewModel? source;

    /// <summary>Whether the circles are being set to what applies: their events are nobody's click then.</summary>
    private bool showing;

    /// <summary>Creates an empty table; <see cref="Source"/> fills it.</summary>
    public CircleTable() => PreviewKeyDown += CircleTable_PreviewKeyDown;

    /// <summary>
    /// What the table shows. A plain property, set once by the page's x:Bind or the dialog's code: the table builds itself then
    /// and follows the choices afterwards.
    /// </summary>
    public CircleTableViewModel? Source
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

    /// <summary>Makes the headings, the labels and the circles anew.</summary>
    private void Build()
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        circles = new RadioButton?[source?.Rows.Count ?? 0, source?.Columns.Count ?? 0];
        if (source is null)
        {
            return;
        }

        AutomationProperties.SetName(this, source.Name);
        string group = $"{nameof(CircleTable)} {++tables}";
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int column = 0; column < source.Columns.Count; column++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = MinColumnWidth });

            // Read with each circle's name: as an element of its own it would be a word out of nowhere.
            var heading = new TextBlock
            {
                Text = source.Columns[column],
                Style = (Style)Application.Current.Resources["CircleHeadingStyle"],
                MaxWidth = MaxHeadingWidth,
            };
            AutomationProperties.SetAccessibilityView(heading, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Place(heading, 0, column + 1);
        }

        for (int row = 0; row < source.Rows.Count; row++)
        {
            var (text, isHeading, _) = source.Rows[row];
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock
            {
                Text = text,
                Margin = new Thickness(isHeading || !source.Rows.Any(each => each.IsHeading) ? 0 : Indent, 5, 4, 5),
                Style = (Style)Application.Current.Resources[isHeading ? "BodyStrongTextBlockStyle" : "BodyTextBlockStyle"],
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Place(label, row + 1, 0);
            for (int column = 0; column < source.Columns.Count; column++)
            {
                if (source.Rows[row].Has(column))
                {
                    AddCircle(row, column, source.OneChoice ? group : $"{group}, {row}");
                }
            }
        }

        ShowChoices();
    }

    /// <summary>Adds one circle in its cell.</summary>
    /// <param name="row">Its row.</param>
    /// <param name="column">Its column.</param>
    /// <param name="group">The name its choice is known to WinUI by.</param>
    private void AddCircle(int row, int column, string group)
    {
        var circle = new RadioButton
        {
            GroupName = group,
            MinWidth = 0,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Tag = new Cell(row, column),
        };
        AutomationProperties.SetName(circle, source!.NameOf(row, column));
        circle.Checked += Circle_Checked;
        circles[row, column] = circle;

        // Transparent, not without a background: only then does the cell around the circle take a click.
        var cell = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = circle };
        cell.Tapped += (_, _) => Pick(row, column, FocusState.Pointer);
        Place(cell, row + 1, column + 1);
    }

    /// <summary>Puts an element into a cell of the grid.</summary>
    /// <param name="element">The element.</param>
    /// <param name="row">The grid's row, the headings' being the first.</param>
    /// <param name="column">The grid's column, the labels' being the first.</param>
    private void Place(FrameworkElement element, int row, int column)
    {
        SetRow(element, row);
        SetColumn(element, column);
        Children.Add(element);
    }

    /// <summary>Sets the circles, and the one stop of Tab for each choice (<see cref="SetStops"/>), to what applies now.</summary>
    private void ShowChoices()
    {
        if (source is null)
        {
            return;
        }

        showing = true;
        try
        {
            for (int row = 0; row < circles.GetLength(0); row++)
            {
                int? chosen = source.ChosenIn(row);
                for (int column = 0; column < circles.GetLength(1); column++)
                {
                    if (circles[row, column] is { } circle && circle.IsChecked != (column == chosen))
                    {
                        circle.IsChecked = column == chosen;
                    }
                }
            }
        }
        finally
        {
            showing = false;
        }

        SetStops();
    }

    /// <summary>
    /// Leaves each choice one stop of Tab (<see cref="StopOf"/>). The circle the keyboard is on is one, too: taken from it, the
    /// keyboard would go somewhere else on the page.
    /// </summary>
    private void SetStops()
    {
        foreach (var circle in circles)
        {
            if (circle?.Tag is Cell at)
            {
                circle.IsTabStop = circle.FocusState != FocusState.Unfocused || ReferenceEquals(circle, StopOf(at));
            }
        }
    }

    /// <summary>The circle Tab stops at for the choice a circle belongs to: the chosen one, or the first while nothing is chosen.</summary>
    /// <param name="at">A circle of the choice.</param>
    /// <returns>The circle.</returns>
    private RadioButton? StopOf(Cell at)
    {
        RadioButton? first = null;
        foreach (int row in source!.OneChoice ? Enumerable.Range(0, circles.GetLength(0)) : [at.Row])
        {
            for (int column = 0; column < circles.GetLength(1); column++)
            {
                if (circles[row, column] is { } circle)
                {
                    first ??= circle;
                    if (source.ChosenIn(row) == column)
                    {
                        return circle;
                    }
                }
            }
        }

        return first;
    }

    /// <summary>The user picked a circle: the owner hears of it, and the keyboard goes there, as with any radio button.</summary>
    /// <param name="row">Its row.</param>
    /// <param name="column">Its column.</param>
    /// <param name="how">Whether with the mouse or the keyboard, which draws a frame around the circle.</param>
    private void Pick(int row, int column, FocusState how)
    {
        if (source is null || circles[row, column] is not { } circle)
        {
            return;
        }

        // The keyboard first: Settings keeps the control that has it in place while the page changes (SettingsWindow.KeepInPlace).
        GoTo(circle, how);
        source.Choose(row, column);

        // Whatever the owner made of it: a choice it did not take leaves the circles as they were.
        ShowChoices();
    }

    /// <summary>Gives the keyboard to a circle, and takes the stop of Tab from the one it leaves.</summary>
    /// <param name="circle">The circle; WinUI gives the keyboard only to a stop of Tab.</param>
    /// <param name="how">Whether with the mouse or the keyboard.</param>
    private void GoTo(RadioButton circle, FocusState how)
    {
        circle.IsTabStop = true;
        circle.Focus(how);
        SetStops();
    }

    /// <summary>A circle was picked by itself: a click right on it, the space bar, or a screen reader.</summary>
    /// <remarks>
    /// A click checks a circle that does not have the keyboard: pressed, it would have taken it, but WinUI gives it only to stops
    /// of Tab, and that is the row's chosen circle.
    /// </remarks>
    /// <param name="sender">The circle.</param>
    /// <param name="e">Unused.</param>
    private void Circle_Checked(object sender, RoutedEventArgs e)
    {
        if (!showing && sender is RadioButton { Tag: Cell at } circle)
        {
            Pick(at.Row, at.Column, circle.FocusState == FocusState.Unfocused ? FocusState.Pointer : circle.FocusState);
        }
    }

    /// <summary>The arrow keys on a circle (see the class remarks); any other key is the page's.</summary>
    /// <param name="sender">The table.</param>
    /// <param name="e">The key.</param>
    private void CircleTable_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (source is null || (e.OriginalSource as FrameworkElement)?.Tag is not Cell(var row, var column))
        {
            return;
        }

        int side = e.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, _ => 0 };
        int down = e.Key switch { VirtualKey.Up => -1, VirtualKey.Down => 1, _ => 0 };
        if (side == 0 && down == 0)
        {
            return;
        }

        // Taken also where there is nowhere to go: WinUI's own arrow keys would walk through the whole group instead.
        e.Handled = true;
        if (side != 0)
        {
            for (int next = column + side; next >= 0 && next < circles.GetLength(1); next += side)
            {
                if (circles[row, next] is not null)
                {
                    Pick(row, next, FocusState.Keyboard);
                    return;
                }
            }

            return;
        }

        int to = row + down;
        if (to < 0 || to >= circles.GetLength(0))
        {
            return;
        }

        if (source.OneChoice)
        {
            Pick(to, column, FocusState.Keyboard);
        }
        else if (StopOf(new Cell(to, column)) is { } stop)
        {
            GoTo(stop, FocusState.Keyboard);
        }
    }

    /// <summary>What applies changed: the circles follow.</summary>
    /// <param name="sender">The view model.</param>
    /// <param name="e">Unused.</param>
    private void Source_Changed(object? sender, EventArgs e) => ShowChoices();
}
