using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSchemaTests
{
  [Fact]
  public void GetFieldsToAdd_NoFields_ReturnsAllRequiredFields()
  {
    IReadOnlyList<SolrFieldDefinition> toAdd = SolrSchema.GetFieldsToAdd([new SolrFieldDefinition("id", "string")]);

    Assert.Equal(SolrSchema.RequiredFields, toAdd);
  }

  [Fact]
  public void GetFieldsToAdd_AllFieldsPresent_ReturnsEmpty()
  {
    IReadOnlyList<SolrFieldDefinition> toAdd = SolrSchema.GetFieldsToAdd(SolrSchema.RequiredFields);

    Assert.Empty(toAdd);
  }

  [Fact]
  public void GetFieldsToAdd_SomeFieldsPresent_ReturnsOnlyMissingFields()
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "bundle_id").ToList();

    SolrFieldDefinition missing = Assert.Single(SolrSchema.GetFieldsToAdd(existing));

    Assert.Equal(new SolrFieldDefinition("bundle_id", "string"), missing);
  }

  [Fact]
  public void RequiredFields_JoinAndTokenFields_AreUntokenizedStrings()
  {
    Assert.Contains(new SolrFieldDefinition("bundle_id", "string"), SolrSchema.RequiredFields);
    Assert.Contains(new SolrFieldDefinition("allowed_access_tokens", "string", MultiValued: true), SolrSchema.RequiredFields);
  }

  [Theory]
  [InlineData("root_id")]
  [InlineData("is_root")]
  [InlineData("sequence_number")]
  public void RetiredFields_RootModelFields_AreRetiredAndNoLongerRequired(string field)
  {
    // ARCH-2 replaced them with bundle_id, the bundle document and position; the rebuild deletes them.
    Assert.Contains(field, SolrSchema.RetiredFields);
    Assert.DoesNotContain(SolrSchema.RequiredFields, f => f.Name == field);
  }

  [Fact]
  public void RequiredFields_BundleModelFields_HaveTheirTypes()
  {
    Assert.Contains(new SolrFieldDefinition("sheet_id", "string"), SolrSchema.RequiredFields);
    Assert.Contains(new SolrFieldDefinition("position", "plong"), SolrSchema.RequiredFields);
    Assert.Contains(new SolrFieldDefinition("created_at", "pdate"), SolrSchema.RequiredFields);
  }

  [Fact]
  public void RequiredFields_PageText_IsSingleValuedEnglishText()
  {
    // SEARCH-2 changed it from text_general to text_en (stemming); the change needs the index rebuild.
    Assert.Contains(new SolrFieldDefinition("page_text", "text_en"), SolrSchema.RequiredFields);
  }

  [Fact]
  public void RequiredFields_TextSource_IsASingleValuedString()
  {
    // ING-3: where page_text came from, "text_layer" or "ocr", filtered and faceted exactly.
    Assert.Contains(new SolrFieldDefinition("text_source", "string"), SolrSchema.RequiredFields);
  }

  [Theory]
  [InlineData("uploaded_at", "pdate", false)]
  [InlineData("uploaded_by", "string", false)]
  [InlineData("file_name", "text_filename", false)]
  [InlineData("file_ext", "string", false)]
  [InlineData("content_type", "string", false)]
  [InlineData("file_size", "plong", false)]
  [InlineData("file_title", "text_general", false)]
  [InlineData("file_author", "text_general", false)]
  [InlineData("file_subject", "text_general", false)]
  [InlineData("file_keywords", "text_general", true)]
  [InlineData("file_created", "pdate", false)]
  [InlineData("file_modified", "pdate", false)]
  [InlineData("file_creator_app", "string", false)]
  [InlineData("file_meta", "string", true)]
  [InlineData("file_meta_text", "text_general", true)]
  public void RequiredFields_SearchFields_HaveTheirTypes(string name, string type, bool multiValued)
  {
    Assert.Contains(new SolrFieldDefinition(name, type, multiValued), SolrSchema.RequiredFields);
  }

  [Fact]
  public void RequiredFieldTypes_FileName_SplitsAtSeparatorsThenLowercasesAndFolds()
  {
    SolrFieldTypeDefinition type = Assert.Single(SolrSchema.RequiredFieldTypes);

    JsonObject expectedAnalyzer = new()
    {
      ["tokenizer"] = new JsonObject { ["class"] = "solr.PatternTokenizerFactory", ["pattern"] = "[\\s._\\-()\\[\\]]+" },
      ["filters"] = new JsonArray(new JsonObject { ["class"] = "solr.LowerCaseFilterFactory" }, new JsonObject { ["class"] = "solr.ASCIIFoldingFilterFactory" }),
    };
    Assert.True(type.Matches(new SolrFieldTypeDefinition("text_filename", "solr.TextField", expectedAnalyzer)));
  }

  [Fact]
  public void PlanRebuild_EmptyCore_AddsTheFileNameType()
  {
    SolrSchemaPlan plan = SolrSchema.PlanRebuild([], [], []);

    Assert.Contains(plan.AddFieldTypes, t => t.Name == "text_filename");
  }

  [Fact]
  public void RequiredFields_DocNumber_IsSingleValuedPlong()
  {
    Assert.Contains(new SolrFieldDefinition("doc_number", "plong"), SolrSchema.RequiredFields);
  }

  [Fact]
  public void RequiredFields_RetiredNameField_IsNotRequired()
  {
    // The old field stays in existing cores, unused, until the index rebuild (SEARCH-3) deletes it.
    Assert.DoesNotContain(SolrSchema.RequiredFields, f => f.Name == "name");
  }

  [Fact]
  public void GetFieldsToAdd_CoreWithOldNameFieldAndNoDocNumber_AddsDocNumberAndIgnoresName()
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "doc_number").ToList();
    existing.Add(new SolrFieldDefinition("name", "text_general"));

    SolrFieldDefinition missing = Assert.Single(SolrSchema.GetFieldsToAdd(existing));

    Assert.Equal(new SolrFieldDefinition("doc_number", "plong"), missing);
  }

  [Fact]
  public void GetFieldsToAdd_CoreWithoutPageText_ReturnsOnlyPageText()
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "page_text").ToList();

    SolrFieldDefinition missing = Assert.Single(SolrSchema.GetFieldsToAdd(existing));

    Assert.Equal(new SolrFieldDefinition("page_text", "text_en"), missing);
  }

  [Theory]
  [InlineData("page_text", "text_general", true)]
  [InlineData("bundle_id", "text_general", false)]
  [InlineData("position", "pint", false)]
  [InlineData("allowed_access_tokens", "string", false)]
  public void GetFieldsToAdd_FieldWithOtherDefinition_ThrowsInvalidOperationException(string name, string type, bool multiValued)
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != name).ToList();
    existing.Add(new SolrFieldDefinition(name, type, multiValued));

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SolrSchema.GetFieldsToAdd(existing));

    Assert.Contains(name, ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void GetFieldsToAdd_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SolrSchema.GetFieldsToAdd(null!)); // null! tests the guard.
  }
  private static readonly SolrFieldTypeDefinition FileNameType = new(
    "text_filename",
    "solr.TextField",
    new JsonObject { ["tokenizer"] = new JsonObject { ["class"] = "solr.StandardTokenizerFactory" } });

  [Fact]
  public void GetFieldsToAdd_Conflict_MessageNamesTheRebuildCommand()
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "bundle_id").ToList();
    existing.Add(new SolrFieldDefinition("bundle_id", "text_general"));

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => SolrSchema.GetFieldsToAdd(existing));

    Assert.Contains("dotnet run --project src/Scrinium.Worker -- rebuild-search-index", ex.Message, StringComparison.Ordinal);
    Assert.Contains("Worker stopped", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void RetiredFields_Always_ContainsNameAndNoRequiredField()
  {
    Assert.Contains("name", SolrSchema.RetiredFields);
    Assert.DoesNotContain(SolrSchema.RequiredFields, f => SolrSchema.RetiredFields.Contains(f.Name));
  }

  [Fact]
  public void PlanRebuild_EmptyCore_AddsEveryRequiredField()
  {
    SolrSchemaPlan plan = SolrSchema.PlanRebuild([new SolrFieldDefinition("id", "string")], [], []);

    Assert.Equal(SolrSchema.RequiredFields, plan.AddFields);
    Assert.Empty(plan.ReplaceFields);
    Assert.Empty(plan.DeleteFields);
  }

  [Fact]
  public void PlanRebuild_MatchingCore_IsEmpty()
  {
    SolrSchemaPlan plan = SolrSchema.PlanRebuild(SolrSchema.RequiredFields, SolrSchema.RequiredFieldTypes, []);

    Assert.True(plan.IsEmpty);
    Assert.Empty(plan.ToCommands());
  }

  [Theory]
  [InlineData("bundle_id", "text_general", false)]
  [InlineData("allowed_access_tokens", "string", false)]
  [InlineData("page_text", "text_general", true)]
  [InlineData("page_text", "text_general", false)]
  public void PlanRebuild_FieldWithOtherTypeOrMultiValuedness_ReplacesIt(string name, string type, bool multiValued)
  {
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != name).ToList();
    existing.Add(new SolrFieldDefinition(name, type, multiValued));

    SolrSchemaPlan plan = SolrSchema.PlanRebuild(existing, [], []);

    SolrFieldDefinition replaced = Assert.Single(plan.ReplaceFields);
    Assert.Equal(SolrSchema.RequiredFields.Single(f => f.Name == name), replaced);
    Assert.Empty(plan.AddFields);
  }

  [Fact]
  public void PlanRebuild_RetiredFieldPresent_DeletesIt()
  {
    List<SolrFieldDefinition> existing = [.. SolrSchema.RequiredFields, new SolrFieldDefinition("name", "text_general")];

    SolrSchemaPlan plan = SolrSchema.PlanRebuild(existing, [], []);

    Assert.Equal(["name"], plan.DeleteFields);
  }

  [Fact]
  public void PlanRebuild_RetiredFieldAbsent_DeletesNothing()
  {
    SolrSchemaPlan plan = SolrSchema.PlanRebuild(SolrSchema.RequiredFields, [], []);

    Assert.Empty(plan.DeleteFields);
  }

  [Fact]
  public void PlanRebuild_SchemalessCopyFields_DeletesThoseOfRequiredAndRetiredFieldsOnly()
  {
    List<SolrFieldDefinition> existing = [.. SolrSchema.RequiredFields, new SolrFieldDefinition("name", "text_general")];
    SolrCopyFieldDefinition nameCopy = new("name", "name_str");
    SolrCopyFieldDefinition bundleCopy = new("bundle_id", "bundle_id_str");
    SolrCopyFieldDefinition otherCopy = new("title", "title_str");

    SolrSchemaPlan plan = SolrSchema.PlanRebuild(existing, [], [nameCopy, bundleCopy, otherCopy]);

    Assert.Equal([nameCopy, bundleCopy], plan.DeleteCopyFields);
  }

  [Fact]
  public void PlanRebuild_PredefinedFieldsListedOrDifferent_AreNeverTouched()
  {
    SolrSchemaModel model = new(
      [],
      [new SolrFieldDefinition("id", "plong"), new SolrFieldDefinition("bundle_id", "string")],
      ["_text_", "_version_"]);
    List<SolrFieldDefinition> existing =
    [
      new("id", "string"),
      new("_version_", "plong"),
      new("_root_", "string"),
      new("_nest_path_", "_nest_path_"),
      new("_text_", "text_general", MultiValued: true),
    ];

    SolrSchemaPlan plan = model.PlanRebuild(existing, [], [new SolrCopyFieldDefinition("_text_", "x")]);

    Assert.Equal([new SolrFieldDefinition("bundle_id", "string")], plan.AddFields);
    Assert.Empty(plan.ReplaceFields);
    Assert.Empty(plan.DeleteFields);
    Assert.Empty(plan.DeleteCopyFields);
  }

  [Fact]
  public void PlanRebuild_FieldTypes_MissingAddedDifferentReplacedAndSentBeforeFields()
  {
    SolrFieldTypeDefinition otherType = new("text_other", "solr.TextField");
    SolrSchemaModel model = new(
      [FileNameType, otherType],
      [new SolrFieldDefinition("file_name", "text_filename")],
      ["name"]);
    SolrFieldTypeDefinition oldOther = new("text_other", "solr.TextField", new JsonObject { ["tokenizer"] = new JsonObject() });

    SolrSchemaPlan plan = model.PlanRebuild(
      [new SolrFieldDefinition("name", "string")],
      [oldOther],
      [new SolrCopyFieldDefinition("name", "name_str")]);

    Assert.Equal([FileNameType], plan.AddFieldTypes);
    Assert.Equal([otherType], plan.ReplaceFieldTypes);
    Assert.Equal(
      ["delete-copy-field", "add-field-type", "replace-field-type", "delete-field", "add-field"],
      plan.ToCommands().Select(c => c.Key));
  }

  [Fact]
  public void PlanRebuild_SameFieldTypeBuiltSeparately_IsNotReplaced()
  {
    SolrSchemaModel model = new([FileNameType], [], []);
    SolrFieldTypeDefinition fromSolr = new(
      "text_filename",
      "solr.TextField",
      (JsonObject)JsonNode.Parse("""{"tokenizer":{"class":"solr.StandardTokenizerFactory"}}""")!); // The literal is valid JSON.

    SolrSchemaPlan plan = model.PlanRebuild([], [fromSolr], []);

    Assert.True(plan.IsEmpty);
  }

  [Fact]
  public void PlanEnsure_MissingFieldType_AddsTypeAndFieldTypeCommandFirst()
  {
    SolrSchemaModel model = new([FileNameType], [new SolrFieldDefinition("file_name", "text_filename")], []);

    SolrSchemaPlan plan = model.PlanEnsure([], []);

    Assert.Equal([FileNameType], plan.AddFieldTypes);
    Assert.Equal(["add-field-type", "add-field"], plan.ToCommands().Select(c => c.Key));
  }

  [Fact]
  public void PlanEnsure_FieldTypeWithOtherAnalyzer_ThrowsInvalidOperationException()
  {
    SolrSchemaModel model = new([FileNameType], [], []);

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
      () => model.PlanEnsure([], [new SolrFieldTypeDefinition("text_filename", "solr.TextField")]));

    Assert.Contains("text_filename", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void PlanRebuild_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SolrSchema.PlanRebuild(null!, [], [])); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => SolrSchema.PlanRebuild([], null!, [])); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => SolrSchema.PlanRebuild([], [], null!)); // null! tests the guard.
  }
}