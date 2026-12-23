namespace Scrinium.Core.Models;

/// <summary>One field of a bundle's properties that changed (POC-5), as its <c>BundlePropertiesChanged</c> event records it.</summary>
/// <param name="Field"><see cref="TitleField"/> or <see cref="DocumentTypeField"/>.</param>
/// <param name="Old">The value before (a type's id as text), or <c>null</c>.</param>
/// <param name="New">The value after, or <c>null</c>.</param>
public sealed record PropertyChange(string Field, string? Old, string? New)
{
  /// <summary>The title field's name.</summary>
  public const string TitleField = "title";

  /// <summary>The document type field's name.</summary>
  public const string DocumentTypeField = "documentType";
}