using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// Asks for a search index rebuild (ADMIN-1) with the live index's settings as the defaults: what is left out
/// keeps the live index's shards, replicas and refresh interval. The very first index's settings come from
/// configuration; this never reads them.
/// </summary>
public sealed class SearchIndexRebuildRequester
{
  /// <summary>The settings when there is no live index yet.</summary>
  public static readonly SearchIndexSettings Fallback = new(string.Empty, 1, 0, "1s", null);

  private readonly ISearchIndexAdmin _admin;
  private readonly ISearchIndexRebuildRepository _rebuilds;

  /// <summary>Creates the requester.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexRebuildRequester(ISearchIndexAdmin admin, ISearchIndexRebuildRepository rebuilds)
  {
    ArgumentNullException.ThrowIfNull(admin);
    ArgumentNullException.ThrowIfNull(rebuilds);
    _admin = admin;
    _rebuilds = rebuilds;
  }

  /// <summary>Saves a request; returns <c>null</c> when a rebuild is already active.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shards"/> is below 1 or <paramref name="replicas"/> is negative.</exception>
  public async Task<SearchIndexRebuild?> RequestAsync(int? shards, int? replicas, CancellationToken ct = default)
  {
    if (shards is { } s)
    {
      ArgumentOutOfRangeException.ThrowIfLessThan(s, 1, nameof(shards));
    }

    if (replicas is { } r)
    {
      ArgumentOutOfRangeException.ThrowIfNegative(r, nameof(replicas));
    }

    SearchIndexSettings live = await GetLiveSettingsAsync(ct);
    return await _rebuilds.RequestAsync(shards ?? live.Shards, replicas ?? live.Replicas, live.RefreshInterval, ct);
  }

  /// <summary>The live index's settings, or <see cref="Fallback"/> when there is none.</summary>
  public async Task<SearchIndexSettings> GetLiveSettingsAsync(CancellationToken ct = default)
  {
    string? live = await _admin.GetLiveIndexAsync(ct);
    return live is null ? Fallback : await _admin.GetSettingsAsync(live, ct) ?? Fallback;
  }
}