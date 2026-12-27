using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Preferences;

/// <summary>
/// The widths the person gave the results table's columns (UI-47), in pixels; <c>null</c> is the column's default. One
/// property per column, not a dictionary, so that two values with the same widths are equal and an unchanged one isn't saved.
/// Title has none: it takes the space the others leave.
/// </summary>
/// <param name="FileType">The file type's width.</param>
/// <param name="Number">The document number's width.</param>
/// <param name="Tags">The tags' width.</param>
/// <param name="DocumentType">The document type's width.</param>
/// <param name="Status">The status's width.</param>
/// <param name="AssignedTo">The assignee's width.</param>
/// <param name="Due">The due date's width.</param>
/// <param name="DocumentDate">The document date's width.</param>
/// <param name="Pages">The page count's width.</param>
/// <param name="Author">The author's width.</param>
/// <param name="Uploaded">The upload day's width.</param>
public sealed record ResultTableColumnWidths(
  int? FileType = null,
  int? Number = null,
  int? Tags = null,
  int? DocumentType = null,
  int? Status = null,
  int? AssignedTo = null,
  int? Due = null,
  int? DocumentDate = null,
  int? Pages = null,
  int? Author = null,
  int? Uploaded = null)
{
  /// <summary>Every column at its default width.</summary>
  public static ResultTableColumnWidths Default { get; } = new();

  /// <summary>Returns the width chosen for a column, or <c>null</c> for its default (always for Title).</summary>
  /// <param name="column">The column.</param>
  public int? Of(ResultTableColumn column) => column switch
  {
    ResultTableColumn.FileType => FileType,
    ResultTableColumn.Number => Number,
    ResultTableColumn.Tags => Tags,
    ResultTableColumn.DocumentType => DocumentType,
    ResultTableColumn.Status => Status,
    ResultTableColumn.AssignedTo => AssignedTo,
    ResultTableColumn.Due => Due,
    ResultTableColumn.DocumentDate => DocumentDate,
    ResultTableColumn.Pages => Pages,
    ResultTableColumn.Author => Author,
    ResultTableColumn.Uploaded => Uploaded,
    _ => null,
  };

  /// <summary>Returns a copy with another width for one column.</summary>
  /// <param name="column">The column; not Title.</param>
  /// <param name="width">The width, or <c>null</c> for the default.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> has no width of its own.</exception>
  public ResultTableColumnWidths With(ResultTableColumn column, int? width) => column switch
  {
    ResultTableColumn.FileType => this with { FileType = width },
    ResultTableColumn.Number => this with { Number = width },
    ResultTableColumn.Tags => this with { Tags = width },
    ResultTableColumn.DocumentType => this with { DocumentType = width },
    ResultTableColumn.Status => this with { Status = width },
    ResultTableColumn.AssignedTo => this with { AssignedTo = width },
    ResultTableColumn.Due => this with { Due = width },
    ResultTableColumn.DocumentDate => this with { DocumentDate = width },
    ResultTableColumn.Pages => this with { Pages = width },
    ResultTableColumn.Author => this with { Author = width },
    ResultTableColumn.Uploaded => this with { Uploaded = width },
    _ => throw new ArgumentOutOfRangeException(nameof(column), column, "The column has no width of its own."),
  };
}