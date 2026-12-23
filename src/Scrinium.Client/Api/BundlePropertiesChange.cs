namespace Scrinium.Client.Api;

/// <summary>The fields one save sets (POC-5); a field not set is left out of the request, so the server keeps it.</summary>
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

  /// <summary>A change of the title only.</summary>
  public static BundlePropertiesChange ForTitle(string? title) => new() { SetsTitle = true, Title = title };

  /// <summary>A change of the type only.</summary>
  public static BundlePropertiesChange ForDocumentType(Guid? documentTypeId) => new() { SetsDocumentType = true, DocumentTypeId = documentTypeId };
}