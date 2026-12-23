namespace Scrinium.Core.Metadata;

/// <summary>Validates a document type's name and description (POC-5). Pure; each method returns a message for a 400.</summary>
public static class DocumentTypeRules
{
  /// <summary>The longest document type name.</summary>
  public const int MaxNameLength = 80;

  /// <summary>The longest description.</summary>
  public const int MaxDescriptionLength = 200;

  /// <summary>Checks a document type name.</summary>
  public static string? ValidateName(string? name) => ListText.ValidateName(name, MaxNameLength);

  /// <summary>Checks a description.</summary>
  public static string? ValidateDescription(string? description) => ListText.ValidateDescription(description, MaxDescriptionLength);
}