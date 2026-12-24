using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class BlobKeyPrefixTests
{
  [Fact]
  public void For_FixedId_IsTheShardThenTheId()
  {
    Identity id = new(Guid.Parse("0193f0a1-b2c3-7d4e-8f50-a1b2c3d4e57c"));

    Assert.Equal("files/7c/0193f0a1b2c37d4e8f50a1b2c3d4e57c/", BlobKeyPrefix.For(id));
  }

  [Fact]
  public void For_AnyId_ShardIsTheIdsLastTwoCharacters()
  {
    for (int i = 0; i < 100; i++)
    {
      string[] parts = BlobKeyPrefix.For(new Identity(Guid.CreateVersion7())).Split('/');

      Assert.Equal(4, parts.Length);
      Assert.Equal(32, parts[2].Length);
      Assert.Equal(parts[2][^2..], parts[1]);
    }
  }

  [Fact]
  public void For_NullId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => BlobKeyPrefix.For(null!)); // Null is the case under test.
  }
}