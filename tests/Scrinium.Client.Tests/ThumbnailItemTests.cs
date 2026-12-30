using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class ThumbnailItemTests
{
  [Theory]
  [InlineData(0, 1, "Sheet 1")]
  [InlineData(11, 12, "Sheet 12")]
  public void Constructor_Index_GivesOneBasedPageNumberAndLabel(int index, int pageNumber, string label)
  {
    ThumbnailItem item = new(Guid.NewGuid(), index);

    Assert.Equal(index, item.Index);
    Assert.Equal(pageNumber, item.PageNumber);
    Assert.Equal(label, item.Label);
    Assert.Null(item.Image);
    Assert.False(item.IsCurrent);
    Assert.False(item.HasFailed);
  }

  [Fact]
  public void Constructor_NegativeIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => new ThumbnailItem(Guid.NewGuid(), -1));
  }
}