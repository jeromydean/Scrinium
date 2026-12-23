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

  /// <summary>The rail's Saved.</summary>
  public static PlannedFeature Saved { get; } = new("Saved", "Your saved searches", ["SEARCH-18"]);

  /// <summary>The rail's Tags.</summary>
  public static PlannedFeature Tags { get; } = new("Tags", "Tags and the documents that carry them", ["LATER-1", "UI-22"]);

  /// <summary>The rail's Inbox.</summary>
  public static PlannedFeature Inbox { get; } = new("Inbox", "Documents that still need someone", ["INBOX-1"]);

  /// <summary>The rail's Audit.</summary>
  public static PlannedFeature Audit { get; } = new("Audit", "Who read and changed what, and when", ["AUDIT-2"]);

  /// <summary>The rail's Admin.</summary>
  public static PlannedFeature Admin { get; } = new("Admin", "Settings for administrators: users and groups, roles, tags, document types, fields", ["UI-22"]);

  // Settings area's navigation (ADMIN-1 builds System status and Search index; UI-22 the rest)
  /// <summary>Settings: Preferences.</summary>
  public static PlannedFeature SettingsPreferences { get; } = new("Preferences", "Theme, page size, default sort and your dashboard", ["PREF-1"]);
  /// <summary>Settings: Notifications.</summary>
  public static PlannedFeature SettingsNotifications { get; } = new("Notifications", "Which events notify you, and how", ["NOTIFY-1"]);
  /// <summary>Settings: Saved searches.</summary>
  public static PlannedFeature SettingsSavedSearches { get; } = new("Saved searches", "Rename and delete your saved searches", ["SEARCH-18"]);
  /// <summary>Settings: Users and groups.</summary>
  public static PlannedFeature SettingsUsersAndGroups { get; } = new("Users and groups", "People and groups from the identity provider", ["UI-22"]);
  /// <summary>Settings: Roles and permissions.</summary>
  public static PlannedFeature SettingsRoles { get; } = new("Roles and permissions", "Which roles may do what, and who has them", ["UI-22"]);
  /// <summary>Settings: Tags.</summary>
  public static PlannedFeature SettingsTags { get; } = new("Tags", "The tags documents can carry", ["LATER-1"]);
  /// <summary>Settings: Document types.</summary>
  public static PlannedFeature SettingsDocumentTypes { get; } = new("Document types", "The types a document can have", ["ING-2"]);
  /// <summary>Settings: Fields.</summary>
  public static PlannedFeature SettingsFields { get; } = new("Fields", "Typed fields on documents", ["FIELD-1"]);
  /// <summary>Settings: Access rules.</summary>
  public static PlannedFeature SettingsAccessRules { get; } = new("Access rules", "Default access for new uploads from their tags", ["SEC-5"]);
  /// <summary>Settings: Retention and legal hold.</summary>
  public static PlannedFeature SettingsRetention { get; } = new("Retention and legal hold", "How long documents are kept, and holds that stop deletion", ["RET-1"]);
  /// <summary>Settings: Import sources.</summary>
  public static PlannedFeature SettingsImportSources { get; } = new("Import sources", "Watched folders, scanner folders and an email inbox", ["IMPORT-1"]);
  /// <summary>Settings: Workflows.</summary>
  public static PlannedFeature SettingsWorkflows { get; } = new("Workflows", "Rules that act when documents arrive or change", ["LATER-2"]);
  /// <summary>Settings: Audit log.</summary>
  public static PlannedFeature SettingsAuditLog { get; } = new("Audit log", "Who read and changed what, and when", ["AUDIT-2"]);
  /// <summary>Settings: Licenses and about.</summary>
  public static PlannedFeature SettingsAbout { get; } = new("Licenses and about", "The version, licenses and third-party notices", ["HELP-1"]);
  // Top bar
  /// <summary>The scope picker left of the search box.</summary>
  public static PlannedFeature SearchScope { get; } = new("Search scope", "Search all documents, a saved search, a record or a tag", ["SEARCH-21"]);

  /// <summary>The notifications bell.</summary>
  public static PlannedFeature Notifications { get; } = new("Notifications", "Failed uploads, mentions and tasks", ["NOTIFY-1"]);

  /// <summary>The help menu.</summary>
  public static PlannedFeature Help { get; } = new("Help", "Keyboard shortcuts, search syntax and about", ["HELP-1"]);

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
  /// <summary>The preview's Similar tab.</summary>
  public static PlannedFeature SimilarTab { get; } = new("Similar", "Documents like this one", ["SEARCH-19"]);

  // Viewer
  /// <summary>Downloading the document.</summary>
  public static PlannedFeature Download { get; } = new("Download", "The original file, or the whole document as one PDF", ["ASM-2"]);

  // Inspector (UI-14)
  /// <summary>The inspector's edit button: the document's title.</summary>
  public static PlannedFeature EditTitle { get; } = new("Edit title", "Give the document a title of its own", ["TITLE-1"]);

  /// <summary>The inspector's link button: link the document to a record.</summary>
  public static PlannedFeature LinkToRecord { get; } = new("Link to a record", "Link the document to a record, such as a case or a customer", ["REC-1"]);

  /// <summary>The inspector's Versions tab.</summary>
  public static PlannedFeature VersionsTab { get; } = new("Versions", "Earlier versions of the document, each one viewable", ["DOC-3"]);

  /// <summary>The inspector's Notes tab.</summary>
  public static PlannedFeature NotesTab { get; } = new("Notes", "Notes on the document, with mentions", ["NOTE-1"]);

  /// <summary>The inspector's History tab.</summary>
  public static PlannedFeature HistoryTab { get; } = new("History", "Who read and changed the document, and when", ["AUDIT-2"]);

  /// <summary>The Details tab's Classification section.</summary>
  public static PlannedFeature Classification { get; } = new("Classification", "Document type, date and tags", ["ING-2", "LATER-1"]);

  /// <summary>The Details tab's Fields section.</summary>
  public static PlannedFeature Fields { get; } = new("Fields", "Typed fields set by your administrators", ["FIELD-1"]);

  /// <summary>The Details tab's Retention section.</summary>
  public static PlannedFeature Retention { get; } = new("Retention", "How long the document is kept, and legal holds", ["RET-1"]);

  // Processing screen
  /// <summary>The Processing screen's Upload a folder.</summary>
  public static PlannedFeature UploadFolder { get; } = new("Upload a folder", "Upload a folder, large files resumably", ["STOR-3"]);

  /// <summary>The Processing screen's Import sources.</summary>
  public static PlannedFeature ImportSources { get; } = new("Import sources", "Watched folders, scanner folders and an email inbox", ["IMPORT-1"]);

  /// <summary>The drop zone's access and tags new uploads get.</summary>
  public static PlannedFeature UploadDefaults { get; } = new("New uploads get", "The access and tags new uploads get, from tag rules", ["SEC-5"]);

  /// <summary>The timeline's access and tags applied at upload.</summary>
  public static PlannedFeature AppliedAtUpload { get; } = new("Applied at upload", "The access and tags the upload got", ["SEC-5"]);

  /// <summary>Every planned part, in the order above.</summary>
  public static IReadOnlyList<PlannedFeature> All { get; } =
  [
    Home, Saved, Tags, Inbox, Audit, Admin,
    SettingsPreferences, SettingsNotifications, SettingsSavedSearches, SettingsUsersAndGroups, SettingsRoles, SettingsTags,
    SettingsDocumentTypes, SettingsFields, SettingsAccessRules, SettingsRetention, SettingsImportSources, SettingsWorkflows,
    SettingsAuditLog, SettingsAbout,
    SearchScope, Notifications, Help,
    SavedSearches, DocumentType, UploadedBy, TagsFilter,
    TableView, GridView, SaveSearch, ExportResults, SelectResult,
    SimilarTab,
    Download,
    EditTitle, LinkToRecord, VersionsTab, NotesTab, HistoryTab, Classification, Fields, Retention,
    UploadFolder, ImportSources, UploadDefaults, AppliedAtUpload,
  ];
}