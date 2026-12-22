using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class IndexingPartsTests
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

  [Theory]
  [InlineData(0, new[] { RequestShape.Before, RequestShape.MatchingPages, RequestShape.ExactSheetCount, RequestShape.Production })]
  [InlineData(1, new[] { RequestShape.MatchingPages, RequestShape.ExactSheetCount, RequestShape.Production, RequestShape.Before })]
  [InlineData(7, new[] { RequestShape.Production, RequestShape.Before, RequestShape.MatchingPages, RequestShape.ExactSheetCount })]
  public void ShapeOrder_Request_RunsEveryShapeStartingOneFurtherEachTime(int request, RequestShape[] expected)
  {
    Assert.Equal(expected, BenchmarkRunner.ShapeOrder(request));
  }

  [Fact]
  public void ShapeOrder_NegativeRequest_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkRunner.ShapeOrder(-1));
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
    Assert.Equal("_cluster/settings?include_defaults=true&name=a%20b", BenchUrls.Build("_cluster/settings", BenchUrls.Param("include_defaults", "true"), BenchUrls.Param("name", "a b")));
  }
}