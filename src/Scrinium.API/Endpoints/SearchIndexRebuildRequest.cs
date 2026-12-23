namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/admin/search-index/rebuilds</c> (ADMIN-1). What is left out keeps the live index's value.</summary>
/// <param name="Shards">Primary shards of the new index, at least 1.</param>
/// <param name="Replicas">Replicas of each primary, 0 or more.</param>
public sealed record SearchIndexRebuildRequest(int? Shards, int? Replicas);