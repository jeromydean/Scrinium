using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Reporting;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BundleReportTests
{
  [Theory]
  [InlineData(new[] { true, true, false }, 2, 3)]
  [InlineData(new[] { true, true }, 5, 2)]
  [InlineData(new[] { false }, 0, 50)]
  [InlineData(new bool[0], 0, 50)]
  public void VerifyOrder_TogetherFirst_Passes(bool[] rows, int visible, int pageRows)
  {
    BundleBenchmark.VerifyOrder(rows, visible, pageRows);
  }

  [Theory]
  [InlineData(new[] { true, false, true }, 2, 3)]
  [InlineData(new[] { true, false }, 2, 2)]
  [InlineData(new[] { true, false, true }, 1, 3)]
  public void VerifyOrder_TogetherLateOrMissing_ThrowsMismatch(bool[] rows, int visible, int pageRows)
  {
    Assert.Throws<BenchmarkMismatchException>(() => BundleBenchmark.VerifyOrder(rows, visible, pageRows));
  }

  [Fact]
  public void Write_Results_FillsTheGateFromUsersWhoSeeEverything()
  {
    string report = BundleReportWriter.Write(Results(facetsMs: 20, commonMs: 160, plantedMs: 40, bundleBytes: 150));

    Assert.Contains("| Facets request, blank search, p95 | at most 150 ms | 90 | 20 | **passed** |", report, StringComparison.Ordinal);
    Assert.Contains("| 90 (common words) | 160 | **failed** |", report, StringComparison.Ordinal);
    Assert.Contains("(1.50 times) | **passed** |", report, StringComparison.Ordinal);
    Assert.Contains("(1.90 times) | **passed** |", report, StringComparison.Ordinal);
    Assert.Contains("(1,000 sheets), p50 / p95 | reported | – | 70 / 70 |", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Write_IndexMoreThanTwiceTheSize_FailsTheSizeGate()
  {
    string report = BundleReportWriter.Write(Results(20, 30, 40, bundleBytes: 201));

    Assert.Contains("(2.01 times) | **failed** |", report, StringComparison.Ordinal);
  }

  [Fact]
  public void Merge_ExistingReport_KeepsTheTextBelowTheMarker()
  {
    BundleResults results = Results(20, 30, 40, 150);
    string existing = "previous run" + ReportWriter.EndMarker + "\n\n## Summary\n\nBy hand.\n";

    string merged = BundleReportWriter.Merge(existing, results);

    Assert.EndsWith(ReportWriter.EndMarker + "\n\n## Summary\n\nBy hand.\n", merged, StringComparison.Ordinal);
    Assert.DoesNotContain("previous run", merged, StringComparison.Ordinal);
    Assert.EndsWith(ReportWriter.EndMarker + "\n", BundleReportWriter.Merge(null, results), StringComparison.Ordinal);
  }

  private static BundleResults Results(double facetsMs, double commonMs, double plantedMs, long bundleBytes) => new()
  {
    Machine = new MachineInfo("os", 8, "3.10.1", 8, 8000, 4000),
    Shape = TestWorlds.SmallShape,
    Settings = new RunSettings(),
    Bundles = 10,
    LongBundles = 1,
    LargestBundle = 1000,
    TodayIndex = new IndexStatus(20, 100, 1),
    BundleIndex = new IndexStatus(30, bundleBytes, 1),
    TodayMerged = new IndexStatus(20, 100, 1),
    BundleMerged = new IndexStatus(30, 190, 1),
    TodayLoadSeconds = 1,
    BundleLoadSeconds = 2,
    Points =
    [
      Point(BundleQueryKind.Facets, UserProfile.Narrow, 999),
      Point(BundleQueryKind.Facets, UserProfile.Everything, facetsMs),
      Point(BundleQueryKind.TwoWords, UserProfile.Everything, commonMs),
      Point(BundleQueryKind.PlantedPair, UserProfile.Everything, plantedMs),
    ],
    Rewrites = [new EntryRewrite(1, 100, Ms(5), Ms(4), Ms(6)), new EntryRewrite(1000, 1000, Ms(70), Ms(4), Ms(80))],
    ExactChecks = 3,
    TodayChecks = 3,
    FinishedAt = DateTimeOffset.UnixEpoch,
    Duration = TimeSpan.FromMinutes(1),
  };

  private static BundlePoint Point(BundleQueryKind kind, UserProfile profile, double ms) =>
    new(kind, profile, Ms(90), Ms(95), 5, Ms(ms), Ms(0), Ms(ms), Ms(ms), 6);

  private static LatencySummary Ms(double value) => LatencySummary.From([value]);
}