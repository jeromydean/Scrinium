namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>
/// The benchmark-only fields and document kinds, added next to the production mapping. The world still
/// holds bundle, container and meta documents (from the SEARCH-7 variants).
/// </summary>
public static class BenchFields
{
  /// <summary>The document kind: <see cref="SheetDocType"/>, <see cref="BundleDocType"/>, <see cref="ContainerDocType"/> or <see cref="MetaDocType"/>.</summary>
  public const string DocType = "doc_type";

  /// <summary><c>doc_type</c> of a sheet.</summary>
  public const string SheetDocType = "sheet";

  /// <summary><c>doc_type</c> of a bundle document.</summary>
  public const string BundleDocType = "bundle";

  /// <summary>True on a bundle's first sheet only (POC-6): the facets of before SEARCH-24 counted these with a plain <c>doc_count</c>.</summary>
  public const string BundleAnchor = "bundle_anchor";

  /// <summary>SEARCH-24: the text of all the bundle's pages, one array value per page, on bundle entries only and not in <c>_source</c>.</summary>
  public const string BundleText = "bundle_text";

  /// <summary>When a bundle was created, on bundle documents only.</summary>
  public const string CreatedAt = "created_at";

  /// <summary>A bundle's effective tokens, on bundle documents only (variant A's join target on Solr).</summary>
  public const string BundleAccessTokens = "allowed_access_tokens";

  /// <summary>Variants B and D: the sheet's container id (also on the container document, for D's join).</summary>
  public const string ContainerId = "bench_container_id";

  /// <summary>Variants B and D: true on the sheets of a bundle with its own tokens.</summary>
  public const string Override = "bench_override";

  /// <summary>Variants B and D: the bundle's own tokens, on each of its sheets.</summary>
  public const string OverrideTokens = "bench_override_tokens";

  /// <summary>Variant C: the bundle's effective tokens, copied onto each of its sheets.</summary>
  public const string SheetTokens = "bench_sheet_tokens";

  /// <summary>Variant D: the container's tokens, on the container document only.</summary>
  public const string ContainerTokens = "bench_container_tokens";

  /// <summary>The generation facts (JSON), on the meta document only.</summary>
  public const string Meta = "bench_meta";

  /// <summary><c>doc_type</c> of a container document (variant D).</summary>
  public const string ContainerDocType = "bench_container";

  /// <summary><c>doc_type</c> of the meta document.</summary>
  public const string MetaDocType = "bench_meta";

  /// <summary>The meta document's id.</summary>
  public const string MetaDocId = "bench!meta";
}