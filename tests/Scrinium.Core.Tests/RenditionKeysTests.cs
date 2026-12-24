using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class RenditionKeysTests
{
  private static readonly Identity SourceFileId = new(Guid.Parse("3f2a1b4c-0000-4000-8000-000000000001"));

  [Theory]
  [InlineData(0, RenditionKind.Thumbnail, "files/01/3f2a1b4c000040008000000000000001/0/thumbnail")]
  [InlineData(12, RenditionKind.Preview, "files/01/3f2a1b4c000040008000000000000001/12/preview")]
  [InlineData(3, RenditionKind.Page, "files/01/3f2a1b4c000040008000000000000001/3/page")]
  public void For_PageAndKind_BuildsStableKey(int sourceIndex, RenditionKind kind, string expected)
  {
    Assert.Equal(expected, RenditionKeys.For(SourceFileId, sourceIndex, kind));
  }

  [Fact]
  public void For_DifferentKinds_GiveDifferentKeys()
  {
    List<string> keys = Enum.GetValues<RenditionKind>().Select(kind => RenditionKeys.For(SourceFileId, 0, kind)).ToList();

    Assert.Equal(keys.Count, keys.Distinct().Count());
  }

  [Fact]
  public void For_NegativeIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => RenditionKeys.For(SourceFileId, -1, RenditionKind.Thumbnail));
  }

  [Fact]
  public void For_UnknownKind_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => RenditionKeys.For(SourceFileId, 0, (RenditionKind)99));
  }

  [Fact]
  public void For_NullSourceFileId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => RenditionKeys.For(null!, 0, RenditionKind.Thumbnail));
  }

  [Theory]
  [InlineData("page", RenditionKind.Page)]
  [InlineData("PAGE", RenditionKind.Page)]
  [InlineData("Preview", RenditionKind.Preview)]
  [InlineData("tHuMbNaIl", RenditionKind.Thumbnail)]
  public void TryParseKind_KnownNameInAnyCase_ReturnsKind(string text, RenditionKind expected)
  {
    bool parsed = RenditionKeys.TryParseKind(text, out RenditionKind kind);

    Assert.True(parsed);
    Assert.Equal(expected, kind);
  }

  [Theory]
  [InlineData("")]
  [InlineData(null)]
  [InlineData("pages")]
  [InlineData("Page ")]
  [InlineData("original")]
  public void TryParseKind_UnknownName_ReturnsFalse(string? text)
  {
    Assert.False(RenditionKeys.TryParseKind(text, out _));
  }

  [Fact]
  public void TryParseKind_SuffixOfEveryKindsKey_RoundTripsToSameKind()
  {
    foreach (RenditionKind kind in Enum.GetValues<RenditionKind>())
    {
      string key = RenditionKeys.For(SourceFileId, 0, kind);
      string suffix = key[(key.LastIndexOf('/') + 1)..];

      Assert.True(RenditionKeys.TryParseKind(suffix, out RenditionKind parsed));
      Assert.Equal(kind, parsed);
    }
  }

  [Fact]
  public void KindNames_Always_ListsOneNamePerKind()
  {
    Assert.Equal(["page", "preview", "thumbnail"], RenditionKeys.KindNames);
    Assert.Equal(Enum.GetValues<RenditionKind>().Length, RenditionKeys.KindNames.Count);
  }
}