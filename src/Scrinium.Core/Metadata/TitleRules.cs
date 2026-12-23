namespace Scrinium.Core.Metadata;

/// <summary>Validates a document title (TITLE-1, POC-5): trimmed, up to 200 characters, no control characters; blank clears it.</summary>
public static class TitleRules
{
  /// <summary>The longest title.</summary>
  public const int MaxLength = 200;

  /// <summary>Checks a title; <c>null</c> or blank is valid and means "no title".</summary>
  /// <returns>An error message for a 400, or <c>null</c> when the title is valid.</returns>
  public static string? Validate(string? title) => ListText.ValidateText(title, MaxLength, required: false, "title");
}