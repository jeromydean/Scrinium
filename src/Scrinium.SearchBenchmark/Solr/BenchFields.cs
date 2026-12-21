namespace Scrinium.SearchBenchmark.Solr;

/// <summary>The benchmark-only Solr fields and document kinds, added next to the production schema.</summary>
public static class BenchFields
{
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