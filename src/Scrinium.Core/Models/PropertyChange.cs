namespace Scrinium.Core.Models;

/// <summary>One field of a bundle's properties that changed (POC-5), as its <c>BundlePropertiesChanged</c> event records it.</summary>
/// <param name="Field">One of the field names below.</param>
/// <param name="Old">The value before (an id as text, a day as <c>yyyy-MM-dd</c>), or <c>null</c>.</param>
/// <param name="New">The value after, or <c>null</c>.</param>
public sealed record PropertyChange(string Field, string? Old, string? New)
{
  /// <summary>The title field's name.</summary>
  public const string TitleField = "title";

  /// <summary>The document type field's name.</summary>
  public const string DocumentTypeField = "documentType";

  /// <summary>The status field's name (WORK-1).</summary>
  public const string StatusField = "status";

  /// <summary>The assignee field's name (WORK-1).</summary>
  public const string AssignedToField = "assignedTo";

  /// <summary>The document date field's name (WORK-1).</summary>
  public const string DocumentDateField = "documentDate";

  /// <summary>The due date field's name (WORK-1).</summary>
  public const string DueDateField = "dueDate";

  /// <summary>The expiry date field's name (WORK-1).</summary>
  public const string ExpiresDateField = "expiresDate";
}