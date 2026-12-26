using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Metadata;

/// <summary>Every tag, document type and status by id, archived ones included (POC-5): what search hits resolve their ids with.</summary>
/// <param name="Tags">The tags by id.</param>
/// <param name="DocumentTypes">The document types by id.</param>
public sealed record ListNames(IReadOnlyDictionary<Identity, Tag> Tags, IReadOnlyDictionary<Identity, DocumentType> DocumentTypes)
{
  /// <summary>The statuses by id (WORK-1).</summary>
  public IReadOnlyDictionary<Identity, Status> Statuses { get; init; } = new Dictionary<Identity, Status>();

  /// <summary>What the status and date filters need to know: <paramref name="today"/> and every status's category.</summary>
  public SearchWorkContext WorkOn(DateOnly today) => new(today, Statuses.ToDictionary(s => s.Key.Value, s => s.Value.Category));

  /// <summary>No names.</summary>
  public static ListNames Empty { get; } = new(new Dictionary<Identity, Tag>(), new Dictionary<Identity, DocumentType>());
}