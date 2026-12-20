namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>A copy-field directive: Solr copies every value of <paramref name="Source"/> into <paramref name="Dest"/>.</summary>
/// <param name="Source">The source field name.</param>
/// <param name="Dest">The destination field name, e.g. the schemaless <c>name_str</c>.</param>
public sealed record SolrCopyFieldDefinition(string Source, string Dest);