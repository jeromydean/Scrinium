using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Tests.Health;

// Synthetic health answers for the admin pages' tests.
internal static class HealthTestData
{
  public static readonly DateTime CheckedAt = new(2026, 12, 23, 14, 0, 0, DateTimeKind.Utc);

  public static DependencyCheck Check(string name = "PostgreSQL", string status = "healthy") =>
    new(name, status, 12, name + " answered.", new Dictionary<string, long> { ["rows"] = 3 });

  public static ServiceInstance Instance(string service, string state = "live", string version = "1.0.0", string? migration = "20261223_Health", string host = "host-a") =>
    new(service + "-" + host, service, host, version, CheckedAt.AddHours(-2), CheckedAt.AddSeconds(-5), CheckedAt.AddSeconds(-5), state == "stopped" ? CheckedAt.AddMinutes(-1) : null, state, migration, null, [Check()]);

  public static HealthProblem Problem(string code = "dead-letters", string severity = "warning", string action = "retry-dead-letters", DateTime? since = null) =>
    new(code, severity, "Some changes were not delivered", "Search may miss them. Retry them.", action, since ?? CheckedAt.AddMinutes(-30));

  public static ProcessingBacklog Processing(int waiting = 0, int running = 0) =>
    new([new StageBacklog("split", waiting, running, 0)], waiting, running, 0, waiting > 0 ? CheckedAt.AddMinutes(-3) : null, [], [], [], 0, 0);

  public static CapacityReport Capacity() =>
    new([new NodeDisk("node-1", 50, 50, 50, "fine")], "85%", "90%", "95%", 1024 * 1024, [new TableSize("Sheets", 2048)]);

  public static HealthReport Report(
    IReadOnlyList<HealthProblem>? problems = null,
    IReadOnlyList<ServiceInstance>? instances = null,
    int backlog = 0,
    int waiting = 0,
    int running = 0,
    DateTime? checkedAt = null,
    SearchActivityReport? searches = null) =>
    new(
      checkedAt ?? CheckedAt,
      [Check()],
      instances ?? [Instance("api"), Instance("worker"), Instance("processing")],
      problems ?? [],
      "20261223_Health",
      [new OutboxConsumer("search-indexer", backlog, 0, backlog > 0 ? CheckedAt.AddMinutes(-1) : null, 40)],
      Processing(waiting, running),
      Capacity(),
      searches ?? Searches());

  public static SearchGroupTotals NoSearches { get; } = new(0, 0, 0, 0, 0, 0, 0);

  // 180 buckets of 10 s that end at CheckedAt; the given ones replace those at their index from the end (1 is the last).
  public static SearchActivityReport Searches(DateTime? startedAt = null, params (int FromEnd, SearchGroupTotals Searches, SearchGroupTotals FilterCounts)[] busy) =>
    new(
      "api-host-a",
      "host-a",
      startedAt ?? CheckedAt.AddHours(-2),
      10,
      Enumerable.Range(0, 180)
        .Select(i =>
        {
          DateTime start = CheckedAt.AddSeconds(-10 * (180 - i));
          (int _, SearchGroupTotals? searches, SearchGroupTotals? filterCounts) = busy.FirstOrDefault(b => b.FromEnd == 180 - i);
          return new SearchActivityBucket(start, searches ?? NoSearches, filterCounts ?? NoSearches);
        })
        .ToList());

  public static OutboxReport Outbox(params DeadLetterGroup[] groups) => new([new OutboxConsumer("search-indexer", 0, groups.Sum(g => g.Count), null, 0)], groups);

  public static DeadLetterGroup DeadLetters(string key, int count) =>
    new(key, key + " (sample)", count, CheckedAt.AddHours(-1), CheckedAt.AddMinutes(-5), ["sheet.indexed"]);

  public static UploadStats Uploads() =>
    new(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 23), [new UploadDayStats(new DateOnly(2026, 12, 23), 5, 3, 1, 1)]);

  public static StageTimes Stages() =>
    new(new DateOnly(2026, 12, 17), new DateOnly(2026, 12, 23), [new StageTimeStats("split", 1.5, 4, 9)]);

  public static SearchIndexRebuild Rebuild(string state = "building", long done = 50, long total = 200, bool cancelRequested = false) =>
    new(Guid.NewGuid(), state, "scrinium-2", 2, 1, Guid.NewGuid(), "Admin One", CheckedAt.AddMinutes(-10), CheckedAt.AddMinutes(-9), state is "done" or "failed" or "cancelled" ? CheckedAt.AddMinutes(-2) : null, done, total, 12.5, state == "failed" ? "OpenSearch refused" : null, cancelRequested);

  public static SearchIndexReport Index(SearchIndexRebuild? active = null, IReadOnlyList<SearchIndexRebuild>? recent = null, string mapping = "up-to-date") =>
    new("scrinium", "scrinium-1", CheckedAt.AddDays(-1), 1200, 300, 1204, 310, 4 * 1024 * 1024, 2, 1, "1s", mapping, mapping == "out-of-date" ? "The text field changed type." : null, active, recent ?? []);

  public static SearchClusterReport Cluster(int dataNodes = 1) =>
    new("dev", "yellow", dataNodes, [new SearchNodeInfo("node-1", ["data", "cluster_manager"], 40, 50, 50)], [new SearchShardInfo("scrinium-1", 0, true, "STARTED", "node-1", null), new SearchShardInfo("scrinium-1", 0, false, "UNASSIGNED", null, "No other node can hold a copy.")]);
}