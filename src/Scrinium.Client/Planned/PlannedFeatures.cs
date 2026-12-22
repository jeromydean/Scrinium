namespace Scrinium.Client.Planned;

/// <summary>
/// Every planned part the desktop app shows disabled (UI-28), with the PLAN items behind it. The one
/// place this wording lives. When an item ships, it removes its entries here and enables its controls;
/// <c>docker/ui-live-check.ps1</c> fails while an entry names an item that is no longer open in PLAN.md.
/// </summary>
public static class PlannedFeatures
{
  // Rail
  /// <summary>The rail's Home.</summary>
  public static PlannedFeature Home { get; } = new("Home", "Key figures, saved searches, your uploads and recent documents", ["UI-23"]);

  /// <summary>The rail's Open.</summary>
  public static PlannedFeature OpenDocuments { get; } = new("Open", "Documents open as tabs, side by side", ["UI-18"]);

  /// <summary>The rail's Saved.</summary>
  public static PlannedFeature Saved { get; } = new("Saved", "Your saved searches", ["SEARCH-18"]);

  /// <summary>The rail's Tags.</summary>
  public static PlannedFeature Tags { get; } = new("Tags", "Tags and the documents that carry them", ["LATER-1", "UI-22"]);

  /// <summary>The rail's Inbox.</summary>
  public static PlannedFeature Inbox { get; } = new("Inbox", "Documents that still need someone", ["INBOX-1"]);

  /// <summary>The rail's Processing.</summary>
  public static PlannedFeature Processing { get; } = new("Processing", "Uploads, their processing stages and failures", ["UI-20"]);

  /// <summary>The rail's Audit.</summary>
  public static PlannedFeature Audit { get; } = new("Audit", "Who read and changed what, and when", ["AUDIT-2"]);

  /// <summary>The rail's Admin.</summary>
  public static PlannedFeature Admin { get; } = new("Admin", "Settings: groups and permissions, tags, document types, fields", ["UI-22"]);

  // Top bar
  /// <summary>The scope picker left of the search box.</summary>
  public static PlannedFeature SearchScope { get; } = new("Search scope", "Search all documents, a saved search, a record or a tag", ["SEARCH-21"]);

  /// <summary>The notifications bell.</summary>
  public static PlannedFeature Notifications { get; } = new("Notifications", "Failed uploads, mentions and tasks", ["NOTIFY-1"]);

  /// <summary>The help menu.</summary>
  public static PlannedFeature Help { get; } = new("Help", "Keyboard shortcuts, search syntax and about", ["HELP-1"]);

  // Status bar
  /// <summary>The search index status.</summary>
  public static PlannedFeature IndexStatus { get; } = new("Search index status", "Whether the search index has caught up with the latest changes", ["UI-29"]);

  /// <summary>The session timer.</summary>
  public static PlannedFeature SessionTimer { get; } = new("Session timer", "When your session renews", ["UI-29"]);

  // Filter panel
  /// <summary>The filter panel's saved searches.</summary>
  public static PlannedFeature SavedSearches { get; } = new("Saved searches", "Run a saved query with its filters again", ["SEARCH-18"]);

  /// <summary>The document type filter.</summary>
  public static PlannedFeature DocumentType { get; } = new("Document type", "Filter by the document's type", ["ING-2"]);

  /// <summary>The uploaded-by filter.</summary>
  public static PlannedFeature UploadedBy { get; } = new("Uploaded by", "Filter by who uploaded, you included", ["UI-11"]);

  /// <summary>The tags filter.</summary>
  public static PlannedFeature TagsFilter { get; } = new("Tags", "Filter by the documents' tags", ["LATER-1"]);

  // Results
  /// <summary>Matching pages and search time beside the result count.</summary>
  public static PlannedFeature MatchingPages { get; } = new("Matching pages and search time", "How many pages match and how long the search took", ["SEARCH-22"]);

