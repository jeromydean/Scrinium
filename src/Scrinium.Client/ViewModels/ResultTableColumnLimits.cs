namespace Scrinium.Client.ViewModels;

/// <summary>How wide a column of the results table is without a choice, and how narrow and wide it can be made (UI-47).</summary>
/// <param name="Default">The width without a choice.</param>
/// <param name="Min">The narrowest width.</param>
/// <param name="Max">The widest width.</param>
public readonly record struct ResultTableColumnLimits(int Default, int Min, int Max)
{
  /// <summary>Returns a column's limits.</summary>
  /// <param name="column">The column; not Title, which takes the space the others leave.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> has no width of its own.</exception>
  public static ResultTableColumnLimits Of(ResultTableColumn column) => column switch
  {
    ResultTableColumn.FileType => new(64, 48, 160),
    ResultTableColumn.Number => new(80, 56, 240),
    ResultTableColumn.Tags => new(160, 80, 600),
    ResultTableColumn.DocumentType => new(140, 80, 400),
    ResultTableColumn.Status => new(130, 80, 300),
    ResultTableColumn.AssignedTo => new(130, 80, 400),
    ResultTableColumn.Due => new(96, 72, 200),
    ResultTableColumn.DocumentDate => new(96, 72, 200),
    ResultTableColumn.Pages => new(64, 56, 160),
    ResultTableColumn.Author => new(150, 80, 500),
    ResultTableColumn.Uploaded => new(104, 80, 240),
    _ => throw new ArgumentOutOfRangeException(nameof(column), column, "The column has no width of its own."),
  };

  /// <summary>Returns whether a saved width can be used.</summary>
  /// <param name="width">The width.</param>
  public bool Allows(int width) => width >= Min && width <= Max;
}