namespace Scrinium.Client.ViewModels;

/// <summary>A column of the results table (UI-47), in the order shown. The check box before them isn't one: its width never changes.</summary>
public enum ResultTableColumn
{
  /// <summary>The file type's badge.</summary>
  FileType,

  /// <summary>The document number.</summary>
  Number,

  /// <summary>The title, which takes the space the others leave.</summary>
  Title,

  /// <summary>The tags.</summary>
  Tags,

  /// <summary>The document type.</summary>
  DocumentType,

  /// <summary>The status.</summary>
  Status,

  /// <summary>Who the document is assigned to.</summary>
  AssignedTo,

  /// <summary>The due date.</summary>
  Due,

  /// <summary>The document date.</summary>
  DocumentDate,

  /// <summary>How many pages the document has.</summary>
  Pages,

  /// <summary>The file's author.</summary>
  Author,

  /// <summary>The upload's day.</summary>
  Uploaded,
}