  /// <summary>The table view of the results.</summary>
  public static PlannedFeature TableView { get; } = new("Table view", "Results as a table with sortable columns", ["UI-30"]);

  /// <summary>The grid view of the results.</summary>
  public static PlannedFeature GridView { get; } = new("Grid view", "Results as a grid of thumbnails", ["UI-30"]);

  /// <summary>Saving the current search.</summary>
  public static PlannedFeature SaveSearch { get; } = new("Save this search", "Save the query and filters to run again", ["SEARCH-18"]);

  /// <summary>Exporting the results.</summary>
  public static PlannedFeature ExportResults { get; } = new("Export results", "The results' facts as a CSV file", ["EXPORT-1"]);

  /// <summary>The check box on a result row.</summary>
  public static PlannedFeature SelectResult { get; } = new("Select this result", "Select results for bulk actions", ["UI-26"]);

  // Preview
  /// <summary>Opening the previewed document beside the open ones.</summary>
  public static PlannedFeature OpenBeside { get; } = new("Open beside", "Open next to the documents already open", ["UI-19"]);

  /// <summary>Opening the previewed document in its own window.</summary>
  public static PlannedFeature NewWindow { get; } = new("New window", "Open in a window of its own", ["UI-19"]);

  /// <summary>The preview's Hits tab.</summary>
  public static PlannedFeature HitsTab { get; } = new("Hits", "Every matching page, to jump between hits", ["SEARCH-17"]);

  /// <summary>The preview's Details tab.</summary>
  public static PlannedFeature DetailsTab { get; } = new("Details", "Document facts, file metadata, page text and access", ["UI-14"]);

  /// <summary>The preview's Similar tab.</summary>
  public static PlannedFeature SimilarTab { get; } = new("Similar", "Documents like this one", ["SEARCH-19"]);

  // Viewer
  /// <summary>Zooming out.</summary>
  public static PlannedFeature ZoomOut { get; } = new("Zoom out", "Make the page smaller", ["UI-18"]);

  /// <summary>Zooming in.</summary>
  public static PlannedFeature ZoomIn { get; } = new("Zoom in", "Make the page larger", ["UI-18"]);

  /// <summary>Fitting the page to the width.</summary>
  public static PlannedFeature FitWidth { get; } = new("Fit width", "Fit the page to the viewer's width", ["UI-18"]);

  /// <summary>Rotating the page.</summary>
  public static PlannedFeature Rotate { get; } = new("Rotate", "Turn the page a quarter turn", ["UI-18"]);

  /// <summary>Finding words in the open document.</summary>
  public static PlannedFeature FindInDocument { get; } = new("Find in document", "Find words in this document and jump between them", ["UI-18"]);

  /// <summary>Selectable OCR text over scanned pages.</summary>
  public static PlannedFeature OcrTextLayer { get; } = new("Selectable OCR text", "Select and copy the text of scanned pages", ["VIEW-2"]);

  /// <summary>Downloading the document.</summary>
  public static PlannedFeature Download { get; } = new("Download", "The original file, or the whole document as one PDF", ["ASM-2"]);

  /// <summary>The viewer's details panel.</summary>
  public static PlannedFeature DetailsPanel { get; } = new("Details panel", "Document facts, file metadata, page text and access beside the page", ["UI-14"]);

  /// <summary>Every planned part, in the order above.</summary>
  public static IReadOnlyList<PlannedFeature> All { get; } =
  [
    Home, OpenDocuments, Saved, Tags, Inbox, Processing, Audit, Admin,
    SearchScope, Notifications, Help,
    IndexStatus, SessionTimer,
    SavedSearches, DocumentType, UploadedBy, TagsFilter,
    MatchingPages, TableView, GridView, SaveSearch, ExportResults, SelectResult,
    OpenBeside, NewWindow, HitsTab, DetailsTab, SimilarTab,
    ZoomOut, ZoomIn, FitWidth, Rotate, FindInDocument, OcrTextLayer, Download, DetailsPanel,
  ];
}