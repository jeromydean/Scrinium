using Scrinium.Core.Health;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchClusterReaderTests
{
  private static readonly Uri Node = new("http://opensearch.test/");

  [Fact]
  public async Task GetClusterAsync_UnassignedReplica_ExplainsItInPlainWords()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"cluster_name":"dev","status":"yellow"}""");
    handler.ResponseBodies.Enqueue("""{"nodes":{"n1":{"name":"node-1","roles":["data","cluster_manager"],"jvm":{"mem":{"heap_used_percent":41}},"fs":{"total":{"total_in_bytes":1000,"available_in_bytes":400}}}}}""");
    handler.ResponseBodies.Enqueue("""[{"index":"scrinium-1","shard":"0","prirep":"p","state":"STARTED","node":"node-1"},{"index":"scrinium-1","shard":"0","prirep":"r","state":"UNASSIGNED","node":null}]""");
    handler.ResponseBodies.Enqueue("""{"index":"scrinium-1","shard":0,"primary":false,"can_allocate":"no","node_allocation_decisions":[{"deciders":[{"decider":"same_shard","decision":"NO"}]}]}""");

    SearchClusterView cluster = await new OpenSearchClusterReader(new HttpClient(handler) { BaseAddress = Node }, "scrinium").GetClusterAsync(TestContext.Current.CancellationToken);

    Assert.Equal(("dev", IndexHealth.Yellow, 1), (cluster.Name, cluster.Health, cluster.DataNodes));
    SearchNode node = Assert.Single(cluster.Nodes);
    Assert.Equal(("node-1", 41, 600L, 400L), (node.Name, node.HeapUsedPercent, node.DiskUsedBytes, node.DiskFreeBytes));
    Assert.Equal(["data", "cluster_manager"], node.Roles);
    Assert.Collection(
      cluster.Shards,
      p => Assert.Equal(new SearchShard("scrinium-1", 0, true, "STARTED", "node-1", null), p),
      r => Assert.Equal(new SearchShard("scrinium-1", 0, false, "UNASSIGNED", null, AllocationExplanations.SameNode), r));
    Assert.Equal("/_cat/shards/scrinium*", handler.Requests[2].Uri.AbsolutePath);
    Assert.Equal("/_cluster/allocation/explain", handler.Requests[3].Uri.AbsolutePath);
  }

  [Fact]
  public async Task GetIndexStatsAsync_Index_CountsSheetsWithoutEntriesBundlesAndSize()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"hits":{"total":{"value":120}},"aggregations":{"bundles":{"value":7}}}""");
    handler.ResponseBodies.Enqueue("""{"_all":{"total":{"store":{"size_in_bytes":4096}}}}""");

    SearchIndexStats? stats = await new OpenSearchClusterReader(new HttpClient(handler) { BaseAddress = Node }, "scrinium").GetIndexStatsAsync("scrinium-1", TestContext.Current.CancellationToken);

    Assert.Equal(new SearchIndexStats(120, 7, 4096), stats);
    Assert.Contains("""{"term":{"entry_kind":"sheet"}}""", handler.Requests[0].Body, StringComparison.Ordinal);
  }

  [Fact]
  public async Task GetIndexStatsAsync_MissingIndex_ReturnsNull()
  {
    RecordingHttpMessageHandler handler = new("{}", System.Net.HttpStatusCode.NotFound);

    Assert.Null(await new OpenSearchClusterReader(new HttpClient(handler) { BaseAddress = Node }, "scrinium").GetIndexStatsAsync("scrinium-1", TestContext.Current.CancellationToken));
  }

  [Fact]
  public void ParseShards_Rows_OrdersByIndexShardAndPrimaryFirst()
  {
    List<SearchShard> shards = OpenSearchClusterReader.ParseShards(
      """[{"index":"b","shard":"0","prirep":"r","state":"STARTED","node":"n"},{"index":"a","shard":"1","prirep":"p","state":"STARTED","node":"n"},{"index":"b","shard":"0","prirep":"p","state":"STARTED","node":"n"}]""");

    Assert.Equal([("a", 1, true), ("b", 0, true), ("b", 0, false)], shards.Select(s => (s.Index, s.Shard, s.Primary)));
  }

  [Fact]
  public void ParseDiskWatermarks_Levels_TransientOverPersistentOverDefaults()
  {
    DiskWatermarks marks = OpenSearchClusterReader.ParseDiskWatermarks(
      """{"persistent":{"cluster.routing.allocation.disk.watermark.low":"80%","cluster.routing.allocation.disk.watermark.high":"88%"},"transient":{"cluster.routing.allocation.disk.watermark.low":"75%"},"defaults":{"cluster.routing.allocation.disk.watermark.low":"85%","cluster.routing.allocation.disk.watermark.high":"90%","cluster.routing.allocation.disk.watermark.flood_stage":"5gb"}}""");

    Assert.Equal(new DiskWatermarks(DiskWatermark.Percent(75), DiskWatermark.Percent(88), DiskWatermark.Free(5L << 30)), marks);
  }

  [Fact]
  public void ParseDiskWatermarks_NothingSetOrUnreadable_UsesOpenSearchDefaults()
  {
    DiskWatermarks marks = OpenSearchClusterReader.ParseDiskWatermarks("""{"persistent":{"cluster.routing.allocation.disk.watermark.low":"lots"}}""");

    Assert.Equal(DiskWatermarks.Default, marks);
  }
}