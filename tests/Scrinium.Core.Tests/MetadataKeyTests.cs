using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public class MetadataKeyTests
{
  [Theory]
  [InlineData("title", "title")]
  [InlineData("Title", "title")]
  [InlineData("CREATOR_APP", "creator_app")]
  [InlineData("Page Size", "page_size")]
  [InlineData("tiff.Software", "tiff.software")]
  [InlineData("x-custom", "x-custom")]
  [InlineData("key=value", "keyvalue")]
  [InlineData("Auteur (été)", "auteur_t")]
  [InlineData("_private", "private")]
  [InlineData("__.-key", "key")]
  [InlineData("  padded", "padded")]
  [InlineData("2nd", "2nd")]
  public void Normalize_RawKey_ReturnsNormalizedKey(string rawKey, string expected)
  {
    Assert.Equal(expected, MetadataKey.Normalize(rawKey));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("___")]
  [InlineData("=:/")]
  [InlineData("ééü")]
  public void Normalize_NothingUsable_ReturnsNull(string? rawKey)
  {
    Assert.Null(MetadataKey.Normalize(rawKey));
  }

  [Fact]
  public void Normalize_TooLong_IsCutToMaxLength()
  {
    string rawKey = new('k', MetadataKey.MaxLength + 10);

    string? key = MetadataKey.Normalize(rawKey);

    Assert.Equal(new string('k', MetadataKey.MaxLength), key);
  }

  [Fact]
  public void Normalize_InvalidCharactersBeforeTheLimit_KeepUpToMaxLengthValidCharacters()
  {
    string rawKey = "###" + new string('k', MetadataKey.MaxLength);

    Assert.Equal(new string('k', MetadataKey.MaxLength), MetadataKey.Normalize(rawKey));
  }

  [Theory]
  [InlineData("title", true)]
  [InlineData("tiff.software", true)]
  [InlineData("x-1_y", true)]
  [InlineData("9", true)]
  [InlineData("Title", false)]
  [InlineData("page size", false)]
  [InlineData("_private", false)]
  [InlineData(".key", false)]
  [InlineData("key=value", false)]
  [InlineData("", false)]
  [InlineData(null, false)]
  public void IsValid_Key_ReturnsWhetherItFollowsTheRules(string? key, bool expected)
  {
    Assert.Equal(expected, MetadataKey.IsValid(key));
  }

  [Fact]
  public void IsValid_TooLong_ReturnsFalse()
  {
    Assert.True(MetadataKey.IsValid(new string('k', MetadataKey.MaxLength)));
    Assert.False(MetadataKey.IsValid(new string('k', MetadataKey.MaxLength + 1)));
  }
}