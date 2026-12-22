using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class OcrWordsKeysTests
{
  private static readonly Identity FileId = new(Guid.Parse("3f2a0000-0000-0000-0000-000000000001"));

  [Fact]
  public void For_Page_IsTheFileIdThePageAndTheSuffix()
  {
    Assert.Equal("3f2a0000000000000000000000000001-4-ocrwords", OcrWordsKeys.For(FileId, 4));
  }

  [Fact]
  public void For_Page_IsNotARenditionKindName()
  {
    // The rendition endpoint parses the kind from the key's suffix; word boxes must never be served as a rendition.
    Assert.False(RenditionKeys.TryParseKind(OcrWordsKeys.Suffix, out _));
    Assert.All(Enum.GetValues<RenditionKind>(), kind => Assert.NotEqual(RenditionKeys.For(FileId, 4, kind), OcrWordsKeys.For(FileId, 4)));
  }

  [Fact]
  public void For_NegativePage_Throws()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => OcrWordsKeys.For(FileId, -1));
  }

  [Fact]
  public void For_NullFile_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => OcrWordsKeys.For(null!, 0)); // Null is the case under test.
  }
}