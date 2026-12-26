using System.Text.Json.Nodes;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchMappingTests
{
  [Fact]
  public void Fields_EveryFieldOfAFullSheetDocumentAndItsBundlesEntry_IsMappedOnce()
  {
    // The mapping is strict: a document field it doesn't list makes OpenSearch reject the document.
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);
    sheet.SetPageText("text", PageTextSource.Ocr);
    sheet.SetBarcodes([PageBarcode.Create(sheet.SourceFileId, 0, 0, BarcodeType.Qr, "https://example.com/1", new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2)))]);
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1);
    List<MetadataEntry> metadata =
    [
      new(FileMetadataKeys.Title, "t"),
      new(FileMetadataKeys.Author, "a"),
      new(FileMetadataKeys.Subject, "s"),
      new(FileMetadataKeys.Keyword, "k"),
      new(FileMetadataKeys.Created, "2024-01-02T03:04:05Z"),
      new(FileMetadataKeys.Modified, "2024-01-02T03:04:05Z"),
      new(FileMetadataKeys.CreatorApp, "app"),
    ];

    SheetIndexEntry entry = new(sheet, 1, file, metadata, ["user:alice"], "Signed lease", Identity.FromGuid(Guid.NewGuid()), [Identity.FromGuid(Guid.NewGuid())], PageCount: 3)
    {
      StatusId = Identity.FromGuid(Guid.NewGuid()),
      AssignedToId = TestPrincipals.Alice,
      DocumentDate = new DateOnly(2026, 11, 2),
      DueDate = new DateOnly(2026, 12, 2),
      ExpiresDate = new DateOnly(2027, 11, 2),
    };
    HashSet<string> written = [.. OpenSearchSheetDocument.From(entry).Keys, .. OpenSearchBundleDocument.From(new BundleIndexEntry(sheet.BundleId, [entry])).Keys];

    List<string> mapped = OpenSearchMapping.Fields.Select(f => f.Name).ToList();
    Assert.Equal(mapped.Count, mapped.Distinct().Count());
    Assert.All(written, key => Assert.Contains(key, mapped));
    Assert.Equal(mapped.Order(StringComparer.Ordinal), written.Order(StringComparer.Ordinal));
  }

  [Theory]
  [InlineData(OpenSearchFields.BundleIdField, "keyword", null, null)]
  [InlineData(OpenSearchFields.PositionField, "long", null, null)]
  [InlineData(OpenSearchFields.EntryKindField, "keyword", null, null)]
  [InlineData(OpenSearchFields.SourceIndexField, "integer", null, null)]
  [InlineData(OpenSearchFields.UploadedAtField, "date", null, null)]
  [InlineData(OpenSearchFields.PageTextField, "text", OpenSearchMapping.PageTextAnalyzer, null)]
  [InlineData(OpenSearchFields.BarcodesField, "text", OpenSearchMapping.BarcodeAnalyzer, OpenSearchMapping.BarcodeSearchAnalyzer)]
  [InlineData(OpenSearchFields.FileAuthorField, "text", "standard", OpenSearchMapping.StandardSearchAnalyzer)]
  [InlineData(OpenSearchFields.FileNameField, "text", OpenSearchMapping.FileNameAnalyzer, OpenSearchMapping.FileNameSearchAnalyzer)]
  public void Fields_Field_HasItsTypeAndAnalyzers(string name, string type, string? analyzer, string? searchAnalyzer)
  {
    Assert.Equal(new OpenSearchFieldMapping(name, type, analyzer, searchAnalyzer), OpenSearchMapping.Fields.Single(f => f.Name == name));
  }

  [Fact]
  public void Fields_BundleText_IsPageTextAnalyzedWithAGapBetweenPagesWiderThanTheSlop()
  {
    OpenSearchFieldMapping text = OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.BundleTextField);

    Assert.Equal("""{"type":"text","analyzer":"page_text_english","position_increment_gap":2100}""", text.ToJson().ToJsonString());
    Assert.True(OpenSearchMapping.PageGap > OpenSearchBundleQuery.TogetherSlop);
  }

  [Theory]
  [InlineData("""{"type":"text","analyzer":"page_text_english","position_increment_gap":2100}""", true)]
  [InlineData("""{"type":"text","analyzer":"page_text_english","position_increment_gap":100}""", false)]
  [InlineData("""{"type":"text","analyzer":"page_text_english"}""", false)]
  public void Matches_ExistingMapping_ComparesThePositionGap(string existing, bool expected)
  {
    OpenSearchFieldMapping field = OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.BundleTextField);

    Assert.Equal(expected, field.Matches(Assert.IsType<JsonObject>(JsonNode.Parse(existing))));
  }

  [Fact]
  public void Fields_Title_IsPageTextAnalyzedWithoutAKeywordSubfield()
  {
    OpenSearchFieldMapping title = OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.TitleField);

    Assert.Equal("""{"type":"text","analyzer":"page_text_english"}""", title.ToJson().ToJsonString());
    Assert.DoesNotContain(OpenSearchMapping.Fields, f => f.ToJson().ContainsKey("fields"));
  }

  [Theory]
  [InlineData(OpenSearchFields.SortTitleField)]
  [InlineData(OpenSearchFields.SortAuthorField)]
  public void Fields_SortKeyword_UsesTheSortNormalizer(string name)
  {
    OpenSearchFieldMapping field = OpenSearchMapping.Fields.Single(f => f.Name == name);

    Assert.Equal("""{"type":"keyword","normalizer":"sort_normalizer"}""", field.ToJson().ToJsonString());
    Assert.True(field.Matches(field.ToJson()));
  }

  [Fact]
  public void Fields_FileTypeAndPageCount_AreKeywordAndInteger()
  {
    Assert.Equal(new OpenSearchFieldMapping(OpenSearchFields.FileTypeField, "keyword"), OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.FileTypeField));
    Assert.Equal(new OpenSearchFieldMapping(OpenSearchFields.PageCountField, "integer"), OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.PageCountField));
  }

  [Fact]
  public void BuildCreateIndexBody_SortNormalizer_IsLowercaseAndAsciiFolding()
  {
    JsonNode? normalizer = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["analysis"]?["normalizer"]?[OpenSearchMapping.SortNormalizer];

    Assert.Equal("""{"type":"custom","filter":["lowercase","asciifolding"]}""", normalizer?.ToJsonString());
  }

  [Fact]
  public void Fields_DocumentTypeAndTags_AreKeywords()
  {
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.DocumentTypeField).Type);
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.TagsField).Type);
  }

  [Fact]
  public void Fields_TokenFields_AreKeywords()
  {
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.AccessTokensField).Type);
    Assert.Equal("keyword", OpenSearchMapping.Fields.Single(f => f.Name == OpenSearchFields.BundleIdField).Type);
  }

  [Fact]
  public void BuildMappings_Always_IsStrictRequiresRoutingAndLeavesTheBundleTextOutOfSource()
  {
    JsonObject mappings = OpenSearchMapping.BuildMappings();

    Assert.Equal("strict", mappings["dynamic"]?.GetValue<string>());
    Assert.True(mappings["_routing"]?["required"]?.GetValue<bool>());
    Assert.Equal("""{"excludes":["bundle_text"]}""", mappings["_source"]?.ToJsonString());
    Assert.Equal("""{"type":"text","analyzer":"page_text_english"}""", mappings["properties"]?[OpenSearchFields.PageTextField]?.ToJsonString());
  }

  [Fact]
  public void BuildCreateIndexBody_Defaults_OneShardNoReplicaOneSecondRefreshTheDeepestApiPageAndMatchingPages()
  {
    JsonNode? index = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["index"];

    Assert.Equal("1", index?["number_of_shards"]?.GetValue<string>());
    Assert.Equal("0", index?["number_of_replicas"]?.GetValue<string>());
    Assert.Equal("1s", index?["refresh_interval"]?.GetValue<string>());
    Assert.Equal("10100", index?["max_result_window"]?.GetValue<string>());
    Assert.Equal("1000", index?["max_inner_result_window"]?.GetValue<string>());
  }

  [Fact]
  public void BuildCreateIndexBody_FileNameAnalyzer_IsPatternLowercaseAndAsciiFolding()
  {
    JsonNode? analysis = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["analysis"];

    Assert.Equal(OpenSearchMapping.FileNamePattern, analysis?["tokenizer"]?["filename_tokenizer"]?["pattern"]?.GetValue<string>());
    Assert.Equal("""[\s._\-()\[\]]+""", OpenSearchMapping.FileNamePattern);
    Assert.Equal("""["lowercase","asciifolding"]""", analysis?["analyzer"]?[OpenSearchMapping.FileNameAnalyzer]?["filter"]?.ToJsonString());
    Assert.Equal("""["lowercase","asciifolding","english_stop"]""", analysis?["analyzer"]?[OpenSearchMapping.FileNameSearchAnalyzer]?["filter"]?.ToJsonString());
  }

  [Fact]
  public void BuildCreateIndexBody_PageTextAnalyzer_IsTheEnglishAnalyzerWithAccentFoldingThatKeepsTheOriginal()
  {
    JsonNode? analysis = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["analysis"];
    JsonNode? analyzer = analysis?["analyzer"]?[OpenSearchMapping.PageTextAnalyzer];

    Assert.Equal("custom", analyzer?["type"]?.GetValue<string>());
    Assert.Equal("standard", analyzer?["tokenizer"]?.GetValue<string>());
    Assert.Equal("""["english_possessive_stemmer","lowercase","page_text_asciifolding","english_stop","english_stemmer"]""", analyzer?["filter"]?.ToJsonString());
    Assert.Equal("""{"type":"asciifolding","preserve_original":true}""", analysis?["filter"]?["page_text_asciifolding"]?.ToJsonString());
    Assert.Equal("""{"type":"stemmer","language":"possessive_english"}""", analysis?["filter"]?["english_possessive_stemmer"]?.ToJsonString());
    Assert.Equal("""{"type":"stemmer","language":"english"}""", analysis?["filter"]?["english_stemmer"]?.ToJsonString());
    Assert.Equal("""{"type":"stop","stopwords":"_english_"}""", analysis?["filter"]?["english_stop"]?.ToJsonString());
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

  [Theory]
  [InlineData("""{"type":"keyword","normalizer":"sort_normalizer"}""", true)]
  [InlineData("""{"type":"keyword"}""", false)]
  [InlineData("""{"type":"keyword","normalizer":"other"}""", false)]
  public void Matches_ExistingMapping_ComparesTheNormalizer(string existing, bool expected)
  {
    OpenSearchFieldMapping field = new("f", "keyword", Normalizer: OpenSearchMapping.SortNormalizer);

    Assert.Equal(expected, field.Matches(Assert.IsType<JsonObject>(JsonNode.Parse(existing))));
  }

  [Fact]
  public void BuildCreateIndexBody_BarcodeAnalyzers_KeepTheWholeValueInLowercase()
  {
    JsonNode? analyzers = OpenSearchMapping.BuildCreateIndexBody()["settings"]?["analysis"]?["analyzer"];

    Assert.Equal("""{"type":"custom","tokenizer":"keyword","filter":["lowercase"]}""", analyzers?[OpenSearchMapping.BarcodeAnalyzer]?.ToJsonString());
    Assert.Equal("keyword", analyzers?[OpenSearchMapping.BarcodeSearchAnalyzer]?["tokenizer"]?.GetValue<string>());
  }
}