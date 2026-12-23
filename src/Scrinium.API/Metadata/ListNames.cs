using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Metadata;

/// <summary>Every tag and document type by id, archived ones included (POC-5): what search hits resolve their ids with.</summary>
/// <param name="Tags">The tags by id.</param>
/// <param name="DocumentTypes">The document types by id.</param>
public sealed record ListNames(IReadOnlyDictionary<Identity, Tag> Tags, IReadOnlyDictionary<Identity, DocumentType> DocumentTypes)
{
  /// <summary>No names.</summary>
  public static ListNames Empty { get; } = new(new Dictionary<Identity, Tag>(), new Dictionary<Identity, DocumentType>());
}