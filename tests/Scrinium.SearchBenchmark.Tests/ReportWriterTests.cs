using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Reporting;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class ReportWriterTests
{
  private static readonly LatencySummary Latency = new(40, 12.4, 30, 55.5);

  [Fact]
  public void Write_HasTheSectionsAndOneRowPerDataPoint()
  {
    string report = ReportWriter.Write(Results());

    Assert.StartsWith("# Search ACL filter benchmark on OpenSearch\n", report, StringComparison.Ordinal);
    Assert.Contains("\n## Setup\n", report, StringComparison.Ordinal);
    Assert.Contains("| Data | 1,000 sheets in 100 bundles", report, StringComparison.Ordinal);
    Assert.Contains("\n### Empty search (q=*:*)\n", report, StringComparison.Ordinal);
    Assert.Contains("| narrow (≤ 0.5%) | A | 12 | 30 | 56 | 12 | 30 | 56 | 3 |", report, StringComparison.Ordinal);
    Assert.Contains("\n## Same user (filter cache warm)\n", report, StringComparison.Ordinal);
    Assert.Contains("| Query | Profile | A | B |", report, StringComparison.Ordinal);
    Assert.Contains("| Empty search (q=*:*) | narrow (≤ 0.5%) | 12 / 30 | – |", report, StringComparison.Ordinal);
    Assert.Contains("| narrow (≤ 0.5%) | B | 10.0 | 12 | 30 | 56 | 30 |", report, StringComparison.Ordinal);
    Assert.Contains("| Container ACL | median container | 5 docs, 1.5 s | nothing |", report, StringComparison.Ordinal);
    Assert.Contains("| A: bundle join | 1.0 GiB |", report, StringComparison.Ordinal);
    Assert.DoesNotContain("\r", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Write_OpenSearchResults_NamesTheEngineItsSettingsAndTheCountTolerance()
  {
    RunResults results = Results() with { Engine = "OpenSearch", EngineSettings = "search.concurrent_segment_search.mode=auto", CountTolerance = 0.01, MaxCountError = 0.0021 };

    string report = ReportWriter.Write(results);

    Assert.StartsWith("# Search ACL filter benchmark on OpenSearch\n", report, StringComparison.Ordinal);
    Assert.Contains("| OpenSearch | ", report, StringComparison.Ordinal);
    Assert.Contains("search.concurrent_segment_search.mode=auto |", report, StringComparison.Ordinal);
    Assert.Contains("were within 1% of the generator's count of visible bundles; the furthest was 0.21% off", report, StringComparison.Ordinal);
    Assert.Contains("_cache/clear", report, StringComparison.Ordinal);
    Assert.Contains("## OpenSearch heap in use", report, StringComparison.Ordinal);
    Assert.DoesNotContain("| Solr |", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Write_ShapePoints_ShowsEachShapeWithItsP95DifferenceToBefore()
  {
    LatencySummary before = new(40, 10, 20, 30);
    LatencySummary slower = new(40, 12, 32.6, 40);
    RunResults results = Results() with
    {
      ShapePoints =
      [
        new ShapePoint(RequestShape.Before, UserProfile.Narrow, QueryKind.CommonWord, before, before, 3),
        new ShapePoint(RequestShape.MatchingPages, UserProfile.Narrow, QueryKind.CommonWord, slower, slower, 3),
        new ShapePoint(RequestShape.ExactSheetCount, UserProfile.Narrow, QueryKind.CommonWord, before, before, 3),
        new ShapePoint(RequestShape.Production, UserProfile.Narrow, QueryKind.CommonWord, slower, slower, 3),
      ],
    };

    string report = ReportWriter.Write(results);

    Assert.Contains("\n## Matching pages and their count (SEARCH-17, SEARCH-22)\n", report, StringComparison.Ordinal);
    Assert.Contains("| Query | Profile | Before (no pages, no sheet count) | inner_hits, pages=20 | track_total_hits: true | Production (both) |", report, StringComparison.Ordinal);
    Assert.Contains("| Common word | narrow (≤ 0.5%) | 10 / 20 | 12 / 33 (+13) | 10 / 20 (+0.0) | 12 / 33 (+13) |", report, StringComparison.Ordinal);
    Assert.Contains("| Common word | narrow (≤ 0.5%) | 20 | 33 | 20 | 33 |", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Write_NoShapePoints_LeavesTheSectionOut()
  {
    Assert.DoesNotContain("SEARCH-17", ReportWriter.Write(Results()), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(12.6, "+13")]
  [InlineData(0, "+0.0")]
  [InlineData(-0.44, "-0.4")]
  public void Delta_FormatsTheSignAndSize(double value, string expected)
  {
    Assert.Equal(expected, ReportWriter.Delta(value));
  }

  [Fact]
  public void Write_Title_ReplacesTheDefault()
  {
    string report = ReportWriter.Write(Results() with { Title = "SEARCH-14: OpenSearch at 10M sheets" });

    Assert.StartsWith("# SEARCH-14: OpenSearch at 10M sheets\n", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Merge_ExistingReport_KeepsTheTextAfterTheMarker()
  {
    string existing = "# old numbers\n" + ReportWriter.EndMarker + "\n\n## Summary\n\nMy recommendation.\n";

    string merged = ReportWriter.Merge(existing, Results());

    Assert.DoesNotContain("old numbers", merged, StringComparison.Ordinal);
    Assert.EndsWith(ReportWriter.EndMarker + "\n\n## Summary\n\nMy recommendation.\n", merged, StringComparison.Ordinal);
  }

  [Fact]
  public void Merge_NoReport_AddsThePlaceholder()
  {
    string merged = ReportWriter.Merge(null, Results());

    Assert.EndsWith(ReportWriter.EndMarker + "\n\n" + ReportWriter.SummaryPlaceholder, merged, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(null, "–")]
  [InlineData(0.04, "0.0")]
  [InlineData(9.94, "9.9")]
  [InlineData(10.4, "10")]
  [InlineData(1234.6, "1,235")]
  public void Ms_FormatsBySize(double? value, string expected)
  {
    Assert.Equal(expected, ReportWriter.Ms(value));
  }

  private static RunResults Results() => new()
  {
    Machine = new MachineInfo("Windows", 32, "10.1.0", 16, 16L << 30, 4L << 30),
    Generation = new BenchMeta(new DataShape { Sheets = 1000 }, 1101, 60, new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)),
    Bundles = 100,
    OverriddenBundles = 5,
    Index = new IndexStatus(1101, 1L << 30, 12),
    Settings = new RunSettings { Variants = [AclVariant.BundleJoin, AclVariant.ContainerIds] },
    Profiles = [new ProfileInfo(UserProfile.Narrow, 10, 0.001, 0.002, 0.005)],
    Words = [("common", "bbbb", 0.2)],
    Points =
    [
      new PointResult(AclVariant.BundleJoin, UserProfile.Narrow, QueryKind.All, Scenario.DistinctUsers, Latency, Latency, 3),
      new PointResult(AclVariant.BundleJoin, UserProfile.Narrow, QueryKind.All, Scenario.SameUser, Latency, Latency, 3),
    ],
    Loads = [new LoadResult(AclVariant.ContainerIds, UserProfile.Narrow, 8, 60, 600, Latency, Latency)],
    AclChanges =
    [
      new AclChangeResult("Container ACL", "median container", AclVariant.BundleJoin, 5, 1.5),
      new AclChangeResult("Container ACL", "median container", AclVariant.ContainerIds, 0, 0),
    ],
    Heap = [(AclVariant.BundleJoin, 1L << 30)],
    CorrectnessChecks = 80,
    FinishedAt = new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero),
    Duration = TimeSpan.FromMinutes(30),
  };
}