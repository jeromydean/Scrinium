using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SearchResultItemTests
{
  private static readonly Guid SheetId = Guid.NewGuid();
  private static readonly Guid RootId = Guid.NewGuid();

  [Fact]
  public void From_HitWithFileName_DetailIsPageAndFileName()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, RootId, 2, 10423, "Invoice_2024-03.pdf"));

    Assert.Equal(new SearchResultItem("Document 10423", "Page 3 · Invoice_2024-03.pdf", SheetId, RootId), item);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData(" ")]
  public void From_HitWithoutFileName_DetailIsThePageOnly(string? fileName)
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, RootId, 0, null, fileName));

    Assert.Equal(("Document ?", "Page 1"), (item.Title, item.Detail));
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchResultItem.From(null!)); // null! tests the guard.
  }
}