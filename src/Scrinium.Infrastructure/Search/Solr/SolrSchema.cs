namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// The explicit fields of a sheet document. Without them schemaless Solr guesses types from the first
/// value, e.g. tokenized text for <c>root_id</c>, which the <c>{!join from=id to=root_id}</c> access
/// filter can never match against the <c>string</c> <c>id</c>.
/// </summary>
public static class SolrSchema
{
  /// <summary>The fields <see cref="SolrSearchService"/> writes. <c>id</c> is predefined as <c>string</c>.</summary>
  public static IReadOnlyList<SolrFieldDefinition> RequiredFields { get; } =
  [
    new(SolrQuery.DocTypeField, "string"),
    new(SolrQuery.RootIdField, "string"),
    new("is_root", "boolean"),
    new("sequence_number", "pint"),
    new("source_file_id", "string"),
    new("source_index", "pint"),
    new(SolrQuery.NameField, "text_general"),
    new(SolrQuery.PageTextField, "text_general"),
    new(SolrQuery.AccessTokensField, "string", MultiValued: true),
  ];

  /// <summary>
  /// Returns the required fields missing from <paramref name="existing"/>.
  /// </summary>
  /// <param name="existing">The fields the core has now.</param>
  /// <returns>The fields to add, in <see cref="RequiredFields"/> order.</returns>
  /// <exception cref="InvalidOperationException">A required field exists with another type or multi-valuedness.</exception>
  public static IReadOnlyList<SolrFieldDefinition> GetFieldsToAdd(IEnumerable<SolrFieldDefinition> existing)
  {
    ArgumentNullException.ThrowIfNull(existing);

    Dictionary<string, SolrFieldDefinition> byName = existing.ToDictionary(f => f.Name, StringComparer.Ordinal);
    List<string> conflicts = [];
    List<SolrFieldDefinition> toAdd = [];

    foreach (SolrFieldDefinition required in RequiredFields)
    {
      if (!byName.TryGetValue(required.Name, out SolrFieldDefinition? current))
      {
        toAdd.Add(required);
      }
      else if (current != required)
      {
        conflicts.Add($"{current.Name} is {Describe(current)}, expected {Describe(required)}");
      }
    }

    if (conflicts.Count > 0)
    {
      throw new InvalidOperationException(
        "The Solr core has fields with the wrong definition (probably guessed by schemaless mode): "
        + string.Join("; ", conflicts)
        + ". Clear the core and re-index it from PostgreSQL.");
    }

    return toAdd;
  }

  private static string Describe(SolrFieldDefinition field) =>
    field.MultiValued ? field.Type + " (multi-valued)" : field.Type;
}