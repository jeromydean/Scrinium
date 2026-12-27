using Scrinium.Client.Preferences;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// How wide each column of the results table is, and which ones show (UI-47): one value for the header and every row, so they
/// line up. Title takes the space the others leave. While that is less than <see cref="MinTitleWidth"/>, whole columns are
/// left out, the least important first; if it still isn't enough, the ones that always show go back to their default widths.
/// </summary>
public sealed class ResultTableLayout
{
  /// <summary>The narrowest Title gets while another column could give way.</summary>
  public const int MinTitleWidth = 200;

  /// <summary>The columns that give way in a narrow table, the first one first.</summary>
  public static readonly IReadOnlyList<ResultTableColumn> HideOrder =
  [
    ResultTableColumn.Author,
    ResultTableColumn.DocumentDate,
    ResultTableColumn.AssignedTo,
    ResultTableColumn.Due,
    ResultTableColumn.Tags,
    ResultTableColumn.DocumentType,
    ResultTableColumn.Status,
    ResultTableColumn.Uploaded,
  ];

  private static readonly ResultTableColumn[] Columns = Enum.GetValues<ResultTableColumn>();

  // By column; 0 for one that doesn't show.
  private readonly double[] _widths;

  private ResultTableLayout(double[] widths) => _widths = widths;

  /// <summary>Lays the columns out.</summary>
  /// <param name="available">The width all columns have together; 0 before the table is laid out, when every used column shows.</param>
  /// <param name="unused">The columns that don't show at any width, because no document uses them (WORK-1).</param>
  /// <param name="chosen">The widths the person chose.</param>
  /// <exception cref="ArgumentNullException"><paramref name="unused"/> or <paramref name="chosen"/> is null.</exception>
  public static ResultTableLayout For(double available, IReadOnlyCollection<ResultTableColumn> unused, ResultTableColumnWidths chosen)
  {
    ArgumentNullException.ThrowIfNull(unused);
    ArgumentNullException.ThrowIfNull(chosen);
    double[] widths = new double[Columns.Length];
    foreach (ResultTableColumn column in Columns)
    {
      if (column != ResultTableColumn.Title && !unused.Contains(column))
      {
        ResultTableColumnLimits limits = ResultTableColumnLimits.Of(column);
        widths[(int)column] = Math.Clamp(chosen.Of(column) ?? limits.Default, limits.Min, limits.Max);
      }
    }

    if (available <= 0)
    {
      widths[(int)ResultTableColumn.Title] = MinTitleWidth;
      return new ResultTableLayout(widths);
    }

    foreach (ResultTableColumn column in HideOrder)
    {
      if (available - widths.Sum() >= MinTitleWidth)
      {
        break;
      }

      widths[(int)column] = 0;
    }

    if (available - widths.Sum() < MinTitleWidth)
    {
      foreach (ResultTableColumn column in Columns.Where(c => widths[(int)c] > 0))
      {
        widths[(int)column] = Math.Min(widths[(int)column], ResultTableColumnLimits.Of(column).Default);
      }
    }

    widths[(int)ResultTableColumn.Title] = Math.Max(available - widths.Sum(), 0);
    return new ResultTableLayout(widths);
  }

  /// <summary>Returns a column's width, 0 for one that doesn't show.</summary>
  /// <param name="column">The column.</param>
  public double WidthOf(ResultTableColumn column) => _widths[(int)column];

  /// <summary>Returns whether a column shows.</summary>
  /// <param name="column">The column.</param>
  public bool Shows(ResultTableColumn column) => column == ResultTableColumn.Title || WidthOf(column) > 0;

  /// <summary>
  /// Returns the widest a column can be dragged: its own limit, or where Title is down to <see cref="MinTitleWidth"/>, so
  /// that no other column has to give way.
  /// </summary>
  /// <param name="column">A column that shows; not Title.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> has no width of its own.</exception>
  public double MaxWidthOf(ResultTableColumn column)
  {
    double room = Math.Max(WidthOf(ResultTableColumn.Title) - MinTitleWidth, 0);
    return Math.Min(WidthOf(column) + room, ResultTableColumnLimits.Of(column).Max);
  }

  /// <summary>Returns whether another layout gives every column the same width.</summary>
  /// <param name="other">The other layout.</param>
  /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
  public bool IsSameAs(ResultTableLayout other)
  {
    ArgumentNullException.ThrowIfNull(other);
    return _widths.AsSpan().SequenceEqual(other._widths);
  }
}