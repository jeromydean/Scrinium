using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Running;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class SolrPartsTests
{
  private static readonly int[] Sizes = [3, 3, 3, 5, 1];

  [Fact]
  public void Batches_SplitAtTheSheetCountWithoutSplittingBundles()
  {
    BenchBundle[] bundles = [.. Sizes.Select((size, i) => new BenchBundle(i, Guid.NewGuid(), 0, size, 0, null))];

    IReadOnlyList<BundleRange> ranges = IndexLoader.Batches(bundles, 6);

    Assert.Equal([new BundleRange(0, 2, 6), new BundleRange(2, 2, 8), new BundleRange(4, 1, 1)], ranges);
  }

  [Fact]
  public void Batches_NoBundles_IsEmpty()
  {
    Assert.Empty(IndexLoader.Batches([], 10));
  }

  [Fact]
  public void ParseSelect_ReadsQTimeNumFoundAndBundleIds()
  {
    const string body = """{"responseHeader":{"status":0,"QTime":17},"response":{"numFound":42,"start":0,"docs":[{"bundle_id":"b1"},{"bundle_id":"b2"}]}}""";

    SelectResult result = SolrBenchClient.ParseSelect(body, 20.5, readBundleIds: true);

    Assert.Equal(17, result.QTimeMs);
    Assert.Equal(42, result.NumFound);
    Assert.Equal(20.5, result.RoundTripMs);
    Assert.Equal(["b1", "b2"], result.BundleIds);
  }

  [Fact]
  public void ParseSystemInfo_ReadsHeapAndMemory_MissingPartsAsZero()
  {
    const string body = """{"lucene":{"solr-spec-version":"10.1.0"},"jvm":{"processors":16,"memory":{"raw":{"used":100,"max":400}}},"system":{}}""";

    SolrSystemInfo info = SolrBenchClient.ParseSystemInfo(body);

    Assert.Equal(new SolrSystemInfo("10.1.0", 16, 0, 100, 400), info);
  }

  [Fact]
  public void Verify_CountsDiffer_Throws()
  {
    BenchUser user = new(0, ["user_a", "dept_b"]);

    BenchmarkMismatchException ex = Assert.Throws<BenchmarkMismatchException>(() => BenchmarkRunner.Verify(AclVariant.SheetTokens, QueryKind.All, user, 10, 11));

    Assert.Contains("user_a", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Verify_CountsEqual_DoesNotThrow()
  {
    BenchmarkRunner.Verify(AclVariant.SheetTokens, QueryKind.All, new BenchUser(0, ["user_a"]), 10, 10);
  }

  [Theory]
  [InlineData(1000, 1009, 0.01, 0.009)]
  [InlineData(1000, 990, 0.01, -0.01)]
  [InlineData(0, 0, 0.01, 0)]
  public void Verify_CountWithinTolerance_ReturnsTheRelativeError(long expected, long actual, double tolerance, double error)
  {
    double result = BenchmarkRunner.Verify(AclVariant.SheetTokens, QueryKind.All, new BenchUser(0, ["user_a"]), expected, actual, tolerance);

    Assert.Equal(error, result, 6);
  }

  [Theory]
  [InlineData(1000, 1011, 0.01)]
  [InlineData(0, 1, 0.5)]
  public void Verify_CountBeyondTolerance_Throws(long expected, long actual, double tolerance)
  {
    Assert.Throws<BenchmarkMismatchException>(() => BenchmarkRunner.Verify(AclVariant.SheetTokens, QueryKind.All, new BenchUser(0, ["user_a"]), expected, actual, tolerance));
  }

  [Fact]
  public void Verify_NegativeTolerance_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkRunner.Verify(AclVariant.SheetTokens, QueryKind.All, new BenchUser(0, ["user_a"]), 1, 1, -0.1));
  }

  [Fact]
  public void BenchUrls_Build_EscapesValues()
  {
    Assert.Equal("admin/cores?action=RELOAD&core=a%20b", BenchUrls.Build("admin/cores", BenchUrls.Param("action", "RELOAD"), BenchUrls.Param("core", "a b")));
  }
}