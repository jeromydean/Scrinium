using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSheetDocumentTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.FromHours(1));
  private static readonly string Hash = new('a', 64);

  [Fact]
  public void From_Root_HasOwnFieldsNumberTokensUploadFactsAndFileFields()
  {
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 10423, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice");
    root.SetAllowedAccessTokens(["user_1", "role_x"]);
    SourceFile file = SourceFile.CreateOriginal(root.SourceFileId, "blob", "Invoice_2024-03.pdf", "application/pdf", 1234, Hash, 3);

    Dictionary<string, object> doc = SolrSheetDocument.From(new SheetIndexEntry(root, 10423, file, []));

    Assert.Equal(root.Id.Value.ToString(), doc["id"]);
    Assert.Equal("sheet", doc["doc_type"]);
    Assert.Equal(root.Id.Value.ToString(), doc["root_id"]);
    Assert.Equal(true, doc["is_root"]);
    Assert.Equal(0, doc["sequence_number"]);
    Assert.Equal(root.SourceFileId.Value.ToString(), doc["source_file_id"]);
    Assert.Equal(0, doc["source_index"]);
    Assert.Equal(10423L, doc["doc_number"]);
    Assert.Equal(["user_1", "role_x"], Assert.IsType<string[]>(doc["allowed_access_tokens"]));
    Assert.Equal("2026-12-19T09:00:00.000Z", doc["uploaded_at"]);
    Assert.Equal("alice", doc["uploaded_by"]);
    Assert.Equal("Invoice_2024-03.pdf", doc["file_name"]);
    Assert.Equal("pdf", doc["file_ext"]);
    Assert.Equal("application/pdf", doc["content_type"]);
    Assert.Equal(1234L, doc["file_size"]);
    Assert.False(doc.ContainsKey("file_meta"));
    Assert.False(doc.ContainsKey("name"));
  }

  [Fact]
  public void From_Child_HasTheBundleNumberAndNoTokens()
  {
    Identity fileId = Identity.FromGuid(Guid.NewGuid());
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 10423, fileId, 0, UploadedAt, "alice");
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 2, fileId, 2, UploadedAt, "bob");
    SourceFile file = SourceFile.CreateOriginal(fileId, "blob", "a.pdf", "application/pdf", 10, Hash, 3);

    Dictionary<string, object> doc = SolrSheetDocument.From(new SheetIndexEntry(child, 10423, file, []));

    Assert.Equal(root.Id.Value.ToString(), doc["root_id"]);
    Assert.Equal(false, doc["is_root"]);
    Assert.Equal(2, doc["sequence_number"]);
    Assert.Equal(2, doc["source_index"]);
    Assert.Equal(10423L, doc["doc_number"]);
    Assert.Equal("bob", doc["uploaded_by"]);
    Assert.False(doc.ContainsKey("allowed_access_tokens"));
  }

  [Fact]
  public void From_UnknownDocumentNumber_LeavesItOut()
  {
    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(CreateRoot(), []) with { DocumentNumber = null });

    Assert.False(doc.ContainsKey("doc_number"));
  }

  [Fact]
  public void From_ConversionsOriginal_UsesTheOriginalsNameContentTypeSizeAndMetadata()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob1", "Report.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 5000, Hash, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob2", 9000, new string('b', 64), 2);
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, conversion.Id, 0, UploadedAt, "alice");

    Dictionary<string, object> doc = SolrSheetDocument.From(new SheetIndexEntry(root, 1, original, [new("author", "Doe")]));

    Assert.Equal(conversion.Id.Value.ToString(), doc["source_file_id"]);
    Assert.Equal("Report.docx", doc["file_name"]);
    Assert.Equal("docx", doc["file_ext"]);
    Assert.Equal(original.ContentType, doc["content_type"]);
    Assert.Equal(5000L, doc["file_size"]);
    Assert.Equal("Doe", doc["file_author"]);
  }

  [Fact]
  public void From_Metadata_FillsTypedFieldsFromTheFirstValueAndEveryPairIntoFileMeta()
  {
    MetadataEntry[] metadata =
    [
      new("title", "Q1 report"),
      new("author", "Doe"),
      new("author", "Roe"),
      new("subject", "Finance"),
      new("created", "2026-01-01T00:00:00Z"),
      new("modified", "2026-02-03T04:05:06Z"),
      new("creator_app", "Writer"),
      new("dept", "a=b"),
    ];

    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(CreateRoot(), metadata));

    Assert.Equal("Q1 report", doc["file_title"]);
    Assert.Equal("Doe", doc["file_author"]);
    Assert.Equal("Finance", doc["file_subject"]);
    Assert.Equal("2026-01-01T00:00:00.000Z", doc["file_created"]);
    Assert.Equal("2026-02-03T04:05:06.000Z", doc["file_modified"]);
    Assert.Equal("Writer", doc["file_creator_app"]);
    Assert.Equal(
      ["title=Q1 report", "author=Doe", "author=Roe", "subject=Finance", "created=2026-01-01T00:00:00Z", "modified=2026-02-03T04:05:06Z", "creator_app=Writer", "dept=a=b"],
      Assert.IsType<string[]>(doc["file_meta"]));
    Assert.Equal(
      ["Q1 report", "Doe", "Roe", "Finance", "2026-01-01T00:00:00Z", "2026-02-03T04:05:06Z", "Writer", "a=b"],
      Assert.IsType<string[]>(doc["file_meta_text"]));
    Assert.False(doc.ContainsKey("file_keywords"));
  }

  [Theory]
  [InlineData("yesterday")]
  [InlineData("2026-13-01T00:00:00Z")]
  [InlineData("2026-01-01")]
  [InlineData("2026-01-01T00:00:00+02:00")]
  public void From_BadCreatedDate_LeavesFileCreatedOutButKeepsThePairInFileMeta(string value)
  {
    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(CreateRoot(), [new("created", value)]));

    Assert.False(doc.ContainsKey("file_created"));
    Assert.Equal(["created=" + value], Assert.IsType<string[]>(doc["file_meta"]));
  }

  [Fact]
  public void From_SeveralKeywords_AreMultiValued()
  {
    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(CreateRoot(), [new("keyword", "tax"), new("title", "t"), new("keyword", "2024")]));

    Assert.Equal(["tax", "2024"], Assert.IsType<string[]>(doc["file_keywords"]));
  }

  [Fact]
  public void From_PageTextWithHighlightMarkers_StripsThem()
  {
    Sheet root = CreateRoot();
    root.SetPageText("a\uE000b\uE001c");

    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(root, []));

    Assert.Equal("abc", doc["page_text"]);
  }

  [Theory]
  [InlineData("Invoice total 42")]
  [InlineData("")]
  public void From_KnownPageText_IsIndexed(string text)
  {
    Sheet root = CreateRoot();
    root.SetPageText(text);

    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(root, []));

    Assert.Equal(text, doc["page_text"]);
  }

  [Fact]
  public void From_SheetWithoutText_HasNoPageText()
  {
    Dictionary<string, object> doc = SolrSheetDocument.From(Entry(CreateRoot(), []));

    Assert.False(doc.ContainsKey("page_text"));
  }

  [Theory]
  [InlineData("README", null)]
  [InlineData("Invoice.PDF", "pdf")]
  [InlineData("archive.tar.GZ", "gz")]
  [InlineData("trailing.", null)]
  public void From_FileName_SetsFileExtFromTheLastDot(string fileName, string? expected)
  {
    Sheet root = CreateRoot();
    SourceFile file = SourceFile.CreateOriginal(root.SourceFileId, "blob", fileName, "application/pdf", 1, Hash, 1);

    Dictionary<string, object> doc = SolrSheetDocument.From(new SheetIndexEntry(root, 1, file, []));

    Assert.Equal(expected, doc.TryGetValue("file_ext", out object? ext) ? ext : null);
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SolrSheetDocument.From(null!)); // null! tests the guard.
  }

  private static Sheet CreateRoot() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice");

  private static SheetIndexEntry Entry(Sheet sheet, IReadOnlyList<MetadataEntry> metadata) =>
    new(sheet, 1, SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, Hash, 1), metadata);
}