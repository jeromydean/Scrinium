using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchMappingTests
{
  [Fact]
  public void Fields_EverySolrFieldAndTheId_AreMapped()
  {
    IEnumerable<string> expected = new[] { SolrQuery.IdField }.Concat(SolrSchema.RequiredFields.Select(f => f.Name));

    Assert.Equal(expected, OpenSearchMapping.Fields.Select(f => f.Name));
  }

  [Theory]
  [InlineData("string", "keyword", null, null)]
  [InlineData("plong", "long", null, null)]
  [InlineData("pint", "integer", null, null)]
  [InlineData("pdate", "date", null, null)]
  [InlineData("text_en", "text", "english", null)]
  [InlineData("text_general", "text", "standard", OpenSearchMapping.StandardSearchAnalyzer)]
  [InlineData("text_filename", "text", OpenSearchMapping.FileNameAnalyzer, OpenSearchMapping.FileNameSearchAnalyzer)]
  public void Translate_SolrType_GivesTheOpenSearchTypeAndAnalyzers(string solrType, string type, string? analyzer, string? searchAnalyzer)
  {
    Assert.Equal(new OpenSearchFieldMapping("f", type, analyzer, searchAnalyzer), OpenSearchMapping.Translate("f", solrType));
  }

  [Fact]
  public void Translate_UnknownType_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchMapping.Translate("f", "pdouble"));
  }

  [Fact]
  public void Fields_TokenFields_AreKeywords()
  {
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == SolrQuery.SheetAccessTokensField).Type);
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == SolrQuery.AccessTokensField).Type);
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == SolrQuery.BundleIdField).Type);
  }

  [Fact]
  public void BuildMappings_Always_IsStrictAndRequiresRouting()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();

    Assert.Equal("strict", mappings["dynamic"]?.GetValue<string>());
    Assert.True(mappings["_routing"]?["required"]?.GetValue<bool>());
    Assert.Equal("""{"type":"text","analyzer":"english"}""", mappings["properties"]?[SolrQuery.PageTextField]?.ToJsonString());
  }

  [Fact]
  public void BuildCreateIndexBody_Defaults_OneShardNoReplicaOneSecondRefreshAndTheDeepestApiPage()
  {
    JsonNode? index = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["index"];

    Assert.Equal("1", index?["number_of_shards"]?.GetValue<string>());
    Assert.Equal("0", index?["number_of_replicas"]?.GetValue<string>());
    Assert.Equal("1s", index?["refresh_interval"]?.GetValue<string>());
    Assert.Equal("10100", index?["max_result_window"]?.GetValue<string>());
  }

  [Fact]
  public void BuildCreateIndexBody_FileNameAnalyzer_IsSolrsPatternLowercaseAndAsciiFolding()
  {
    JsonNode? analysis = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["analysis"];

    Assert.Equal(OpenSearchMapping.FileNamePattern, analysis?["tokenizer"]?["filename_tokenizer"]?["pattern"]?.GetValue<string>());
    Assert.Equal(
      SolrSchema.FileNameType.Analyzer?["tokenizer"]?["pattern"]?.GetValue<string>(),
      analysis?["tokenizer"]?["filename_tokenizer"]?["pattern"]?.GetValue<string>());
    Assert.Equal("""["lowercase","asciifolding"]""", analysis?["analyzer"]?[OpenSearchMapping.FileNameAnalyzer]?["filter"]?.ToJsonString());
    Assert.Equal("""["lowercase","asciifolding","english_stop"]""", analysis?["analyzer"]?[OpenSearchMapping.FileNameSearchAnalyzer]?["filter"]?.ToJsonString());
  }

  [Theory]
  [InlineData(0, 0, "1s")]
  [InlineData(1, -1, "1s")]
  public void BuildCreateIndexBody_BadCounts_ThrowsArgumentOutOfRangeException(int shards, int replicas, string refresh)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchMapping.BuildCreateIndexBody(shards, replicas, refresh));
  }

  [Fact]
  public void BuildCreateIndexBody_BlankRefreshInterval_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchMapping.BuildCreateIndexBody(1, 0, " "));
  }

  [Theory]
  [InlineData("""{"type":"keyword"}""", "keyword", null, null, true)]
  [InlineData("""{"type":"text"}""", "keyword", null, null, false)]
  [InlineData("""{"type":"text"}""", "text", "standard", null, true)]
  [InlineData("""{"type":"text","analyzer":"english"}""", "text", "standard", null, false)]
  [InlineData("""{"type":"text","analyzer":"standard","search_analyzer":"standard_search"}""", "text", "standard", "standard_search", true)]
  [InlineData("""{"type":"text","analyzer":"standard"}""", "text", "standard", "standard_search", false)]
  public void Matches_ExistingMapping_ComparesTypeAndAnalyzers(string existing, string type, string? analyzer, string? searchAnalyzer, bool expected)
  {
    OpenSearchFieldMapping field = new("f", type, analyzer, searchAnalyzer);

    Assert.Equal(expected, field.Matches(Assert.IsType<JsonObject>(JsonNode.Parse(existing))));
  }
}