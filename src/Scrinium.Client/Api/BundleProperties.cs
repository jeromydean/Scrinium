namespace Scrinium.Client.Api;

/// <summary>A document's title, type and work properties with their version (POC-5): a save's answer, or the current values after a conflict.</summary>
/// <param name="PropertiesVersion">The version, sent back as <c>If-Match</c>.</param>
/// <param name="Title">The title, or <c>null</c>.</param>
/// <param name="DocumentType">The type, or <c>null</c>.</param>
/// <param name="PropertiesChangedAt">When they last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">"You", the person's name, or <c>null</c>.</param>
/// <param name="Status">The status (WORK-1), or <c>null</c>.</param>
/// <param name="AssignedTo">Whom it is assigned to (WORK-1), or <c>null</c>.</param>
/// <param name="DocumentDate">What the document is dated (WORK-1), or <c>null</c>.</param>
/// <param name="DueDate">When someone must have acted (WORK-1), or <c>null</c>.</param>
/// <param name="ExpiresDate">When it stops being valid (WORK-1), or <c>null</c>.</param>
public sealed record BundleProperties(
  long PropertiesVersion,
  string? Title,
  BundleDocumentType? DocumentType,
  DateTimeOffset? PropertiesChangedAt,
  string? PropertiesChangedBy,
  BundleStatus? Status = null,
  BundleAssignee? AssignedTo = null,
  DateOnly? DocumentDate = null,
  DateOnly? DueDate = null,
  DateOnly? ExpiresDate = null);