using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class PageTextCountsTests
{
  private static readonly Identity FileId = Identity.FromGuid(Guid.NewGuid());

  [Fact]
  public void From_SheetsWithEachSource_CountsTextLayerOcrAndPending()
  {
    PageTextCounts counts = PageTextCounts.From(
    [
      new SheetTextSource(FileId, PageTextSource.TextLayer),
      new SheetTextSource(FileId, PageTextSource.TextLayer),
      new SheetTextSource(FileId, PageTextSource.Ocr),
      new SheetTextSource(FileId, null),
    ]);

    Assert.Equal(new PageTextCounts(TextLayer: 2, Ocr: 1, Pending: 1), counts);
  }

  [Fact]
  public void From_NoSheets_CountsZero()
  {
    Assert.Equal(new PageTextCounts(0, 0, 0), PageTextCounts.From([]));
  }
}