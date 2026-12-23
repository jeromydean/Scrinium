namespace Scrinium.Client.Api;

/// <summary>The document type and tags a new upload gets (POC-5): the Processing screen's "These uploads get" strip.</summary>
/// <param name="DocumentTypeId">The type, or <c>null</c> for none.</param>
/// <param name="TagIds">The tags; empty for none.</param>
public sealed record UploadChoice(Guid? DocumentTypeId, IReadOnlyList<Guid> TagIds)
{
  /// <summary>No type and no tags.</summary>
  public static UploadChoice None { get; } = new(null, []);

  /// <summary><c>true</c> when neither a type nor a tag is chosen.</summary>
  public bool IsEmpty => DocumentTypeId is null && TagIds.Count == 0;
}