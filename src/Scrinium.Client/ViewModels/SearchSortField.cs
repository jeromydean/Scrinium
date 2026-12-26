namespace Scrinium.Client.ViewModels;

/// <summary>What the results are sorted by (UI-30); the direction is separate (<see cref="SearchViewModel.IsSortDescending"/>).</summary>
public enum SearchSortField
{
  /// <summary>Best match first; it has no direction.</summary>
  Relevance,

  /// <summary>When the document was uploaded.</summary>
  Uploaded,

  /// <summary>The document number.</summary>
  DocumentNumber,

  /// <summary>The table's title: the document's own title, else its file's title or name.</summary>
  Title,

  /// <summary>The file author.</summary>
  Author,

  /// <summary>How many pages the document has.</summary>
  Pages,

  /// <summary>The file type label ("DOCX", "PDF").</summary>
  FileType,

  /// <summary>The due date (WORK-1).</summary>
  Due,

  /// <summary>The document date (WORK-1).</summary>
  DocumentDate,
}