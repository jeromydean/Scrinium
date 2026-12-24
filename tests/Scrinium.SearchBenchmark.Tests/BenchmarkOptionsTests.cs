using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BenchmarkOptionsTests
{
  [Fact]
  public void Parse_PhaseOnly_UsesTheDefaults()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run"], "report.md");

    Assert.Equal(BenchmarkPhase.Run, options.Phase);
    Assert.Equal(BenchmarkOptions.DefaultOpenSearchUrl, options.OpenSearchUrl);
    Assert.Equal("scrinium-bench", options.Index);
    Assert.Equal("report.md", options.ReportPath);
    Assert.Equal(10_000_000, options.Shape.Sheets);
    Assert.Equal(7, options.Shape.Seed);
    Assert.Equal([AclVariant.SheetTokens], options.Settings.Variants);
    Assert.Null(options.Title);
  }

  [Fact]
  public void Parse_NodeIndexAndTitle_AreTaken()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run", "--opensearch-url", "http://h:9/", "--index", "i", "--title", "T"], "r.md");

    Assert.Equal("http://h:9/", options.OpenSearchUrl.ToString());
    Assert.Equal("i", options.Index);
    Assert.Equal("T", options.Title);
  }

  [Fact]
  public void Parse_VariantC_Accepts()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run", "--variants", "c"], "r.md");

    Assert.Equal([AclVariant.SheetTokens], options.Settings.Variants);
  }

  [Fact]
  public void Parse_Values_SetShapeAndSettings()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(
      ["--phase", "ALL", "--sheets", "5000", "--seed", "3", "--override-share", "0.1", "--requests", "5"],
      "r.md");

    Assert.Equal(BenchmarkPhase.All, options.Phase);
    Assert.Equal(5000, options.Shape.Sheets);
    Assert.Equal(3, options.Shape.Seed);
    Assert.Equal(0.1, options.Shape.OverrideShare);
    Assert.Equal(5, options.Settings.Requests);
  }

  [Fact]
  public void Parse_PropertyCounts_SetTheShape()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "generate", "--document-types", "12", "--tags", "5000", "--uploaders", "2000"], "r.md");

    Assert.Equal(12, options.Shape.DocumentTypes);
    Assert.Equal(5000, options.Shape.Tags);
    Assert.Equal(2000, options.Shape.Uploaders);
  }

  [Theory]
  [InlineData("--phase", "run", "--tags", "0")]
  [InlineData("--phase", "run", "--uploaders", "0")]
  [InlineData("--phase", "run", "--document-types", "0")]
  [InlineData("--phase", "bogus")]
  [InlineData("--sheets", "10")]
  [InlineData("--phase", "run", "--sheets", "lots")]
  [InlineData("--phase", "run", "--sheets", "0")]
  [InlineData("--phase", "run", "--variants", "AZ")]
  [InlineData("--phase", "run", "--requests", "0")]
  [InlineData("--phase", "run", "--opensearch-url", "nope")]
  [InlineData("--phase", "run", "--engine", "opensearch")]
  [InlineData("--phase", "run", "--variants", "AC")]
  [InlineData("--phase", "run", "--what", "1")]
  [InlineData("--phase")]
  [InlineData("run")]
  public void Parse_BadArguments_Throw(params string[] args)
  {
    Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(args, "r.md"));
  }
}