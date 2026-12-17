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

  [Theory]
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
}