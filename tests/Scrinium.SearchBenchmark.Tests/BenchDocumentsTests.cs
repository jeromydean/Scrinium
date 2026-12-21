using Scrinium.Infrastructure.Search.Solr;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BenchDocumentsTests
{
  [Fact]
  public void SheetsOf_SameBundleTwice_GivesTheSameDocuments()
  {
    BenchWorld world = TestWorlds.SmallGenerated;
    BenchDocuments documents = new(world);
    BenchBundle bundle = world.Bundles.First(b => b.SheetCount > 2);

    List<Dictionary<string, object>> first = documents.SheetsOf(bundle).ToList();
    List<Dictionary<string, object>> second = new BenchDocuments(WorldGenerator.Generate(TestWorlds.SmallShape)).SheetsOf(bundle).ToList();

    Assert.Equal(bundle.SheetCount, first.Count);
    Assert.Equal(first.Select(d => d[SolrQuery.IdField]), second.Select(d => d[SolrQuery.IdField]));
    Assert.Equal(first.Select(d => d[SolrQuery.PageTextField]), second.Select(d => d[SolrQuery.PageTextField]));
  }

  [Fact]
  public void SheetsOf_PlainBundle_CarriesContainerAndEffectiveTokensButNoOverride()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    Dictionary<string, object> sheet = new BenchDocuments(world).SheetsOf(world.Bundles[0]).First();

    Assert.Equal("cont_0000", sheet[BenchFields.ContainerId]);
    Assert.Equal(["dept_a"], (string[])sheet[BenchFields.SheetTokens]);
    Assert.False(sheet.ContainsKey(BenchFields.Override));
    Assert.False(sheet.ContainsKey(BenchFields.OverrideTokens));
    Assert.False(sheet.ContainsKey(SolrQuery.AccessTokensField));
    Assert.Equal("sheet", sheet[SolrQuery.DocTypeField]);
  }

  [Fact]
  public void SheetsOf_OverriddenBundle_CarriesTheOverrideAndItsTokens()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    Dictionary<string, object> sheet = new BenchDocuments(world).SheetsOf(world.Bundles[1]).First();

    Assert.Equal(true, sheet[BenchFields.Override]);
    Assert.Equal(["dept_b"], (string[])sheet[BenchFields.OverrideTokens]);
    Assert.Equal(["dept_b"], (string[])sheet[BenchFields.SheetTokens]);
  }

  [Fact]
  public void BundleDocument_HoldsTheEffectiveTokens()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    Dictionary<string, object> bundle = new BenchDocuments(world).BundleDocument(world.Bundles[1]);

    Assert.Equal(["dept_b"], (string[])bundle[SolrQuery.AccessTokensField]);
    Assert.Equal("bundle", bundle[SolrQuery.DocTypeField]);
    Assert.EndsWith("!bundle", (string)bundle[SolrQuery.IdField], StringComparison.Ordinal);
  }

  [Fact]
  public void ContainerDocument_HoldsTheContainersTokens()
  {
    Dictionary<string, object> container = BenchDocuments.ContainerDocument(new BenchContainer(0, "cont_0000", ["dept_a"]));

    Assert.Equal(BenchFields.ContainerDocType, container[SolrQuery.DocTypeField]);
    Assert.Equal(["dept_a"], (string[])container[BenchFields.ContainerTokens]);
  }

  [Fact]
  public void PageText_UsesVocabularyWordsAroundTheWordsPerPage()
  {
    BenchWorld world = TestWorlds.SmallGenerated;
    BenchDocuments documents = new(world);
    HashSet<string> words = new(world.Vocabulary.Words);

    string[] text = documents.PageText(42).Split(' ');

    Assert.InRange(text.Length, 75, 225);
    Assert.All(text, w => Assert.Contains(w, words));
    Assert.Equal(documents.PageText(42), documents.PageText(42));
    Assert.NotEqual(documents.PageText(42), documents.PageText(43));
  }
}