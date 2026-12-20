using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// An explicit Solr field type: its name, implementing class and analyzer. Compare definitions with
/// <see cref="Matches"/>, not <c>==</c>: the analyzer is JSON, which records compare by reference.
/// </summary>
/// <param name="Name">The field type name, e.g. <c>text_filename</c>.</param>
/// <param name="Class">The Solr class, e.g. <c>solr.TextField</c>.</param>
/// <param name="Analyzer">
/// The analyzer as Solr's Schema API writes and returns it (<c>{"tokenizer":{...},"filters":[...]}</c>),
/// or <c>null</c> for a type without one. Write it in the form Solr returns, or every comparison differs.
/// </param>
public sealed record SolrFieldTypeDefinition(string Name, string Class, JsonObject? Analyzer = null)
{
  /// <summary>Returns whether <paramref name="other"/> has the same name, class and analyzer.</summary>
  /// <param name="other">The definition to compare with.</param>
  /// <returns><c>true</c> when both definitions are the same.</returns>
  public bool Matches(SolrFieldTypeDefinition other)
  {
    ArgumentNullException.ThrowIfNull(other);
    return string.Equals(Name, other.Name, StringComparison.Ordinal)
      && string.Equals(Class, other.Class, StringComparison.Ordinal)
      && JsonNode.DeepEquals(Analyzer, other.Analyzer);
  }
}