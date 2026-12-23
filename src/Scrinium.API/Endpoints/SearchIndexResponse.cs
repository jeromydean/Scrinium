namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/admin/search-index</c> (ADMIN-1).</summary>
/// <param name="Alias">The alias search and the indexer use.</param>
/// <param name="Index">The concrete index behind it, or <c>null</c> before the Worker made the first one.</param>
/// <param name="CreatedAt">When the index was created (UTC).</param>
/// <param name="IndexedSheets">Sheet documents in the index.</param>
/// <param name="IndexedBundles">Distinct bundles in the index (approximate above 40,000).</param>
/// <param name="StoredSheets">Sheets in PostgreSQL.</param>
/// <param name="StoredBundles">Bundles in PostgreSQL.</param>
/// <param name="SizeBytes">Size on disk of its primaries and replicas.</param>
/// <param name="Shards">Primary shards.</param>
/// <param name="Replicas">Replicas of each primary.</param>
/// <param name="RefreshInterval">How often new writes become searchable.</param>
/// <param name="Mapping"><c>up-to-date</c>, <c>out-of-date</c> or <c>unknown</c>, as the Worker last reported it.</param>
/// <param name="MappingProblem">What the Worker said about the mapping.</param>
/// <param name="ActiveRebuild">The rebuild that is running or waiting, or <c>null</c>.</param>
/// <param name="RecentRebuilds">The last five rebuilds, newest first.</param>
public sealed record SearchIndexResponse(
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
  SearchIndexRebuildResponse? ActiveRebuild,
  IReadOnlyList<SearchIndexRebuildResponse> RecentRebuilds);