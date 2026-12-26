using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchSheetDocumentTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.FromHours(1));
  private static readonly string Hash = new('a', 64);

  [Fact]
  public void From_Sheet_IsFiledUnderItsBundleWithOwnFieldsNumberUploadFactsAndFileFields()
  {
    Identity bundleId = Identity.FromGuid(Guid.NewGuid());
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundleId, 2048, Identity.FromGuid(Guid.NewGuid()), 1, UploadedAt, TestPrincipals.Alice);
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "Invoice_2024-03.pdf", "application/pdf", 1234, Hash, 3);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(new SheetIndexEntry(sheet, 10423, file, [], []));

    Assert.Equal(bundleId.Value + "!" + sheet.Id.Value, doc["id"]);
    Assert.False(doc.ContainsKey("doc_type"));
    Assert.Equal(sheet.Id.Value.ToString(), doc["sheet_id"]);
    Assert.Equal(bundleId.Value.ToString(), doc["bundle_id"]);
    Assert.Equal(2048L, doc["position"]);
    Assert.Equal(sheet.SourceFileId.Value.ToString(), doc["source_file_id"]);
    Assert.Equal(1, doc["source_index"]);
    Assert.Equal(10423L, doc["doc_number"]);
    Assert.Equal("2026-12-19T09:00:00.000Z", doc["uploaded_at"]);
    Assert.Equal(TestPrincipals.Alice.Value.ToString(), doc["uploaded_by"]);
    Assert.Equal("Invoice_2024-03.pdf", doc["file_name"]);
    Assert.Equal("pdf", doc["file_ext"]);
    Assert.Equal("application/pdf", doc["content_type"]);
    Assert.Equal(1234L, doc["file_size"]);
    Assert.False(doc.ContainsKey("file_meta"));
  }

  [Theory]
  [InlineData("allowed_access_tokens")]
  [InlineData("doc_type")]
  [InlineData("root_id")]
  [InlineData("is_root")]
  [InlineData("sequence_number")]
  [InlineData("name")]
  public void From_SheetWithTokens_HasNoFieldOutsideTheMapping(string field)
  {
    // The mapping is strict: a field it doesn't list would make OpenSearch reject the document.
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), [], ["user:alice"]));

    Assert.False(doc.ContainsKey(field));
  }

  [Fact]
  public void From_SheetWithTokens_WritesTheBundlesTokensToAccessTokens()
  {
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), [], ["user:alice", "group:finance"]));

    Assert.Equal(["user:alice", "group:finance"], Assert.IsType<string[]>(doc["access_tokens"]));
    Assert.False(doc.ContainsKey("allowed_access_tokens"));
  }

  [Fact]
  public void From_SheetWithoutTokens_WritesAnEmptyAccessTokensList()
  {
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), []));

    Assert.Empty(Assert.IsType<string[]>(doc["access_tokens"]));
  }

  [Fact]
  public void From_ConversionsOriginal_UsesTheOriginalsNameContentTypeSizeAndMetadata()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob1", "Report.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 5000, Hash, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob2", 9000, new string('b', 64), 2);
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, conversion.Id, 0, UploadedAt, TestPrincipals.Alice);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(new SheetIndexEntry(sheet, 1, original, [new("author", "Doe")], []));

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

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), metadata));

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
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), [new("created", value)]));

    Assert.False(doc.ContainsKey("file_created"));
    Assert.Equal(["created=" + value], Assert.IsType<string[]>(doc["file_meta"]));
  }

  [Fact]
  public void From_SeveralKeywords_AreMultiValued()
  {
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), [new("keyword", "tax"), new("title", "t"), new("keyword", "2024")]));

    Assert.Equal(["tax", "2024"], Assert.IsType<string[]>(doc["file_keywords"]));
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void From_AnchorFlag_WrittenOnlyOnTheAnchorSheet(bool isAnchor)
  {
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), []) with { IsBundleAnchor = isAnchor });

    Assert.Equal(isAnchor, doc.ContainsKey("bundle_anchor"));
    if (isAnchor)
    {
      Assert.Equal(true, doc["bundle_anchor"]);
    }
  }

  [Fact]
  public void From_PageTextWithHighlightMarkers_StripsThem()
  {
    Sheet sheet = CreateSheet();
    sheet.SetPageText("a\uE000b\uE001c", PageTextSource.TextLayer);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(sheet, []));

    Assert.Equal("abc", doc["page_text"]);
  }

  [Theory]
  [InlineData("Invoice total 42")]
  [InlineData("")]
  public void From_KnownPageText_IsIndexed(string text)
  {
    Sheet sheet = CreateSheet();
    sheet.SetPageText(text, PageTextSource.TextLayer);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(sheet, []));

    Assert.Equal(text, doc["page_text"]);
  }

  [Theory]
  [InlineData(PageTextSource.TextLayer, "text_layer")]
  [InlineData(PageTextSource.Ocr, "ocr")]
  public void From_PageText_SetsTextSource(PageTextSource source, string expected)
  {
    Sheet sheet = CreateSheet();
    sheet.SetPageText("Scanned words", source);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(sheet, []));

    Assert.Equal(expected, doc["text_source"]);
  }

  [Fact]
  public void From_EmptyOcrText_StillSetsTextSource()
  {
    Sheet sheet = CreateSheet();
    sheet.SetPageText(string.Empty, PageTextSource.Ocr);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(sheet, []));

    Assert.Equal((string.Empty, "ocr"), (doc["page_text"], doc["text_source"]));
  }

  [Fact]
  public void TextSourceValue_NullOrUnknown_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchSheetDocument.TextSourceValue(null));
    Assert.Throws<ArgumentOutOfRangeException>(() => OpenSearchSheetDocument.TextSourceValue((PageTextSource)99));
  }

  [Fact]
  public void From_SheetWithoutText_HasNoPageText()
  {
    Dictionary<string, object> doc = OpenSearchSheetDocument.From(Entry(CreateSheet(), []));

    Assert.False(doc.ContainsKey("page_text"));
    Assert.False(doc.ContainsKey("text_source"));
  }

  [Theory]
  [InlineData("README", null)]
  [InlineData("Invoice.PDF", "pdf")]
  [InlineData("archive.tar.GZ", "gz")]
  [InlineData("trailing.", null)]
  public void From_FileName_SetsFileExtFromTheLastDot(string fileName, string? expected)
  {
    Sheet sheet = CreateSheet();
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", fileName, "application/pdf", 1, Hash, 1);

    Dictionary<string, object> doc = OpenSearchSheetDocument.From(new SheetIndexEntry(sheet, 1, file, [], []));

    Assert.Equal(expected, doc.TryGetValue("file_ext", out object? ext) ? ext : null);
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => OpenSearchSheetDocument.From(null!)); // null! tests the guard.
  }

  [Fact]
  public void From_BundleProperties_WritesTitleTypeIdAndTagIds()
  {
    Sheet sheet = CreateSheet();
    Identity type = Identity.FromGuid(new Guid("d0c70000-0000-4000-8000-000000000001"));
    Identity first = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000001"));
    Identity second = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000002"));

    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(sheet, []) with { Title = "Signed lease", DocumentTypeId = type, TagIds = [first, second] });

    Assert.Equal("Signed lease", document[OpenSearchFields.TitleField]);
    Assert.Equal(type.Value.ToString(), document[OpenSearchFields.DocumentTypeField]);
    Assert.Equal(new[] { first.Value.ToString(), second.Value.ToString() }, document[OpenSearchFields.TagsField]);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("  ")]
  public void From_NoProperties_LeavesTitleTypeAndTagsOut(string? title)
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), []) with { Title = title, TagIds = [] });

    Assert.False(document.ContainsKey(OpenSearchFields.TitleField));
    Assert.False(document.ContainsKey(OpenSearchFields.DocumentTypeField));
    Assert.False(document.ContainsKey(OpenSearchFields.TagsField));
  }

  [Theory]
  [InlineData("Signed lease", "File title", "scan.pdf", "Signed lease")]
  [InlineData(null, "File title", "scan.pdf", "File title")]
  [InlineData(" ", null, "scan.pdf", "scan.pdf")]
  public void From_SortTitle_IsTheTitleElseTheFileTitleElseTheFileName(string? title, string? fileTitle, string fileName, string expected)
  {
    Sheet sheet = CreateSheet();
    List<MetadataEntry> metadata = fileTitle is null ? [] : [new(FileMetadataKeys.Title, fileTitle)];

    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(sheet, metadata, fileName: fileName) with { Title = title });

    Assert.Equal(expected, document[OpenSearchFields.SortTitleField]);
  }

  [Fact]
  public void From_LongTitle_CutsSortTitleTo256Characters()
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), []) with { Title = new string('t', 300) });

    Assert.Equal(new string('t', 256), document[OpenSearchFields.SortTitleField]);
    Assert.Equal(new string('t', 300), document[OpenSearchFields.TitleField]);
  }

  [Theory]
  [InlineData(" Jane Doe ", "Jane Doe")]
  [InlineData("  ", null)]
  public void From_FileAuthor_SetsSortAuthorTrimmedOrLeavesItOut(string author, string? expected)
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), [new(FileMetadataKeys.Author, author)]));

    Assert.Equal(expected, document.TryGetValue(OpenSearchFields.SortAuthorField, out object? value) ? value : null);
  }

  [Fact]
  public void From_NoAuthor_LeavesSortAuthorOut()
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), []));

    Assert.False(document.ContainsKey(OpenSearchFields.SortAuthorField));
  }

  [Theory]
  [InlineData("application/pdf", "PDF")]
  [InlineData("text/plain; charset=utf-8", "TXT")]
  [InlineData("application/zip", null)]
  public void From_ContentType_SetsFileTypeToItsLabelOrLeavesItOut(string contentType, string? expected)
  {
    Sheet sheet = CreateSheet();
    SheetIndexEntry entry = new(sheet, 1, SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.bin", contentType, 1, Hash, 1), [], []);

    Dictionary<string, object> document = OpenSearchSheetDocument.From(entry);

    Assert.Equal(expected, document.TryGetValue(OpenSearchFields.FileTypeField, out object? value) ? value : null);
  }

  [Fact]
  public void From_PageCount_IsWritten()
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), []) with { PageCount = 12 });

    Assert.Equal(12, document[OpenSearchFields.PageCountField]);
  }

  [Fact]
  public void From_NoPageCount_LeavesItOut()
  {
    Dictionary<string, object> document = OpenSearchSheetDocument.From(Entry(CreateSheet(), []));

    Assert.False(document.ContainsKey(OpenSearchFields.PageCountField));
  }

  private static Sheet CreateSheet() => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, TestPrincipals.Alice);

  private static SheetIndexEntry Entry(Sheet sheet, IReadOnlyList<MetadataEntry> metadata, IReadOnlyList<string>? tokens = null, string fileName = "a.pdf") =>
    new(sheet, 1, SourceFile.CreateOriginal(sheet.SourceFileId, "blob", fileName, "application/pdf", 1, Hash, 1), metadata, tokens ?? []);

  [Fact]
  public void From_Barcodes_WritesEachValueOnce()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);
    BarcodeCorners corners = new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2));
    sheet.SetBarcodes(
    [
      PageBarcode.Create(sheet.SourceFileId, 0, 0, BarcodeType.Code128, "INV-1", corners),
      PageBarcode.Create(sheet.SourceFileId, 0, 1, BarcodeType.Qr, "INV-1", corners),
      PageBarcode.Create(sheet.SourceFileId, 0, 2, BarcodeType.Qr, "Lot 7", corners),
    ]);

    object barcodes = OpenSearchSheetDocument.From(EntryOf(sheet))[OpenSearchFields.BarcodesField];

    Assert.Equal(["INV-1", "Lot 7"], Assert.IsAssignableFrom<IEnumerable<string>>(barcodes));
  }

  [Fact]
  public void From_NoBarcodes_LeavesThemOut()
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, DateTimeOffset.UnixEpoch, TestPrincipals.Alice);

    Assert.False(OpenSearchSheetDocument.From(EntryOf(sheet)).ContainsKey(OpenSearchFields.BarcodesField));
  }

  private static SheetIndexEntry EntryOf(Sheet sheet) =>
    new(sheet, 1, SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1), [], []);
}