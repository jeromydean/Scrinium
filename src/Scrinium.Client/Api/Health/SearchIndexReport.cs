namespace Scrinium.Client.Api.Health;

/// <summary>What <c>GET /api/admin/search-index</c> returns (ADMIN-1).</summary>
/// <param name="Alias">The alias searches use.</param>
/// <param name="Index">The concrete index behind it, or <c>null</c> when there is none yet.</param>
/// <param name="CreatedAt">When that index was created (UTC).</param>
/// <param name="IndexedSheets">Pages in the index.</param>
/// <param name="IndexedBundles">Documents in the index.</param>
/// <param name="StoredSheets">Pages in PostgreSQL.</param>
/// <param name="StoredBundles">Documents with pages in PostgreSQL.</param>
/// <param name="SizeBytes">The index's size.</param>
/// <param name="Shards">Primary shards.</param>
/// <param name="Replicas">Replicas of each shard.</param>
/// <param name="RefreshInterval">How often new changes become searchable, e.g. <c>1s</c>.</param>
/// <param name="Mapping"><c>up-to-date</c>, <c>out-of-date</c> or <c>unknown</c>.</param>
/// <param name="MappingProblem">Why it needs a rebuild, or <c>null</c>.</param>
/// <param name="ActiveRebuild">The rebuild running or waiting, or <c>null</c>.</param>
/// <param name="RecentRebuilds">The last rebuilds, newest first.</param>
public sealed record SearchIndexReport(
  string Alias,
  string? Index,
  DateTime? CreatedAt,
  long IndexedSheets,
  long IndexedBundles,
  long StoredSheets,
  long StoredBundles,
  long SizeBytes,
  int Shards,
  int Replicas,
  string RefreshInterval,
  string Mapping,
  string? MappingProblem,
  SearchIndexRebuild? ActiveRebuild,
  IReadOnlyList<SearchIndexRebuild> RecentRebuilds);