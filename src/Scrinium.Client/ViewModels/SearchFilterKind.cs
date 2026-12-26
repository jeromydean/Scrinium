namespace Scrinium.Client.ViewModels;

/// <summary>One filter of the filter panel, as a filter chip removes it.</summary>
public enum SearchFilterKind
{
  /// <summary>The file type check boxes.</summary>
  FileType,

  /// <summary>The upload preset or range.</summary>
  Uploaded,

  /// <summary>The creation range.</summary>
  Created,

  /// <summary>The document numbers.</summary>
  DocumentNumber,

  /// <summary>The author words.</summary>
  Author,

  /// <summary>The file name words.</summary>
  FileName,

  /// <summary>The document types (POC-5).</summary>
  DocumentType,

  /// <summary>The tags (POC-5).</summary>
  Tag,

  /// <summary>"Routed to me": documents carrying an Access tag the user's groups may remove (POC-5b).</summary>
  RoutedToMe,

  /// <summary>The uploaders (POC-6, UI-11).</summary>
  UploadedBy,

  /// <summary>The document statuses and their categories (WORK-1).</summary>
  Status,

  /// <summary>The people and groups documents are assigned to (WORK-1).</summary>
  AssignedTo,

  /// <summary>The document date (WORK-1).</summary>
  DocumentDate,

  /// <summary>The due date (WORK-1).</summary>
  Due,

  /// <summary>The expiry date (WORK-1).</summary>
  Expires,
}