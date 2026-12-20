using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class SourceFileMetadataTests
{
  [Fact]
  public void Create_ValidInputs_SetsAllProperties()
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());

    SourceFileMetadata metadata = SourceFileMetadata.Create(sourceFileId, 2, "keyword", "scrinium");

    Assert.Equal(sourceFileId, metadata.SourceFileId);
    Assert.Equal(2, metadata.Ordinal);
    Assert.Equal("keyword", metadata.Key);
    Assert.Equal("scrinium", metadata.Value);
  }

  [Fact]
  public void Create_OrdinalZeroAndLongestValue_IsAllowed()
  {
    string value = new('v', FileMetadataPolicy.MaxValueLength);

    SourceFileMetadata metadata = SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), 0, "subject", value);

    Assert.Equal(0, metadata.Ordinal);
    Assert.Equal(value, metadata.Value);
  }

  [Fact]
  public void Create_NullSourceFileId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SourceFileMetadata.Create(null!, 0, "title", "x"));
  }

  [Fact]
  public void Create_NullKey_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), 0, null!, "x"));
  }

  [Fact]
  public void Create_NullValue_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), 0, "title", null!));
  }

  [Fact]
  public void Create_NegativeOrdinal_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), -1, "title", "x"));
  }

  [Theory]
  [InlineData("Title")]
  [InlineData("page size")]
  [InlineData("_title")]
  [InlineData("key=value")]
  [InlineData("")]
  public void Create_KeyNotNormalized_ThrowsArgumentException(string key)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), 0, key, "x"));

    Assert.Equal("key", ex.ParamName);
  }

  [Fact]
  public void Create_ValueTooLong_ThrowsArgumentException()
  {
    string value = new('v', FileMetadataPolicy.MaxValueLength + 1);

    ArgumentException ex = Assert.Throws<ArgumentException>(() => SourceFileMetadata.Create(Identity.FromGuid(Guid.NewGuid()), 0, "subject", value));

    Assert.Equal("value", ex.ParamName);
  }
}