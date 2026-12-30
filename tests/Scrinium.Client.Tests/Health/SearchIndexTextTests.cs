using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;

namespace Scrinium.Client.Tests.Health;

public sealed class SearchIndexTextTests
{
  [Theory]
  [InlineData("requested", "Waiting for the Worker", true)]
  [InlineData("building", "Copying", true)]
  [InlineData("finishing", "Switching over", true)]
  [InlineData("done", "Done", false)]
  [InlineData("failed", "Failed", false)]
  [InlineData("cancelled", "Cancelled", false)]
  public void State_Name_PlainWordsAndWhetherActive(string state, string text, bool active)
  {
    Assert.Equal((text, active), (SearchIndexText.State(state), SearchIndexText.IsActive(state)));
  }

  [Theory]
  [InlineData("up-to-date", "Up to date")]
  [InlineData("out-of-date", "Rebuild needed")]
  [InlineData("unknown", "Not checked yet")]
  public void Mapping_State_PlainWords(string mapping, string expected)
  {
    Assert.Equal(expected, SearchIndexText.Mapping(mapping));
  }

  [Fact]
  public void Progress_WithRate_DoneOfTotalAndRate()
  {
    SearchIndexRebuild rebuild = HealthTestData.Rebuild(done: 1000, total: 1204);

    Assert.Equal("1,000 of 1,204 sheets · 12 sheets/s", SearchIndexText.Progress(rebuild));
  }

  [Theory]
  [InlineData(50, 200, 25)]
  [InlineData(0, 0, 0)]
  [InlineData(300, 200, 100)]
  public void Percent_DoneAndTotal_ClampedToHundred(long done, long total, double expected)
  {
    Assert.Equal(expected, SearchIndexText.Percent(HealthTestData.Rebuild(done: done, total: total)));
  }

  [Theory]
  [InlineData(1, 1, true)]
  [InlineData(0, 1, false)]
  [InlineData(2, 3, false)]
  [InlineData(3, 3, true)]
  [InlineData(5, 0, false)]
  public void ReplicaHint_MoreReplicasThanNodesCanHold_Hints(int replicas, int dataNodes, bool hints)
  {
    Assert.Equal(hints, SearchIndexText.ReplicaHint(replicas, dataNodes) is not null);
  }

  [Fact]
  public void Shard_Unassigned_SaysWhy()
  {
    Assert.Equal("Shard 0 replica not placed: No other node can hold a copy.", SearchIndexText.Shard(new SearchShardInfo("i", 0, false, "UNASSIGNED", null, "No other node can hold a copy.")));
  }

  [Fact]
  public void Shard_Started_NamesTheNode()
  {
    Assert.Equal("Shard 1 primary on node-1", SearchIndexText.Shard(new SearchShardInfo("i", 1, true, "STARTED", "node-1", null)));
  }

  [Fact]
  public void Row_FinishedRebuild_WhoWhenHowLongAndResult()
  {
    RebuildRowItem row = SearchIndexText.Row(HealthTestData.Rebuild("failed"), TimeZoneInfo.Utc);

    Assert.Equal(("Admin One", "23 Dec 13:50", "7 min", "Failed: OpenSearch refused", true), (row.Who, row.WhenText, row.TookText, row.ResultText, row.IsFailed));
  }

  [Fact]
  public void Count_IndexedAndStored_BothNumbers()
  {
    Assert.Equal("1,200 sheets of 1,204 in the database", SearchIndexText.Count(1200, 1204, "sheets"));
  }
}