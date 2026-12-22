using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// The explicit fields of sheet and bundle documents. Without them schemaless Solr guesses types from
/// the first value, e.g. tokenized text for <c>bundle_id</c>, which the
/// <c>{!join from=bundle_id to=bundle_id}</c> access filter could never match exactly.
/// </summary>
public static class SolrSchema
{
  /// <summary>The field type for file names (see <see cref="FileNameType"/>).</summary>
  public const string FileNameTypeName = "text_filename";

  /// <summary>
  /// Splits a file name at whitespace, <c>.</c>, <c>_</c>, <c>-</c>, parentheses and brackets, then
  /// lowercases and folds accents, the same for indexing and querying: <c>Invoice_2024-03.pdf</c> becomes
  /// <c>invoice</c>, <c>2024</c>, <c>03</c>, <c>pdf</c>. The analyzer is written in the form Solr's
  /// <c>/schema/fieldtypes</c> returns it.
  /// </summary>
  public static SolrFieldTypeDefinition FileNameType { get; } = new(
    FileNameTypeName,
    "solr.TextField",
    new JsonObject
    {
      ["tokenizer"] = new JsonObject
      {
        ["class"] = "solr.PatternTokenizerFactory",
        ["pattern"] = """[\s._\-()\[\]]+""",
      },
      ["filters"] = new JsonArray(
        new JsonObject { ["class"] = "solr.LowerCaseFilterFactory" },
        new JsonObject { ["class"] = "solr.ASCIIFoldingFilterFactory" }),
    });

  /// <summary>The fields <see cref="SolrSearchService"/> writes. <c>id</c> is predefined as <c>string</c>.</summary>
  public static IReadOnlyList<SolrFieldDefinition> RequiredFields { get; } =
  [
    new(SolrQuery.DocTypeField, "string"),
    new(SolrQuery.BundleIdField, "string"),
    new(SolrQuery.SheetIdField, "string"),
    new(SolrQuery.PositionField, "plong"),
    new(SolrQuery.CreatedAtField, "pdate"),
    new(SolrQuery.SourceFileIdField, "string"),
    new(SolrQuery.SourceIndexField, "pint"),
    new(SolrQuery.DocNumberField, "plong"),
    new(SolrQuery.PageTextField, "text_en"),
    new(SolrQuery.TextSourceField, "string"),
    new(SolrQuery.AccessTokensField, "string", MultiValued: true),
    new(SolrQuery.SheetAccessTokensField, "string", MultiValued: true),
    new(SolrQuery.UploadedAtField, "pdate"),
    new(SolrQuery.UploadedByField, "string"),
    new(SolrQuery.FileNameField, FileNameTypeName),
    new(SolrQuery.FileExtField, "string"),
    new(SolrQuery.ContentTypeField, "string"),
    new(SolrQuery.FileSizeField, "plong"),
    new(SolrQuery.FileTitleField, "text_general"),
    new(SolrQuery.FileAuthorField, "text_general"),
    new(SolrQuery.FileSubjectField, "text_general"),
    new(SolrQuery.FileKeywordsField, "text_general", MultiValued: true),
    new(SolrQuery.FileCreatedField, "pdate"),
    new(SolrQuery.FileModifiedField, "pdate"),
    new(SolrQuery.FileCreatorAppField, "string"),
    new(SolrQuery.FileMetaField, "string", MultiValued: true),
    new(SolrQuery.FileMetaTextField, "text_general", MultiValued: true),
  ];

  /// <summary>The field types <see cref="RequiredFields"/> need beyond Solr's built-in ones.</summary>
  public static IReadOnlyList<SolrFieldTypeDefinition> RequiredFieldTypes { get; } = [FileNameType];

  /// <summary>
  /// Fields the code no longer writes. The normal start leaves them; the index rebuild deletes them.
  /// <c>name</c> was replaced by <c>doc_number</c> (DOC-2); <c>root_id</c>, <c>is_root</c> and
  /// <c>sequence_number</c> by <c>bundle_id</c>, the bundle document and <c>position</c> (ARCH-2).
  /// </summary>
  public static IReadOnlyList<string> RetiredFields { get; } = ["name", "root_id", "is_root", "sequence_number"];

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