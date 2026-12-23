using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class IndexTargetsTests
{
  private const string Target = "scrinium-20261223100000";

  [Fact]
  public void For_NoRebuild_IsTheLiveIndexOnly()
  {
    Assert.Equal(IndexTargets.LiveOnly, IndexTargets.For(false, null));
  }

  [Theory]
  [InlineData(SearchIndexRebuildState.Building)]
  [InlineData(SearchIndexRebuildState.Finishing)]
  public void For_RebuildBuildingOrFinishing_AddsItsTarget(SearchIndexRebuildState state)
  {
    Assert.Equal(new IndexTargets(true, Target), IndexTargets.For(false, Rebuild(state)));
  }

  [Fact]
  public void For_RebuildRequested_IsTheLiveIndexOnly()
  {
    Assert.Equal(IndexTargets.LiveOnly, IndexTargets.For(false, Rebuild(SearchIndexRebuildState.Requested)));
  }

  [Fact]
  public void For_MappingOutOfDateAndBuilding_IsTheTargetOnly()
  {
    Assert.Equal(IndexTargets.Only(Target), IndexTargets.For(true, Rebuild(SearchIndexRebuildState.Building)));
  }

  [Fact]
  public void For_MappingOutOfDateWithoutRebuild_IsEmpty()
  {
    Assert.True(IndexTargets.For(true, null).IsEmpty);
  }

  [Fact]
  public void Only_BlankIndex_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => IndexTargets.Only(" "));
  }

  internal static SearchIndexRebuild Rebuild(SearchIndexRebuildState state)
  {
    SearchIndexRebuild rebuild = SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 2, 1, "1s", Identity.FromGuid(Guid.NewGuid()), new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc));
    if (state is SearchIndexRebuildState.Building or SearchIndexRebuildState.Finishing)
    {
      rebuild.StartBuilding(Target, 10, new DateTime(2026, 12, 23, 10, 0, 1, DateTimeKind.Utc));
    }

    if (state == SearchIndexRebuildState.Finishing)
    {
      rebuild.StartFinishing();
    }

    return rebuild;
  }
}