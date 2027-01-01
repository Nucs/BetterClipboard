using BetterClipboard.Core.Localization;

namespace BetterClipboard.App.ViewModels;

/// <summary>A row of a table of circles.</summary>
/// <param name="Label">What the row is about, in the interface language.</param>
/// <param name="IsHeading">Whether the row speaks for the rows under it: drawn bold, and they stand a step to the right of it.</param>
/// <param name="Columns">The columns the row has a circle in; <see langword="null"/> for all of them.</param>
public sealed record CircleRow(string Label, bool IsHeading = false, IReadOnlyList<int>? Columns = null)
{
    /// <summary>Whether the row has a circle in a column.</summary>
    /// <param name="column">The column.</param>
    /// <returns><see langword="true"/> when it can be chosen there.</returns>
    public bool Has(int column) => Columns is null || Columns.Contains(column);
}

/// <summary>
/// A table of circles as a view model (<see cref="Controls.CircleTable"/> draws it): one choice per row, or one for the whole
/// table. Settings › Panel uses it for the places of a card's parts, the places of titles and the sides of a card's lines, the
/// title dialog for one card's title (CLAUDE.md §2.73, §2.87).
/// </summary>
/// <remarks>
/// <para>
/// It holds what is chosen and says when that changed; what a choice means is the owner's. A click goes to the owner through the
/// constructor's callback, which saves it and shows what applies then (<see cref="Show"/>), so the circles never say anything
/// else than the settings do.
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed class CircleTableViewModel : ISearchableItem
{
    /// <summary>Called when the user picks a circle: its row and its column.</summary>
    private readonly Action<int, int> chosen;

    /// <summary>The column chosen in each row; -1 for none.</summary>
    private readonly int[] choices;

    /// <summary>Creates a table with nothing chosen until <see cref="Show"/>.</summary>
    /// <param name="name">The table's name for screen readers, in the interface language.</param>
    /// <param name="columns">The columns' headings, in the interface language.</param>
    /// <param name="rows">The rows, from top to bottom.</param>
    /// <param name="chosen">Called when the user picks a circle: its row and its column.</param>
    /// <param name="oneChoice">Whether all circles of the table are one choice; otherwise each row is one.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public CircleTableViewModel(string name, IReadOnlyList<string> columns, IReadOnlyList<CircleRow> rows, Action<int, int> chosen, bool oneChoice = false)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(chosen);
        Name = name;
        Columns = columns;
        Rows = rows;
        OneChoice = oneChoice;
        this.chosen = chosen;
        choices = new int[rows.Count];
        Array.Fill(choices, -1);
    }

    /// <summary>Raised after <see cref="Show"/> changed what is chosen.</summary>
    public event EventHandler? Changed;

    /// <summary>The table's name for screen readers.</summary>
    public string Name { get; }

    /// <summary>The columns' headings.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>The rows.</summary>
    public IReadOnlyList<CircleRow> Rows { get; }

    /// <summary>Whether all circles of the table are one choice.</summary>
    public bool OneChoice { get; }

    /// <inheritdoc />
    public IEnumerable<string> SearchTexts => [Name, .. Rows.Select(row => row.Label), .. Columns];

    /// <summary>The column chosen in a row.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The column, or <see langword="null"/>: a mix of its rows for a heading, or another row's circle in a table of one choice.</returns>
    public int? ChosenIn(int row) => choices[row] is var column and >= 0 ? column : null;

    /// <summary>What a circle is called where it stands alone, as for a screen reader: "Time: Below".</summary>
    /// <param name="row">Its row.</param>
    /// <param name="column">Its column.</param>
    /// <returns>The name, in the interface language.</returns>
    public string NameOf(int row, int column) => UiText.Format($"{Rows[row].Label}: {Columns[column]}");

    /// <summary>The user picked a circle: told to the owner, unless it is chosen already.</summary>
    /// <param name="row">Its row.</param>
    /// <param name="column">Its column; one the row has no circle in is ignored.</param>
    public void Choose(int row, int column)
    {
        if (Rows[row].Has(column) && choices[row] != column)
        {
            chosen(row, column);
        }
    }

    /// <summary>Shows what applies now. Raises <see cref="Changed"/> only when anything differs from what is shown.</summary>
    /// <param name="columns">The column chosen in each row, or <see langword="null"/> for none; one per row.</param>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="columns"/> does not have one entry per row.</exception>
    public void Show(IReadOnlyList<int?> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count != choices.Length)
        {
            throw new ArgumentException("One entry per row.", nameof(columns));
        }

        bool changed = false;
        for (int row = 0; row < choices.Length; row++)
        {
            int column = columns[row] ?? -1;
            changed |= choices[row] != column;
            choices[row] = column;
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Shows the one choice of a table that has one (<see cref="OneChoice"/>).</summary>
    /// <param name="row">Its row.</param>
    /// <param name="column">Its column.</param>
    public void ShowOne(int row, int column) => Show(Enumerable.Range(0, choices.Length).Select(each => each == row ? column : (int?)null).ToArray());
}
