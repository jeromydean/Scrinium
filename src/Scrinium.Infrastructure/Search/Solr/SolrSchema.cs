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
    new(SolrQuery.DocNumberField, "plong"),
    new(SolrQuery.PageTextField, "text_general"),
    new(SolrQuery.AccessTokensField, "string", MultiValued: true),
  ];

  /// <summary>The field types <see cref="RequiredFields"/> need beyond Solr's built-in ones.</summary>
  public static IReadOnlyList<SolrFieldTypeDefinition> RequiredFieldTypes { get; } = [];

  /// <summary>
  /// Fields the code no longer writes. The normal start leaves them; the index rebuild deletes them.
  /// <c>name</c> was replaced by <c>doc_number</c> (DOC-2).
  /// </summary>
  public static IReadOnlyList<string> RetiredFields { get; } = ["name"];

  /// <summary>The schema the code requires now.</summary>
  public static SolrSchemaModel Current { get; } = new(RequiredFieldTypes, RequiredFields, RetiredFields);

  /// <summary>
  /// Returns the required fields missing from <paramref name="existing"/>.
  /// </summary>
  /// <param name="existing">The fields the core has now.</param>
  /// <returns>The fields to add, in <see cref="RequiredFields"/> order.</returns>
  /// <exception cref="InvalidOperationException">A required field exists with another type or multi-valuedness.</exception>
  public static IReadOnlyList<SolrFieldDefinition> GetFieldsToAdd(IEnumerable<SolrFieldDefinition> existing) =>
    Current.PlanEnsure(existing, RequiredFieldTypes).AddFields;

  /// <summary>Plans a rebuild of an emptied core against <see cref="Current"/>; see <see cref="SolrSchemaModel.PlanRebuild"/>.</summary>
  /// <param name="existingFields">The fields the core has now.</param>
  /// <param name="existingFieldTypes">The field types the core has now.</param>
  /// <param name="existingCopyFields">The copy-field directives the core has now.</param>
  /// <returns>The plan.</returns>
  public static SolrSchemaPlan PlanRebuild(
    IEnumerable<SolrFieldDefinition> existingFields,
    IEnumerable<SolrFieldTypeDefinition> existingFieldTypes,
    IEnumerable<SolrCopyFieldDefinition> existingCopyFields) =>
    Current.PlanRebuild(existingFields, existingFieldTypes, existingCopyFields);
}