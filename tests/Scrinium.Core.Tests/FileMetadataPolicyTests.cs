using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Core.Tests;

public class FileMetadataPolicyTests
{
  [Fact]
  public void Apply_ValidPairs_KeepsThemInOrder()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply(
    [
      new("title", "Invoice"),
      new("author", "Synthetic Author"),
    ]);

    Assert.Equal([new("title", "Invoice"), new("author", "Synthetic Author")], result);
  }

  [Fact]
  public void Apply_RawKeys_AreNormalized()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new("Page Size", "A4")]);

    Assert.Equal([new("page_size", "A4")], result);
  }

  [Fact]
  public void Apply_KeyThatNormalizesToNothing_IsDropped()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new("___", "x"), new("title", "kept")]);

    Assert.Equal([new("title", "kept")], result);
  }

  [Theory]
  [InlineData("gps")]
  [InlineData("GPSLatitude")]
  [InlineData("gps.longitude")]
  [InlineData("gps_altitude")]
  [InlineData("location")]
  [InlineData("Latitude")]
  [InlineData("longitude")]
  [InlineData("altitude")]
  [InlineData("exif.GPSLatitude")]
  [InlineData("xmp.location")]
  [InlineData("geo.lat")]
  [InlineData("geo.long")]
  [InlineData("geo.alt")]
  [InlineData("exif.geo.lat")]
  public void Apply_LocationKey_IsDropped(string key)
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new(key, "52.37"), new("title", "kept")]);

    Assert.Equal([new("title", "kept")], result);
  }

  [Theory]
  [InlineData("locations_visited")]
  [InlineData("altitude_unit_note")]
  [InlineData("geometry")]
  [InlineData("pdf.geography")]
  public void IsLocationKey_KeyOnlyResemblingLocation_ReturnsFalse(string key)
  {
    Assert.False(FileMetadataPolicy.IsLocationKey(key));
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("\t\n")]
  public void Apply_EmptyValue_IsDropped(string value)
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new("subject", value)]);

    Assert.Empty(result);
  }

  [Fact]
  public void Apply_NullEntryOrValue_IsDropped()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([null!, new("subject", null!), new("title", "kept")]);

    Assert.Equal([new("title", "kept")], result);
  }

  [Fact]
  public void Apply_ValueWithSurroundingWhitespace_IsTrimmed()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new("title", "  Invoice \r\n")]);

    Assert.Equal("Invoice", Assert.Single(result).Value);
  }

  [Fact]
  public void Apply_LongValue_IsCutToMaxValueLength()
  {
    string value = new('v', FileMetadataPolicy.MaxValueLength + 50);

    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply([new("subject", value)]);

    Assert.Equal(new string('v', FileMetadataPolicy.MaxValueLength), Assert.Single(result).Value);
  }

  [Fact]
  public void Apply_MoreThanMaxPairs_KeepsTheFirstAndReportsTheDropped()
  {
    List<MetadataEntry> entries = Enumerable.Range(0, FileMetadataPolicy.MaxPairs + 5)
      .Select(i => new MetadataEntry("key" + i, "value"))
      .ToList();

    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply(entries, out int dropped);

    Assert.Equal(FileMetadataPolicy.MaxPairs, result.Count);
    Assert.Equal("key0", result[0].Key);
    Assert.Equal("key" + (FileMetadataPolicy.MaxPairs - 1), result[^1].Key);
    Assert.Equal(5, dropped);
  }

  [Fact]
  public void Apply_ExactlyMaxPairs_DropsNone()
  {
    List<MetadataEntry> entries = Enumerable.Range(0, FileMetadataPolicy.MaxPairs)
      .Select(i => new MetadataEntry("key" + i, "value"))
      .ToList();

    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply(entries, out int dropped);

    Assert.Equal(FileMetadataPolicy.MaxPairs, result.Count);
    Assert.Equal(0, dropped);
  }

  [Fact]
  public void Apply_DroppedPairs_DoNotCountTowardsTheLimit()
  {
    List<MetadataEntry> entries = [new("gps.latitude", "1"), new("empty", " ")];
    entries.AddRange(Enumerable.Range(0, FileMetadataPolicy.MaxPairs).Select(i => new MetadataEntry("key" + i, "value")));

    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply(entries, out int dropped);

    Assert.Equal(FileMetadataPolicy.MaxPairs, result.Count);
    Assert.Equal(0, dropped);
  }

  [Fact]
  public void Apply_DuplicateKeys_AreKeptInOrder()
  {
    IReadOnlyList<MetadataEntry> result = FileMetadataPolicy.Apply(
    [
      new("keyword", "synthetic"),
      new("title", "Invoice"),
      new("Keyword", "scrinium"),
    ]);

    Assert.Equal([new("keyword", "synthetic"), new("title", "Invoice"), new("keyword", "scrinium")], result);
  }

  [Fact]
  public void Apply_Empty_ReturnsEmpty()
  {
    Assert.Empty(FileMetadataPolicy.Apply([]));
  }

  [Fact]
  public void Apply_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => FileMetadataPolicy.Apply(null!));
  }
}