using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class InspectorFormatTests
{
  // A fixed zone two hours east of UTC, so local-time conversions are visible.
  private static readonly TimeZoneInfo Plus2 = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

  [Theory]
  [InlineData("title", "Title")]
  [InlineData("author", "Author")]
  [InlineData("keyword", "Keywords")]
  [InlineData("created", "Created")]
  [InlineData("modified", "Modified")]
  [InlineData("creator_app", "Creator tool")]
  [InlineData("pdf.producer", "Producer")]
  public void KeyName_WellKnownKey_ReturnsTheReadableName(string key, string expected)
  {
    Assert.Equal(expected, InspectorFormat.KeyName(key));
  }

  [Theory]
  [InlineData("custom.reference_no")]
  [InlineData("x")]
  public void KeyName_UnknownKey_StaysAsStored(string key)
  {
    Assert.Equal(key, InspectorFormat.KeyName(key));
  }

  [Fact]
  public void Date_UtcTime_IsShownInTheGivenZone()
  {
    Assert.Equal("12 Jun 2024, 11:14", InspectorFormat.Date(new DateTimeOffset(2024, 6, 12, 9, 14, 0, TimeSpan.Zero), Plus2));
  }

  [Fact]
  public void MetadataRows_PairsWithRepeatedKeyAndDates_JoinsRepeatsAndShowsDatesInLocalTime()
  {
    IReadOnlyList<InspectorRow> rows = InspectorFormat.MetadataRows(
    [
      new MetadataPair("title", "Lease"),
      new MetadataPair("keyword", "lease"),
      new MetadataPair("created", "2024-06-12T09:14:00Z"),
      new MetadataPair("keyword", "harbor"),
      new MetadataPair("modified", "not a date"),
      new MetadataPair("custom.key", "2024-06-12T09:14:00Z"),
    ],
      Plus2);

    Assert.Equal(
      [
        new InspectorRow("Title", "Lease"),
        new InspectorRow("Keywords", "lease, harbor"),
        new InspectorRow("Created", "12 Jun 2024, 11:14"),
        new InspectorRow("Modified", "not a date"),
        new InspectorRow("custom.key", "2024-06-12T09:14:00Z"),
      ],
      rows);
  }

  [Fact]
  public void MetadataRows_NoPairs_ReturnsNoRows()
  {
    Assert.Empty(InspectorFormat.MetadataRows([], Plus2));
  }

  [Theory]
  [InlineData(14, false, "Show all 14 keys")]
  [InlineData(3, true, "Open file metadata")]
  public void MetadataLinkText_Count_NamesItUnlessAllAreShown(int count, bool allShown, string expected)
  {
    Assert.Equal(expected, InspectorFormat.MetadataLinkText(count, allShown));
  }

  [Theory]
  [InlineData("", "")]
  [InlineData("one line", "one line")]
  [InlineData("a\r\nb\n\nc\td\n", "a b c d")]
  public void OneLine_LineBreaksAndTabs_BecomeOneSpace(string value, string expected)
  {
    Assert.Equal(expected, InspectorFormat.OneLine(value));
  }

  [Fact]
  public void FileMetadataRows_RepeatedKey_JoinsTheValuesAndKeepsTheStoredKeyAndFile()
  {
    IReadOnlyList<FileMetadataRow> rows = InspectorFormat.FileMetadataRows(
      "Lease.pdf",
      [new MetadataPair("creator_app", "Writer"), new MetadataPair("keyword", "a"), new MetadataPair("x.y", "1"), new MetadataPair("keyword", "b")],
      Plus2);

    Assert.Equal(
      [
        new FileMetadataRow("Lease.pdf", "Creator tool", "Writer", "creator_app"),
        new FileMetadataRow("Lease.pdf", "Keywords", "a, b", "keyword"),
        new FileMetadataRow("Lease.pdf", "x.y", "1", "x.y"),
      ],
      rows);
  }

  [Theory]
  [InlineData(0, 0, 0, 0, "No access entries")]
  [InlineData(0, 0, 1, 0, "Shared with 1 role")]
  [InlineData(2, 0, 0, 0, "Shared with 2 people")]
  [InlineData(1, 1, 0, 0, "Shared with 1 person and 1 group")]
  [InlineData(1, 1, 2, 0, "Shared with 1 person, 1 group and 2 roles")]
  [InlineData(3, 2, 1, 1, "Shared with 3 people, 2 groups, 1 role and 1 other entry")]
  [InlineData(0, 0, 0, 2, "Shared with 2 other entries")]
  public void AccessSentence_Counts_NamesEachKindWithSingularAndPlural(int people, int groups, int roles, int other, string expected)
  {
    Assert.Equal(expected, InspectorFormat.AccessSentence(new AccessSummary(people, groups, roles, other)));
  }

  [Theory]
  [InlineData(10, 2, 0, "Text layer: 10 sheets · OCR: 2 sheets")]
  [InlineData(1, 0, 1, "Text layer: 1 sheet · Not extracted yet: 1 sheet")]
  [InlineData(0, 0, 0, "No text yet")]
  public void TextSources_Counts_ListsTheSourcesWithPages(int textLayer, int ocr, int pending, string expected)
  {
    Assert.Equal(expected, InspectorFormat.TextSources(new PageTextCounts(textLayer, ocr, pending)));
  }

  [Theory]
  [InlineData(10, 2, 0, "Text: 10 sheets text layer, 2 OCR")]
  [InlineData(0, 1, 0, "Text: 1 sheet OCR")]
  [InlineData(0, 0, 3, "Text: 3 sheets not extracted yet")]
  [InlineData(0, 0, 0, "Text: none yet")]
  public void StatusLine_Counts_SaysWhereTheTextComesFrom(int textLayer, int ocr, int pending, string expected)
  {
    Assert.Equal(expected, InspectorFormat.StatusLine(new PageTextCounts(textLayer, ocr, pending)));
  }

  [Theory]
  [InlineData(0, "0 bytes")]
  [InlineData(1, "1 byte")]
  [InlineData(1023, "1023 bytes")]
  [InlineData(90_112, "88 KB")]
  [InlineData(2_516_582, "2.4 MB")]
  [InlineData(3_221_225_472, "3.0 GB")]
  public void Size_Bytes_ReadableUnit(long bytes, string expected)
  {
    Assert.Equal(expected, InspectorFormat.Size(bytes));
  }

  [Theory]
  [InlineData("you", "19 Dec 2026, 11:00 by you")]
  [InlineData("someone_else", "19 Dec 2026, 11:00 by someone else")]
  public void Uploaded_CreatedBy_SaysWhenAndYouOrSomeoneElse(string createdBy, string expected)
  {
    BundleDetails details = new(Guid.NewGuid(), 1, null, "Document 1", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), createdBy, 1, [], new PageTextCounts(0, 0, 0), new AccessSummary(0, 0, 0, 0));

    Assert.Equal(expected, DetailPart.TextOf(InspectorFormat.Uploaded(details, Plus2)));
  }

  // UI-46: the uploader is named, and a click filters by them.
  [Theory]
  [InlineData("you", "Robin Diaz", "you", true)]
  [InlineData("someone_else", "Dana Smith", "Dana Smith", false)]
  public void Uploaded_KnownUploader_IsALink(string createdBy, string name, string shown, bool isMe)
  {
    Guid uploader = Guid.NewGuid();
    BundleDetails details = new(Guid.NewGuid(), 1, null, "Document 1", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), createdBy, 1, [], new PageTextCounts(0, 0, 0), new AccessSummary(0, 0, 0, 0), CreatedById: uploader, CreatedByName: name);

    IReadOnlyList<DetailPart> parts = InspectorFormat.Uploaded(details, Plus2);

    Assert.Equal("19 Dec 2026, 11:00 by " + shown, DetailPart.TextOf(parts));
    Assert.Equal(new FilterLink(SearchFilterKind.UploadedBy, shown, uploader.ToString(), isMe), parts[^1].Link);
  }

  [Fact]
  public void MetadataRows_TwoAuthors_EachIsALinkWithItsExactName()
  {
    InspectorRow row = Assert.Single(InspectorFormat.MetadataRows([new MetadataPair("author", "Alex Morgan"), new MetadataPair("author", "Jo Lee ")], Plus2));

    Assert.Equal(new InspectorRow("Author", "Alex Morgan, Jo Lee "), row);
    Assert.Equal(["Alex Morgan", "Jo Lee "], row.Parts.Select(p => p.Link?.Value).OfType<string>());
    Assert.True(row.HasLinks);
  }

  [Theory]
  [InlineData("text_layer", InspectorFormat.FromTextLayer)]
  [InlineData("ocr", InspectorFormat.FromOcr)]
  [InlineData("pending", InspectorFormat.NotExtracted)]
  [InlineData(null, InspectorFormat.NotExtracted)]
  public void TextSource_Source_ReturnsItsLine(string? source, string expected)
  {
    Assert.Equal(expected, InspectorFormat.TextSource(source));
  }

  [Fact]
  public void FileLine_File_IsNameAndSize()
  {
    Assert.Equal("Lease.pdf · 2.4 MB", InspectorFormat.FileLine(new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2_516_582, 3)));
  }

  [Theory]
  [InlineData("code128", "Code 128")]
  [InlineData("qr", "QR code")]
  [InlineData("future_code", "future_code")]
  public void BarcodeType_Name_IsReadableOrShownAsItIs(string type, string expected)
  {
    Assert.Equal(expected, InspectorFormat.BarcodeType(type));
  }

  [Fact]
  public void BarcodeType_EveryTypeOfTheApi_HasAReadableName()
  {
    // The client doesn't share the server's enum, so the names are kept in step here.
    Assert.All(ApiBarcodeTypes, type => Assert.NotEqual(type, InspectorFormat.BarcodeType(type)));
  }

  private static readonly string[] ApiBarcodeTypes =
  [
    "code128", "code39", "code93", "codabar", "ean13", "ean8", "upc_a", "upc_e", "data_bar", "itf14", "itf", "qr", "micro_qr",
    "rectangular_micro_qr", "data_matrix", "pdf417", "micro_pdf417", "aztec", "maxi_code",
  ];
}