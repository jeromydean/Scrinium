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
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "root_id").ToList();

    SolrFieldDefinition missing = Assert.Single(SolrSchema.GetFieldsToAdd(existing));

    Assert.Equal(new SolrFieldDefinition("root_id", "string"), missing);
  }

  [Fact]
  public void RequiredFields_JoinAndTokenFields_AreUntokenizedStrings()
  {
    Assert.Contains(new SolrFieldDefinition("root_id", "string"), SolrSchema.RequiredFields);
    Assert.Contains(new SolrFieldDefinition("allowed_access_tokens", "string", MultiValued: true), SolrSchema.RequiredFields);
  }

  [Fact]
  public void RequiredFields_PageText_IsSingleValuedTextGeneral()
  {
    Assert.Contains(new SolrFieldDefinition("page_text", "text_general"), SolrSchema.RequiredFields);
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

    Assert.Equal(new SolrFieldDefinition("page_text", "text_general"), missing);
  }

  [Theory]
  [InlineData("page_text", "text_general", true)]
  [InlineData("root_id", "text_general", false)]
  [InlineData("is_root", "booleans", false)]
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
    List<SolrFieldDefinition> existing = SolrSchema.RequiredFields.Where(f => f.Name != "root_id").ToList();
    existing.Add(new SolrFieldDefinition("root_id", "text_general"));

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
    SolrSchemaPlan plan = SolrSchema.PlanRebuild(SolrSchema.RequiredFields, [], []);

    Assert.True(plan.IsEmpty);
    Assert.Empty(plan.ToCommands());
  }

  [Theory]
  [InlineData("root_id", "text_general", false)]
  [InlineData("allowed_access_tokens", "string", false)]
  [InlineData("page_text", "text_general", true)]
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
    SolrCopyFieldDefinition rootCopy = new("root_id", "root_id_str");
    SolrCopyFieldDefinition otherCopy = new("title", "title_str");

    SolrSchemaPlan plan = SolrSchema.PlanRebuild(existing, [], [nameCopy, rootCopy, otherCopy]);

    Assert.Equal([nameCopy, rootCopy], plan.DeleteCopyFields);
  }

  [Fact]
  public void PlanRebuild_PredefinedFieldsListedOrDifferent_AreNeverTouched()
  {
    SolrSchemaModel model = new(
      [],
      [new SolrFieldDefinition("id", "plong"), new SolrFieldDefinition("root_id", "string")],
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

    Assert.Equal([new SolrFieldDefinition("root_id", "string")], plan.AddFields);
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