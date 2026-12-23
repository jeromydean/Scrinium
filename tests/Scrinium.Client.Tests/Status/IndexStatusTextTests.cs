using Scrinium.Client.Api;
using Scrinium.Client.Status;

namespace Scrinium.Client.Tests.Status;

public class IndexStatusTextTests
{
  [Theory]
  [InlineData(0, 0, IndexStatusKind.UpToDate, "Search index up to date")]
  [InlineData(1, 0, IndexStatusKind.Indexing, "Indexing 1 change")]
  [InlineData(1284, 3, IndexStatusKind.Indexing, "Indexing 1,284 changes")]
  [InlineData(0, 1, IndexStatusKind.Failed, "1 change could not be indexed")]
  [InlineData(0, 12, IndexStatusKind.Failed, "12 changes could not be indexed")]
  public void For_Status_SaysWhereTheIndexIs(int pending, int failed, IndexStatusKind kind, string text)
  {
    Assert.Equal((kind, text), IndexStatusText.For(new IndexStatus(pending, failed, pending == 0)));
  }

  [Theory]
  [InlineData(0, 0)]
  [InlineData(12, 3)]
  public void For_NeedsRebuild_SaysSoWhateverTheCounts(int pending, int failed)
  {
    Assert.Equal((IndexStatusKind.Failed, IndexStatusText.NeedsRebuild), IndexStatusText.For(new IndexStatus(pending, failed, pending == 0, NeedsRebuild: true)));
  }

  [Fact]
  public void For_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => IndexStatusText.For(null!));
  }
}