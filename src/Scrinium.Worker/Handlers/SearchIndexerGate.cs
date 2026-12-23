using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Holds the search indexer back while it has nowhere to write (ADMIN-1): before the live mapping was checked,
/// and while it is out of date unless a rebuild is building its replacement.
/// </summary>
public sealed class SearchIndexerGate : IOutboxConsumerGate
{
  private readonly SearchMappingState _mapping;
  private readonly ISearchIndexRebuildRepository _rebuilds;

  /// <summary>Creates the gate.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexerGate(SearchMappingState mapping, ISearchIndexRebuildRepository rebuilds)
  {
    ArgumentNullException.ThrowIfNull(mapping);
    ArgumentNullException.ThrowIfNull(rebuilds);
    _mapping = mapping;
    _rebuilds = rebuilds;
  }

  /// <inheritdoc />
  public string Consumer => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  public async Task<bool> IsOpenAsync(CancellationToken ct = default) =>
    _mapping.Status switch
    {
      SearchMappingStatus.UpToDate => true,
      SearchMappingStatus.OutOfDate => await _rebuilds.GetActiveAsync(ct) is { WritesToTarget: true },
      _ => false,
    };
}