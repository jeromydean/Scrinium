using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// The document type and tags a person picks for a new document as they upload it (POC-5). Only for an upload that
/// creates a bundle; set in the transaction that creates it.
/// </summary>
/// <param name="DocumentTypeId">The type, or <c>null</c> for none.</param>
/// <param name="TagIds">The tags; empty for none.</param>
public sealed record UploadProperties(Identity? DocumentTypeId, IReadOnlyList<Identity> TagIds)
{
  /// <summary>No type and no tags.</summary>
  public static UploadProperties None { get; } = new(null, []);

  /// <summary><c>true</c> when neither a type nor a tag is set.</summary>
  public bool IsEmpty => DocumentTypeId is null && TagIds.Count == 0;
}