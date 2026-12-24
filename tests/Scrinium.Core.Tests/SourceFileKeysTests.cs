using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class SourceFileKeysTests
{
  [Fact]
  public void For_FixedId_IsSourceUnderTheFilesPrefix()
  {
    Identity id = new(Guid.Parse("0193f0a1-b2c3-7d4e-8f50-a1b2c3d4e57c"));

    Assert.Equal("files/7c/0193f0a1b2c37d4e8f50a1b2c3d4e57c/source", SourceFileKeys.For(id));
  }

  [Fact]
  public void For_NullId_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SourceFileKeys.For(null!)); // Null is the case under test.
  }
}