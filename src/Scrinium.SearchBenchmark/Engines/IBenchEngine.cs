using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Engines;

/// <summary>
/// The search engine under the benchmark (OpenSearch since SEARCH-14; SEARCH-7 also ran Solr): it prepares and fills the
/// index, runs a request of each kind in the production shape, and reports index and node facts.
/// </summary>
public interface IBenchEngine : IBenchIndexWriter
{
  /// <summary>The engine's name for messages and the report, e.g. <c>OpenSearch</c>.</summary>
  string Name { get; }

  /// <summary>The core or index the benchmark uses.</summary>
  string IndexName { get; }

  /// <summary>
  /// How far an empty search's bundle count may be from the generator's, as a share of it: 0 where the
  /// count is exact, more where it is an estimate (OpenSearch's <c>cardinality</c>).
  /// </summary>
  double CountTolerance { get; }

  /// <summary>The variants this engine can run.</summary>
  IReadOnlyList<AclVariant> SupportedVariants { get; }

  /// <summary>Whether the core or index exists.</summary>
  Task<bool> ExistsAsync(CancellationToken ct);

  /// <summary>Brings the schema or mapping up to date and deletes every document, before a generate.</summary>
  Task PrepareAsync(CancellationToken ct);

  /// <summary>Called once after a generate's documents are committed (e.g. to restore the refresh interval).</summary>
  Task FinishLoadAsync(CancellationToken ct);

  /// <summary>Runs one search for a user with <paramref name="tokens"/> and times it.</summary>
  /// <param name="variant">The ACL variant (one of <see cref="SupportedVariants"/>).</param>
  /// <param name="kind">The query kind.</param>
  /// <param name="userQuery">The words typed; blank for the empty search.</param>
  /// <param name="tokens">The user's tokens.</param>
  /// <param name="rows">Rows to return.</param>
  /// <param name="readBundleIds">Whether to read the returned bundle ids.</param>
  /// <param name="shape">The variation of the production request.</param>
  /// <param name="ct">The cancellation token.</param>
  Task<SelectResult> SearchAsync(AclVariant variant, QueryKind kind, string? userQuery, IReadOnlyList<string> tokens, int rows, bool readBundleIds, RequestShape shape, CancellationToken ct);

  /// <summary>Empties the engine's query caches and waits until it answers again.</summary>
  Task ClearCachesAsync(CancellationToken ct);

  /// <summary>The index's documents, size and segments, or <c>null</c> when it doesn't exist.</summary>
  Task<IndexStatus?> StatusAsync(CancellationToken ct);

  /// <summary>The engine's version, processors, machine memory and heap.</summary>
  Task<EngineSystemInfo> SystemInfoAsync(CancellationToken ct);

  /// <summary>The engine's settings that matter for the report, e.g. OpenSearch's concurrent segment search; empty when none.</summary>
  Task<string> SettingsNoteAsync(CancellationToken ct);

  /// <summary>Reads the meta document's JSON, or <c>null</c> when there is none.</summary>
  Task<string?> ReadMetaAsync(CancellationToken ct);

  /// <summary>Writes the meta document and commits.</summary>
  Task WriteMetaAsync(string json, CancellationToken ct);
}