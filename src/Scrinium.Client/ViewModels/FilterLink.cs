namespace Scrinium.Client.ViewModels;

/// <summary>A value shown somewhere in the app that filters the search when clicked (UI-46): a document type, a status, an assignee, an author or an uploader.</summary>
/// <param name="Kind">The filter it adds to.</param>
/// <param name="Text">The text shown.</param>
/// <param name="Value">What the filter needs: the type's or status's id, the author's exact name, or the uploader's or assignee's principal id.</param>
/// <param name="IsMe"><c>true</c> for the caller as uploader or assignee.</param>
/// <param name="StatusCategory">A status's category (WORK-1); <c>null</c> for the other filters.</param>
public sealed record FilterLink(SearchFilterKind Kind, string Text, string Value, bool IsMe = false, string? StatusCategory = null)
{
  /// <summary>The tooltip and accessible name, e.g. "Show documents by Smith".</summary>
  public string ToolTip => Kind switch
  {
    SearchFilterKind.DocumentType => "Show documents of type " + Text,
    SearchFilterKind.Author => "Show documents by " + Text,
    SearchFilterKind.UploadedBy => IsMe ? "Show documents you uploaded" : "Show documents uploaded by " + Text,
    SearchFilterKind.Status => "Show documents with status " + Text,
    SearchFilterKind.AssignedTo => IsMe ? "Show documents assigned to you" : "Show documents assigned to " + Text,
    _ => "Show documents with " + Text,
  };

  /// <summary>A link for a document type, or <c>null</c> without one.</summary>
  public static FilterLink? ForDocumentType(Guid? id, string? name) =>
    id is Guid typeId && !string.IsNullOrWhiteSpace(name) ? new FilterLink(SearchFilterKind.DocumentType, name, typeId.ToString()) : null;

  /// <summary>A link for a status (WORK-1).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public static FilterLink ForStatus(Guid id, string name, string category)
  {
    ArgumentNullException.ThrowIfNull(name);
    return new FilterLink(SearchFilterKind.Status, name, id.ToString(), StatusCategory: category);
  }

  /// <summary>A link for the person or group a document is assigned to (WORK-1).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
  public static FilterLink ForAssignee(Guid id, string name, bool isMe = false)
  {
    ArgumentNullException.ThrowIfNull(name);
    return new FilterLink(SearchFilterKind.AssignedTo, name, id.ToString(), isMe);
  }

  /// <summary>A link for an author, or <c>null</c> without one. The filter gets the name exactly as stored.</summary>
  /// <param name="storedName">The name as stored in the file's metadata.</param>
  /// <param name="shownName">The name as shown; <c>null</c> for the stored one without spaces around it.</param>
  public static FilterLink? ForAuthor(string? storedName, string? shownName = null) =>
    string.IsNullOrWhiteSpace(storedName) ? null : new FilterLink(SearchFilterKind.Author, shownName ?? storedName.Trim(), storedName);
}