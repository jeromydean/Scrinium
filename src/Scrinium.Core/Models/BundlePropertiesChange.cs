using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// The fields a properties save sets (POC-5): only those flagged are changed, so a field left out of the request
/// stays as it is, and one sent as <c>null</c> is cleared.
/// </summary>
/// <param name="SetsTitle">Whether the title is set.</param>
/// <param name="Title">The new title; <c>null</c> or blank clears it.</param>
/// <param name="SetsDocumentType">Whether the document type is set.</param>
/// <param name="DocumentTypeId">The new type, or <c>null</c> to clear it.</param>
public sealed record BundlePropertiesChange(bool SetsTitle, string? Title, bool SetsDocumentType, Identity? DocumentTypeId)
{
  /// <summary>A change that sets no field, to add fields to.</summary>
  public static BundlePropertiesChange Nothing { get; } = new(false, null, false, null);

  /// <summary>Whether the status is set (WORK-1). Setting only the type gives the status <see cref="Metadata.StatusRules.AfterTypeChange"/> says.</summary>
  public bool SetsStatus { get; init; }

  /// <summary>The new status, or <c>null</c> to clear it.</summary>
  public Identity? StatusId { get; init; }

  /// <summary>Whether the assignee is set (WORK-1).</summary>
  public bool SetsAssignedTo { get; init; }

  /// <summary>The user or group it is assigned to, or <c>null</c> for nobody.</summary>
  public Identity? AssignedToId { get; init; }

  /// <summary>Whether the document date is set (WORK-1).</summary>
  public bool SetsDocumentDate { get; init; }

  /// <summary>The day the document is dated, or <c>null</c> to clear it.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>Whether the due date is set (WORK-1).</summary>
  public bool SetsDueDate { get; init; }

  /// <summary>The day someone must act by, or <c>null</c> to clear it.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>Whether the expiry date is set (WORK-1).</summary>
  public bool SetsExpiresDate { get; init; }

  /// <summary>The last day the document is valid, or <c>null</c> to clear it.</summary>
  public DateOnly? ExpiresDate { get; init; }

  /// <summary>A change of the title only.</summary>
  public static BundlePropertiesChange OfTitle(string? title) => new(true, title, false, null);

  /// <summary>A change of the document type only.</summary>
  public static BundlePropertiesChange OfDocumentType(Identity? documentTypeId) => new(false, null, true, documentTypeId);

  /// <summary>A change of the status only.</summary>
  public static BundlePropertiesChange OfStatus(Identity? statusId) => Nothing with { SetsStatus = true, StatusId = statusId };

  /// <summary>A change of the assignee only.</summary>
  public static BundlePropertiesChange OfAssignedTo(Identity? principalId) => Nothing with { SetsAssignedTo = true, AssignedToId = principalId };

  /// <summary><c>true</c> when the change sets no field.</summary>
  public bool IsEmpty => !SetsTitle && !SetsDocumentType && !SetsStatus && !SetsAssignedTo && !SetsDocumentDate && !SetsDueDate && !SetsExpiresDate;
}