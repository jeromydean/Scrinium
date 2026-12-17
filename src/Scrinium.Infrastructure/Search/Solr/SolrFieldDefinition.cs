namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>An explicit Solr field: its name, field type and whether it holds several values.</summary>
/// <param name="Name">The field name.</param>
/// <param name="Type">The Solr field type, e.g. <c>string</c> or <c>pint</c>.</param>
/// <param name="MultiValued">Whether the field holds several values.</param>
public sealed record SolrFieldDefinition(string Name, string Type, bool MultiValued = false);