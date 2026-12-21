using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

// The pair shapes come from the ING-5 spike (docs/benchmarks/ING-5.md), with synthetic values.
public class TikaMetadataMapperTests
{
  [Theory]
  [InlineData("dc:title", "Synthetic Title", "title")]
  [InlineData("dc:creator", "Synthetic Author", "author")]
  [InlineData("xmp:CreatorTool", "Synthetic Creator App", "creator_app")]
  [InlineData("pdf:docinfo:subject", "Synthetic Subject", "subject")]
  public void Map_WellKnownKey_IsRenamed(string tikaKey, string value, string key)
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new(tikaKey, value)]);

    Assert.Equal([new(key, value)], result);
  }

  [Theory]
  [InlineData("dcterms:created", "created")]
  [InlineData("dcterms:modified", "modified")]
  public void Map_UtcDate_IsRenamedInTheStoredFormat(string tikaKey, string key)
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new(tikaKey, "2025-03-04T08:20:30Z")]);

    Assert.Equal([new(key, "2025-03-04T08:20:30Z")], result);
  }

  [Fact]
  public void Map_DateWithAnOffset_IsConvertedToUtc()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dcterms:created", "2025-03-04T10:20:30+02:00")]);

    Assert.Equal([new("created", "2025-03-04T08:20:30Z")], result);
  }

  [Fact]
  public void Map_DateWithoutAZone_IsTakenAsUtc()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dcterms:modified", "2025-03-04T10:20:30")]);

    Assert.Equal([new("modified", "2025-03-04T10:20:30Z")], result);
  }

  [Fact]
  public void Map_DateThatDoesNotParse_StaysUnderItsRawKey()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dcterms:created", "0000-12-30T05:00:00Z")]);

    Assert.Equal([new("dcterms.created", "0000-12-30T05:00:00Z")], result);
  }

  [Fact]
  public void Map_SeveralCreators_GiveOneAuthorPairEach()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dc:creator", "First Author"), new("dc:creator", "Second Author")]);

    Assert.Equal([new("author", "First Author"), new("author", "Second Author")], result);
  }

  [Fact]
  public void Map_KeywordString_IsSplitAtCommasAndSemicolons()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("meta:keyword", "alpha, beta; gamma;; ,")]);

    Assert.Equal([new("keyword", "alpha"), new("keyword", "beta"), new("keyword", "gamma")], result);
  }

  [Fact]
  public void Map_PdfSubjectAndKeywords_KeepsTheSubjectOutOfTheKeywords()
  {
    // A PDF: dc:subject holds the keyword string and the Info Subject, dc:description the subject again.
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("dc:subject", "alpha, beta; gamma"),
      new("dc:subject", "Synthetic Subject"),
      new("dc:description", "Synthetic Subject"),
      new("pdf:docinfo:subject", "Synthetic Subject"),
      new("pdf:docinfo:keywords", "alpha, beta; gamma"),
      new("meta:keyword", "alpha, beta; gamma"),
    ]);

    Assert.Equal(
      [new("subject", "Synthetic Subject"), new("keyword", "alpha"), new("keyword", "beta"), new("keyword", "gamma")],
      result);
  }

  [Fact]
  public void Map_PdfWhoseXmpListsTheKeywords_DropsTheSplitKeywordEchoes()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("dc:subject", "Form A; FORM-1 "),
      new("dc:subject", "Form A"),
      new("dc:subject", "FORM-1"),
      new("xmp:dc:subject", "Form A"),
      new("xmp:dc:subject", "FORM-1"),
      new("meta:keyword", "Form A; FORM-1 "),
    ]);

    Assert.Equal([new("keyword", "Form A"), new("keyword", "FORM-1")], result);
  }

  [Fact]
  public void Map_OfficeSubjectAndComments_SubjectIsTheValueThatIsNotTheKeywords()
  {
    // An Office file: dc:subject holds the Subject and the keyword string; dc:description holds the Comments.
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("dc:description", "Synthetic Comments"),
      new("dc:subject", "Synthetic Subject"),
      new("dc:subject", "k1, k2"),
      new("meta:keyword", "k1, k2"),
    ]);

    Assert.Equal(
      [new("subject", "Synthetic Subject"), new("keyword", "k1"), new("keyword", "k2"), new("dc.description", "Synthetic Comments")],
      result);
  }

  [Fact]
  public void Map_OfficeKeywordsOnly_HasNoSubject()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dc:subject", "k1, k2"), new("meta:keyword", "k1, k2")]);

    Assert.Equal([new("keyword", "k1"), new("keyword", "k2")], result);
  }

  [Theory]
  [InlineData("tk:parsed-by")]
  [InlineData("tk:exception:warn")]
  [InlineData("TK:Parsed-By-Full-Set")]
  [InlineData("tk:content-type-magic-detected")]
  [InlineData("tk:content-type-parser-override")]
  [InlineData("tk:parse-time-millis")]
  [InlineData("tk:embedded-depth")]
  [InlineData("tk:version-count")]
  [InlineData("tk:resource-name")]
  [InlineData("Content-Type")]
  [InlineData("Content-Length")]
  [InlineData("Content-Encoding")]
  [InlineData("access-permission:can-print")]
  [InlineData("dc:format")]
  [InlineData("pdf:chars-per-page")]
  [InlineData("pdf:unmapped-unicode-chars-per-page")]
  [InlineData("pdf:total-unmapped-unicode-chars")]
  [InlineData("pdf:overall-percentage-unmapped-unicode-chars")]
  [InlineData("pdf:ocr-page-count")]
  [InlineData("pdf:annotation-types")]
  [InlineData("pdf:eof-offsets")]
  [InlineData("zip:detector-zip-file-opened")]
  public void Map_KeyThatDescribesTheParse_IsDropped(string key)
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new(key, "x"), new("dc:title", "kept")]);

    Assert.Equal([new("title", "kept")], result);
  }

  [Fact]
  public void Map_EchoesOfMappedValues_AreDropped()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("pdf:docinfo:title", "Synthetic Title"),
      new("dc:title", "Synthetic Title"),
      new("dc:title:x-default", "Synthetic Title"),
      new("xmp:dc:title", "Synthetic Title"),
      new("pdf:docinfo:creator", "Synthetic Author"),
      new("dc:creator", "Synthetic Author"),
      new("pdf:docinfo:creator-tool", "Synthetic Creator App"),
      new("xmp:CreatorTool", "Synthetic Creator App"),
      new("pdf:docinfo:modified", "2026-12-21T22:26:28Z"),
      new("xmp:MetadataDate", "2026-12-21T22:26:28Z"),
      new("dcterms:modified", "2026-12-21T22:26:28Z"),
    ]);

    Assert.Equal(
      [new("title", "Synthetic Title"), new("author", "Synthetic Author"), new("modified", "2026-12-21T22:26:28Z"), new("creator_app", "Synthetic Creator App")],
      result);
  }

  [Fact]
  public void Map_EchoOfAnUnmappedValue_IsDroppedAndTheOriginalKept()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("pdf:docinfo:producer", "Synthetic Producer"),
      new("xmp:pdf:Producer", "Synthetic Producer"),
      new("pdf:producer", "Synthetic Producer"),
    ]);

    Assert.Equal([new("pdf.producer", "Synthetic Producer")], result);
  }

  [Fact]
  public void Map_EchoKeyWithItsOwnValue_IsKept()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("pdf:docinfo:trapped", "False"), new("xmp:CreateDate", "0000-12-30T05:00:00Z")]);

    Assert.Equal([new("pdf.docinfo.trapped", "False"), new("xmp.CreateDate", "0000-12-30T05:00:00Z")], result);
  }

  [Fact]
  public void Map_OtherKeys_TurnColonsIntoDotsInInputOrderAfterTheWellKnownOnes()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("pdf:PDFVersion", "1.7"),
      new("tiff:ImageWidth", "16"),
      new("dc:title", "Synthetic Title"),
      new("Exif IFD0:Make", "Synthetic Camera"),
    ]);

    Assert.Equal(
      [new("title", "Synthetic Title"), new("pdf.PDFVersion", "1.7"), new("tiff.ImageWidth", "16"), new("Exif IFD0.Make", "Synthetic Camera")],
      result);
  }

  [Fact]
  public void Map_RepeatedPair_IsKeptOnce()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map(
    [
      new("dc:title", "Synthetic Title"),
      new("dc:title", "Synthetic Title"),
      new("pdf:annotationSubtypes", "Link"),
      new("pdf:annotationSubtypes", "Link"),
      new("pdf:annotationSubtypes", "Widget"),
    ]);

    Assert.Equal(
      [new("title", "Synthetic Title"), new("pdf.annotationSubtypes", "Link"), new("pdf.annotationSubtypes", "Widget")],
      result);
  }

  [Fact]
  public void Map_ValuesAreTrimmedAndBlankOnesDropped()
  {
    IReadOnlyList<MetadataEntry> result = TikaMetadataMapper.Map([new("dc:title", "  Synthetic Title  "), new("language", ""), new("dc:creator", "  ")]);

    Assert.Equal([new("title", "Synthetic Title")], result);
  }

  [Fact]
  public void Map_GpsKeys_AreLeftForThePolicyWhichDropsThem()
  {
    IReadOnlyList<MetadataEntry> mapped = TikaMetadataMapper.Map(
    [
      new("geo:lat", "12.5"),
      new("geo:long", "34.25"),
      new("GPS:GPS Latitude", "12° 30' 0\""),
      new("tiff:Make", "Synthetic Camera"),
    ]);

    IReadOnlyList<MetadataEntry> stored = FileMetadataPolicy.Apply(mapped);

    Assert.Equal([new("tiff.make", "Synthetic Camera")], stored);
  }

  [Fact]
  public void Map_Empty_ReturnsEmpty()
  {
    Assert.Empty(TikaMetadataMapper.Map([]));
  }

  [Fact]
  public void Map_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => TikaMetadataMapper.Map(null!)); // Null is the case under test.
  }
}