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
  /// <summary>A change of the title only.</summary>
  public static BundlePropertiesChange OfTitle(string? title) => new(true, title, false, null);

  /// <summary>A change of the document type only.</summary>
  public static BundlePropertiesChange OfDocumentType(Identity? documentTypeId) => new(false, null, true, documentTypeId);

  /// <summary><c>true</c> when the change sets no field.</summary>
  public bool IsEmpty => !SetsTitle && !SetsDocumentType;
}