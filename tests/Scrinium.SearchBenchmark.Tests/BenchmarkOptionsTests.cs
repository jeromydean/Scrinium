using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BenchmarkOptionsTests
{
  [Fact]
  public void Parse_PhaseOnly_UsesTheDefaults()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run"], "report.md");

    Assert.Equal(BenchmarkPhase.Run, options.Phase);
    Assert.Equal(BenchmarkOptions.DefaultSolrUrl, options.SolrUrl);
    Assert.Equal("scrinium-bench", options.Core);
    Assert.Equal("report.md", options.ReportPath);
    Assert.Equal(10_000_000, options.Shape.Sheets);
    Assert.Equal(7, options.Shape.Seed);
    Assert.Equal(AclVariants.All, options.Settings.Variants);
    Assert.Equal(BenchEngineKind.Solr, options.Engine);
    Assert.Null(options.Title);
  }

  [Fact]
  public void Parse_OpenSearchWithoutVariants_RunsVariantCAtTheGivenNode()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run", "--engine", "OpenSearch", "--opensearch-url", "http://h:9/", "--title", "T"], "r.md");

    Assert.Equal(BenchEngineKind.OpenSearch, options.Engine);
    Assert.Equal([AclVariant.SheetTokens], options.Settings.Variants);
    Assert.Equal("http://h:9/", options.OpenSearchUrl.ToString());
    Assert.Equal("T", options.Title);
  }

  [Fact]
  public void Parse_OpenSearchWithVariantC_Accepts()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(["--phase", "run", "--engine", "opensearch", "--variants", "c"], "r.md");

    Assert.Equal([AclVariant.SheetTokens], options.Settings.Variants);
  }

  [Fact]
  public void Parse_Values_SetShapeAndSettings()
  {
    BenchmarkOptions options = BenchmarkOptions.Parse(
      ["--phase", "ALL", "--sheets", "5000", "--seed", "3", "--override-share", "0.1", "--requests", "5", "--variants", "ca", "--solr-url", "http://h:1/solr"],
      "r.md");

    Assert.Equal(BenchmarkPhase.All, options.Phase);
    Assert.Equal(5000, options.Shape.Sheets);
    Assert.Equal(3, options.Shape.Seed);
    Assert.Equal(0.1, options.Shape.OverrideShare);
    Assert.Equal(5, options.Settings.Requests);
    Assert.Equal([AclVariant.SheetTokens, AclVariant.BundleJoin], options.Settings.Variants);
    Assert.Equal("http://h:1/solr/", options.SolrUrl.ToString());
  }

  [Theory]
  [InlineData("--phase", "bogus")]
  [InlineData("--sheets", "10")]
  [InlineData("--phase", "run", "--sheets", "lots")]
  [InlineData("--phase", "run", "--sheets", "0")]
  [InlineData("--phase", "run", "--variants", "AZ")]
  [InlineData("--phase", "run", "--requests", "0")]
  [InlineData("--phase", "run", "--solr-url", "ftp://x")]
  [InlineData("--phase", "run", "--opensearch-url", "nope")]
  [InlineData("--phase", "run", "--engine", "lucene")]
  [InlineData("--phase", "run", "--engine", "opensearch", "--variants", "AC")]
  [InlineData("--phase", "run", "--what", "1")]
  [InlineData("--phase")]
  [InlineData("run")]
  public void Parse_BadArguments_Throw(params string[] args)
  {
    Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(args, "r.md"));
  }
}