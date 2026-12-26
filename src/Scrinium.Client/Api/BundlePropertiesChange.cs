namespace Scrinium.Client.Api;

/// <summary>The fields one save sets (POC-5, WORK-1); a field not set is left out of the request, so the server keeps it.</summary>
public sealed record BundlePropertiesChange
{
  /// <summary><c>true</c> when the save sets the title.</summary>
  public bool SetsTitle { get; init; }

  /// <summary>The new title; <c>null</c> or blank clears it.</summary>
  public string? Title { get; init; }

  /// <summary><c>true</c> when the save sets the type.</summary>
  public bool SetsDocumentType { get; init; }

  /// <summary>The new type's id; <c>null</c> removes the type.</summary>
  public Guid? DocumentTypeId { get; init; }

  /// <summary><c>true</c> when the save sets the status.</summary>
  public bool SetsStatus { get; init; }

  /// <summary>The new status's id; <c>null</c> removes the status.</summary>
  public Guid? StatusId { get; init; }

  /// <summary><c>true</c> when the save sets the assignee.</summary>
  public bool SetsAssignedTo { get; init; }

  /// <summary>The person or group to assign it to; <c>null</c> for nobody.</summary>
  public Guid? AssignedToId { get; init; }

  /// <summary><c>true</c> when the save sets the document date.</summary>
  public bool SetsDocumentDate { get; init; }

  /// <summary>The new document date; <c>null</c> clears it.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary><c>true</c> when the save sets the due date.</summary>
  public bool SetsDueDate { get; init; }

  /// <summary>The new due date; <c>null</c> clears it.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary><c>true</c> when the save sets the expiry date.</summary>
  public bool SetsExpiresDate { get; init; }

  /// <summary>The new expiry date; <c>null</c> clears it.</summary>
  public DateOnly? ExpiresDate { get; init; }

  /// <summary><c>true</c> when the save sets nothing.</summary>
  public bool IsEmpty => !(SetsTitle || SetsDocumentType || SetsStatus || SetsAssignedTo || SetsDocumentDate || SetsDueDate || SetsExpiresDate);

  /// <summary>A change of the title only.</summary>
  public static BundlePropertiesChange ForTitle(string? title) => new() { SetsTitle = true, Title = title };

  /// <summary>A change of the type only.</summary>
  public static BundlePropertiesChange ForDocumentType(Guid? documentTypeId) => new() { SetsDocumentType = true, DocumentTypeId = documentTypeId };

  /// <summary>A change of the type and the status together, as Undo of a type change needs it.</summary>
  public static BundlePropertiesChange ForTypeAndStatus(Guid? documentTypeId, Guid? statusId) => ForDocumentType(documentTypeId) with { SetsStatus = true, StatusId = statusId };

  /// <summary>A change of the status only.</summary>
  public static BundlePropertiesChange ForStatus(Guid? statusId) => new() { SetsStatus = true, StatusId = statusId };

  /// <summary>A change of the assignee only.</summary>
  public static BundlePropertiesChange ForAssignee(Guid? principalId) => new() { SetsAssignedTo = true, AssignedToId = principalId };

  /// <summary>A change of the document date only.</summary>
  public static BundlePropertiesChange ForDocumentDate(DateOnly? day) => new() { SetsDocumentDate = true, DocumentDate = day };

  /// <summary>A change of the due date only.</summary>
  public static BundlePropertiesChange ForDueDate(DateOnly? day) => new() { SetsDueDate = true, DueDate = day };

  /// <summary>A change of the expiry date only.</summary>
  public static BundlePropertiesChange ForExpiresDate(DateOnly? day) => new() { SetsExpiresDate = true, ExpiresDate = day };
}