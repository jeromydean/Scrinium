using Scrinium.Client.Viewing;

namespace Scrinium.Client.Tests;

public sealed class LinkedPagingTests
{
  private static readonly LinkedPageState Source = new(Index: 4, PageCount: 10, IsShown: true, IsLinked: true);

  [Theory]
  [InlineData(2, 1, 3)]
  [InlineData(2, -1, 1)]
  [InlineData(2, 5, 7)]
  [InlineData(7, 5, 9)]
  [InlineData(1, -3, 0)]
  public void TargetIndex_ShownAndLinked_MovesByTheSameNumberOfPagesStoppingAtAnEnd(int otherIndex, int delta, int expected)
  {
    LinkedPageState other = new(otherIndex, PageCount: 10, IsShown: true, IsLinked: true);

    Assert.Equal(expected, LinkedPaging.TargetIndex(Source, delta, other));
  }

  [Theory]
  [InlineData(9, 1)]
  [InlineData(0, -2)]
  public void TargetIndex_OtherAlreadyAtThatEnd_StaysWhereItIs(int otherIndex, int delta)
  {
    LinkedPageState other = new(otherIndex, PageCount: 10, IsShown: true, IsLinked: true);

    Assert.Null(LinkedPaging.TargetIndex(Source, delta, other));
  }

  [Theory]
  [InlineData(false, true, true, true, 10)]
  [InlineData(true, false, true, true, 10)]
  [InlineData(true, true, false, true, 10)]
  [InlineData(true, true, true, false, 10)]
  [InlineData(true, true, true, true, 0)]
  public void TargetIndex_EitherHiddenOrUnlinkedOrNotLoaded_StaysWhereItIs(bool sourceShown, bool sourceLinked, bool otherShown, bool otherLinked, int otherPages)
  {
    LinkedPageState source = Source with { IsShown = sourceShown, IsLinked = sourceLinked };
    LinkedPageState other = new(0, otherPages, otherShown, otherLinked);

    Assert.Null(LinkedPaging.TargetIndex(source, 1, other));
  }

  [Fact]
  public void TargetIndex_ZeroDelta_StaysWhereItIs()
  {
    Assert.Null(LinkedPaging.TargetIndex(Source, 0, new LinkedPageState(3, 10, true, true)));
  }
}