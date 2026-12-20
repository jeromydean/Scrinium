using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class MetadataPairsTests
{
  [Theory]
  [InlineData("author", "Doe", "author=Doe")]
  [InlineData("dept", "a=b", "dept=a=b")]
  [InlineData("note", "", "note=")]
  public void Encode_ValidKey_JoinsWithEquals(string key, string value, string expected)
  {
    Assert.Equal(expected, MetadataPairs.Encode(key, value));
  }

  [Theory]
  [InlineData("Author")]
  [InlineData("a=b")]
  [InlineData("")]
  [InlineData("_x")]
  public void Encode_InvalidKey_ThrowsArgumentException(string key)
  {
    Assert.Throws<ArgumentException>(() => MetadataPairs.Encode(key, "v"));
  }

  [Fact]
  public void Encode_NullValue_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => MetadataPairs.Encode("k", null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData("author=Doe", "author", "Doe")]
  [InlineData("dept=a=b", "dept", "a=b")]
  [InlineData("note=", "note", "")]
  public void TryParse_ValidPair_SplitsAtTheFirstEquals(string pair, string expectedKey, string expectedValue)
  {
    Assert.True(MetadataPairs.TryParse(pair, out string? key, out string? value));
    Assert.Equal(expectedKey, key);
    Assert.Equal(expectedValue, value);
  }

  [Theory]
  [InlineData("no-equals")]
  [InlineData("=value")]
  [InlineData("Author=Doe")]
  [InlineData("a b=c")]
  [InlineData(null)]
  public void TryParse_MissingEqualsOrInvalidKey_ReturnsFalse(string? pair)
  {
    Assert.False(MetadataPairs.TryParse(pair, out string? key, out string? value));
    Assert.Null(key);
    Assert.Null(value);
  }

  [Fact]
  public void TryParse_EncodedPair_RoundTrips()
  {
    Assert.True(MetadataPairs.TryParse(MetadataPairs.Encode("x.y-z_1", "v=w"), out string? key, out string? value));
    Assert.Equal(("x.y-z_1", "v=w"), (key, value));
  }
}