using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class SearchIndexRebuildTests
{
  private static readonly DateTime At = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
  private static readonly Identity Admin = Identity.FromGuid(Guid.NewGuid());

  [Fact]
  public void Request_ValidValues_IsRequestedAndActiveWithNothingDone()
  {
    SearchIndexRebuild rebuild = SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 3, 1, "5s", Admin, At);

    Assert.Equal(SearchIndexRebuildState.Requested, rebuild.State);
    Assert.True(rebuild.IsActive);
    Assert.False(rebuild.WritesToTarget);
    Assert.Equal((3, 1, "5s", Admin, At), (rebuild.Shards, rebuild.Replicas, rebuild.RefreshInterval, rebuild.RequestedBy, rebuild.RequestedAt));
    Assert.Null(rebuild.TargetIndex);
  }

  [Theory]
  [InlineData(0, 0)]
  [InlineData(1, -1)]
  public void Request_ShardsBelowOneOrNegativeReplicas_ThrowsArgumentOutOfRangeException(int shards, int replicas)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), shards, replicas, "1s", Admin, At));
  }

  [Fact]
  public void StartBuilding_Requested_SetsTheTargetTotalAndStartAndWritesToTheTarget()
  {
    SearchIndexRebuild rebuild = New();

    rebuild.StartBuilding("scrinium-20261223100000", 42, At.AddSeconds(5));

    Assert.Equal(SearchIndexRebuildState.Building, rebuild.State);
    Assert.Equal(("scrinium-20261223100000", 42L, At.AddSeconds(5)), (rebuild.TargetIndex, rebuild.Total, rebuild.StartedAt!.Value));
    Assert.True(rebuild.WritesToTarget);
  }

  [Fact]
  public void StartBuilding_AlreadyBuilding_ThrowsInvalidOperationException()
  {
    SearchIndexRebuild rebuild = New();
    rebuild.StartBuilding("scrinium-20261223100000", 1, At);

    Assert.Throws<InvalidOperationException>(() => rebuild.StartBuilding("scrinium-20261223100001", 1, At));
  }

  [Fact]
  public void StartFinishing_NotBuilding_ThrowsInvalidOperationException()
  {
    Assert.Throws<InvalidOperationException>(() => New().StartFinishing());
  }

  [Theory]
  [InlineData(SearchIndexRebuildState.Done)]
  [InlineData(SearchIndexRebuildState.Failed)]
  [InlineData(SearchIndexRebuildState.Cancelled)]
  public void Finish_EndState_EndsItAndReleasesTheLease(SearchIndexRebuildState outcome)
  {
    SearchIndexRebuild rebuild = New();
    rebuild.Claim("worker-a", At.AddMinutes(2));

    rebuild.Finish(outcome, "why", At.AddMinutes(1));

    Assert.Equal(outcome, rebuild.State);
    Assert.False(rebuild.IsActive);
    Assert.Null(rebuild.LockedBy);
    Assert.Null(rebuild.LockedUntil);
    Assert.Equal("why", rebuild.LastError);
  }

  [Fact]
  public void Finish_ActiveState_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => New().Finish(SearchIndexRebuildState.Building, null, At));
  }

  [Fact]
  public void RatePerSecond_TenSecondsAfterStartWithAHundredDone_IsTen()
  {
    SearchIndexRebuild rebuild = New();
    rebuild.StartBuilding("scrinium-20261223100000", 500, At);
    rebuild.RecordProgress(100, Identity.FromGuid(Guid.NewGuid()));

    Assert.Equal(10, rebuild.RatePerSecond(At.AddSeconds(10)));
  }

  [Fact]
  public void RatePerSecond_NotStarted_IsZero()
  {
    Assert.Equal(0, New().RatePerSecond(At.AddHours(1)));
  }

  [Fact]
  public void TruncateError_LongerThanTheColumn_IsCut()
  {
    Assert.Equal(SearchIndexRebuild.MaxErrorLength, SearchIndexRebuild.TruncateError(new string('x', SearchIndexRebuild.MaxErrorLength + 5)).Length);
  }

  private static SearchIndexRebuild New() => SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 1, 0, "1s", Admin, At);
}