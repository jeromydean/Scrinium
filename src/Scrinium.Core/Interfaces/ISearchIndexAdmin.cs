using Scrinium.Core.Search;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Manages the concrete search indexes behind the alias (ADMIN-1): creates and deletes them, changes their
/// settings and moves the alias. Search and the indexer never use a concrete name except the rebuild's target.
/// </summary>
public interface ISearchIndexAdmin
{
  /// <summary>The alias search and the indexer use.</summary>
  string AliasName { get; }

  /// <summary>The concrete index behind the alias, or <c>null</c> when the alias doesn't exist yet.</summary>
  Task<string?> GetLiveIndexAsync(CancellationToken ct = default);

  /// <summary><c>true</c> when the concrete index exists.</summary>
  Task<bool> IndexExistsAsync(string index, CancellationToken ct = default);

  /// <summary>Creates an empty concrete index from the current mapping.</summary>
  /// <exception cref="HttpRequestException">OpenSearch refused it.</exception>
  Task CreateIndexAsync(string index, int shards, int replicas, string refreshInterval, CancellationToken ct = default);

  /// <summary>Deletes a concrete index; one that doesn't exist is not an error.</summary>
  Task DeleteIndexAsync(string index, CancellationToken ct = default);

  /// <summary>The index's shards, replicas, refresh interval and creation time, or <c>null</c> when it doesn't exist.</summary>
  Task<SearchIndexSettings?> GetSettingsAsync(string index, CancellationToken ct = default);

  /// <summary>Changes the index's replicas and refresh interval.</summary>
  /// <exception cref="HttpRequestException">OpenSearch refused a value.</exception>
  Task UpdateSettingsAsync(string index, int replicas, string refreshInterval, CancellationToken ct = default);

  /// <summary>Makes everything written to the index searchable now.</summary>
  Task RefreshAsync(string index, CancellationToken ct = default);

  /// <summary>The index's health colour, or <c>null</c> when it doesn't exist.</summary>
  Task<IndexHealth?> GetHealthAsync(string index, CancellationToken ct = default);

  /// <summary>
  /// Waits up to <paramref name="timeout"/> for the index to reach <paramref name="atLeast"/> and returns the
  /// health it has then (which may still be worse).
  /// </summary>
  Task<IndexHealth> WaitForHealthAsync(string index, IndexHealth atLeast, TimeSpan timeout, CancellationToken ct = default);

  /// <summary>In one request, points the alias at <paramref name="toIndex"/> and away from <paramref name="fromIndex"/>.</summary>
  /// <exception cref="HttpRequestException">OpenSearch refused it; the alias is unchanged.</exception>
  Task MoveAliasAsync(string? fromIndex, string toIndex, CancellationToken ct = default);
}