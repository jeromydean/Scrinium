using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.SearchBenchmark.Solr;

/// <summary>The benchmark-only fields, applied after <see cref="SolrSchema.Current"/> with the same <see cref="SolrSchemaInitializer"/>.</summary>
public static class BenchSchema
{
  /// <summary>The benchmark fields as a schema model.</summary>
  public static SolrSchemaModel Model { get; } = new(
    [],
    [
      new SolrFieldDefinition(BenchFields.ContainerId, "string"),
      new SolrFieldDefinition(BenchFields.Override, "boolean"),
      new SolrFieldDefinition(BenchFields.OverrideTokens, "string", MultiValued: true),
      new SolrFieldDefinition(BenchFields.SheetTokens, "string", MultiValued: true),
      new SolrFieldDefinition(BenchFields.ContainerTokens, "string", MultiValued: true),
      new SolrFieldDefinition(BenchFields.Meta, "string"),
    ],
    []);
}