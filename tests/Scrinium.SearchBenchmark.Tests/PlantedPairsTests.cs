using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class PlantedPairsTests
{
  private static readonly DataShape Shape = TestWorlds.SmallShape with { PlantedShare = 0.5, LongBundleShare = 0.01 };

  [Fact]
  public void For_NoShare_PlantsNothing()
  {
    Assert.All(TestWorlds.SmallGenerated.Bundles, b => Assert.Null(PlantedPairs.For(TestWorlds.SmallShape, b)));
  }

  [Fact]
  public void For_ManyBundles_UsesEveryPlacementOnPagesThatExist()
  {
    BenchWorld world = WorldGenerator.Generate(Shape);

    List<(BenchBundle Bundle, PlantedPair Planted)> planted = [];
    foreach (BenchBundle bundle in world.Bundles)
    {
      if (PlantedPairs.For(Shape, bundle) is PlantedPair pair)
      {
        planted.Add((bundle, pair));
      }
    }

    Assert.InRange((double)planted.Count / world.Bundles.Count, 0.45, 0.55);
    Assert.Equal(Enum.GetValues<PlantedPlacement>(), planted.Select(p => p.Planted.Placement).Distinct().Order());
    Assert.All(planted, p => Assert.InRange(p.Planted.FirstPage, 0, p.Bundle.SheetCount - 1));
    Assert.All(planted, p => Assert.InRange(p.Planted.SecondPage ?? 0, 0, p.Bundle.SheetCount - 1));
    Assert.All(planted.Where(p => p.Planted.Placement is PlantedPlacement.AcrossPageBreak), p => Assert.Equal(p.Planted.FirstPage + 1, p.Planted.SecondPage));
  }

  [Theory]
  [InlineData(PlantedPlacement.SamePage, 0, 0, "t zzbbbb xxbbbb", "t")]
  [InlineData(PlantedPlacement.AcrossPageBreak, 0, 1, "t zzbbbb", "xxbbbb t")]
  [InlineData(PlantedPlacement.FarApart, 0, 1, "zzbbbb t", "t xxbbbb")]
  [InlineData(PlantedPlacement.FirstWordOnly, 0, null, "zzbbbb t", "t")]
  public void AddTo_Placement_PutsTheWordsWhereItSays(PlantedPlacement placement, int first, int? second, string page0, string page1)
  {
    PlantedPair planted = new(0, placement, first, second);

    Assert.Equal(page0, PlantedPairs.AddTo("t", planted, 0));
    Assert.Equal(page1, PlantedPairs.AddTo("t", planted, 1));
  }

  [Fact]
  public void Generate_LongBundles_AddsTheLargestSizeAndKeepsTheOtherBundles()
  {
    BenchWorld plain = TestWorlds.SmallGenerated;
    BenchWorld world = WorldGenerator.Generate(TestWorlds.SmallShape with { LongBundleShare = 0.01 });

    Assert.Equal(TestWorlds.SmallShape.MaxBundleSize, world.Bundles.Max(b => b.SheetCount));
    Assert.Equal(TestWorlds.SmallShape.Sheets, world.TotalSheets);
    Assert.All(world.Bundles.Where(b => b.SheetCount < DataShape.LongBundleMinimum).SkipLast(1), b => Assert.Equal(plain.Bundles[b.Index].SheetCount, b.SheetCount));
  }

  [Fact]
  public void Match_PlantedPair_TellsWholeBundlesFromSinglePages()
  {
    BenchWorld world = WorldGenerator.Generate(Shape);
    QueryWords words = QueryWords.For(world);
    BundleQuery pair = BundleQuery.For(BundleQueryKind.PlantedPair, 0, words);
    BundleQuery phrase = BundleQuery.For(BundleQueryKind.PlantedPhrase, 0, words);
    BundleQuery excluded = BundleQuery.For(BundleQueryKind.PlantedExcluded, 0, words);
    WordPages pages = WordPages.Read(world, new BenchDocuments(world), pair.Required);

    ExpectedMatches pairMatches = pages.Match(pair);
    ExpectedMatches phraseMatches = pages.Match(phrase);
    ExpectedMatches excludedMatches = pages.Match(excluded);

    Assert.Equal(With(PlantedPlacement.SamePage, PlantedPlacement.AcrossPageBreak, PlantedPlacement.FarApart), pairMatches.Bundles);
    Assert.Equal(With(PlantedPlacement.SamePage), pairMatches.PageBundles);
    Assert.Equal(With(PlantedPlacement.SamePage), phraseMatches.Bundles);
    Assert.Equal(With(PlantedPlacement.FirstWordOnly), excludedMatches.Bundles);

    // Today a page without the excluded word is enough.
    Assert.Equal(With(PlantedPlacement.FirstWordOnly, PlantedPlacement.AcrossPageBreak, PlantedPlacement.FarApart), excludedMatches.PageBundles);
    Assert.All(With(PlantedPlacement.SamePage), b => Assert.Equal(1, pairMatches.MatchingPages[b]));
    Assert.All(With(PlantedPlacement.FarApart), b => Assert.Equal(2, pairMatches.MatchingPages[b]));

    List<int> With(params PlantedPlacement[] placements) => world.Bundles
      .Where(b => PlantedPairs.For(Shape, b) is PlantedPair p && p.Pair == 0 && placements.Contains(p.Placement))
      .Select(b => b.Index)
      .ToList();
  }

  [Fact]
  public void Match_BlankOrUnreadWord_ThrowsArgumentException()
  {
    WordPages pages = WordPages.Read(TestWorlds.HandBuilt(), new BenchDocuments(TestWorlds.HandBuilt()), []);

    Assert.Throws<ArgumentException>(() => pages.Match(BundleQuery.Blank));
    Assert.Throws<ArgumentException>(() => pages.Match(new BundleQuery(["word"], [], false)));
  }
}