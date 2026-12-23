namespace Scrinium.Client.Api;

/// <summary>A document's title and type with their version (POC-5): a save's answer, or the current values after a conflict.</summary>
/// <param name="PropertiesVersion">The version, sent back as <c>If-Match</c>.</param>
/// <param name="Title">The title, or <c>null</c>.</param>
/// <param name="DocumentType">The type, or <c>null</c>.</param>
/// <param name="PropertiesChangedAt">When they last changed, or <c>null</c>.</param>
/// <param name="PropertiesChangedBy">"You", the person's name, or <c>null</c>.</param>
public sealed record BundleProperties(
  long PropertiesVersion,
  string? Title,
  BundleDocumentType? DocumentType,
  DateTimeOffset? PropertiesChangedAt,
  string? PropertiesChangedBy);