using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BenchPropertiesTests
{
  [Fact]
  public void Properties_SameSeedTwice_TheSameForEveryBundle()
  {
    BenchProperties first = new(TestWorlds.SmallShape);
    BenchProperties second = new(TestWorlds.SmallShape);

    foreach (BenchBundle bundle in TestWorlds.SmallGenerated.Bundles.Take(200))
    {
      Assert.Equal(first.DocumentTypeOf(bundle), second.DocumentTypeOf(bundle));
      Assert.Equal(first.TagsOf(bundle), second.TagsOf(bundle));
      Assert.Equal(first.UploaderOf(bundle), second.UploaderOf(bundle));
      Assert.Equal(first.UploadedAtOf(bundle), second.UploadedAtOf(bundle));
    }
  }

  [Fact]
  public void Properties_AnotherSeed_OtherIds()
  {
    BenchProperties first = new(TestWorlds.SmallShape);
    BenchProperties other = new(TestWorlds.SmallShape with { Seed = 99 });

    Assert.NotEqual(first.TagId(0), other.TagId(0));
    Assert.NotEqual(first.UploaderId(0), other.UploaderId(0));
  }

  [Fact]
  public void Properties_GeneratedWorld_WithinTheShapesLimits()
  {
    BenchProperties properties = new(TestWorlds.SmallShape);
    HashSet<string> types = Enumerable.Range(0, TestWorlds.SmallShape.DocumentTypes).Select(properties.DocumentTypeId).ToHashSet();
    HashSet<string> tags = Enumerable.Range(0, TestWorlds.SmallShape.Tags).Select(properties.TagId).ToHashSet();
    HashSet<string> uploaders = Enumerable.Range(0, TestWorlds.SmallShape.Uploaders).Select(properties.UploaderId).ToHashSet();
    DateTimeOffset earliest = BenchProperties.UploadsEndAt.AddYears(-BenchProperties.UploadYears);
    IReadOnlyList<BenchBundle> bundles = TestWorlds.SmallGenerated.Bundles;

    foreach (BenchBundle bundle in bundles)
    {
      string? type = properties.DocumentTypeOf(bundle);
      Assert.True(type is null || types.Contains(type));
      string[] bundleTags = properties.TagsOf(bundle);
      Assert.InRange(bundleTags.Length, 0, BenchProperties.MaxTagsPerBundle);
      Assert.Equal(bundleTags.Length, bundleTags.Distinct().Count());
      Assert.All(bundleTags, t => Assert.Contains(t, tags));
      Assert.Contains(properties.UploaderOf(bundle), uploaders);
      Assert.InRange(properties.UploadedAtOf(bundle), earliest, BenchProperties.UploadsEndAt);
    }

    double untyped = bundles.Count(b => properties.DocumentTypeOf(b) is null) / (double)bundles.Count;
    Assert.InRange(untyped, 0.07, 0.13);
  }

  [Fact]
  public void Properties_Zipf_TheFirstTypeIsTheMostCommonAndRecentUploadsAreMoreCommon()
  {
    BenchProperties properties = new(TestWorlds.SmallShape);
    IReadOnlyList<BenchBundle> bundles = TestWorlds.SmallGenerated.Bundles;

    List<IGrouping<string?, BenchBundle>> byType = bundles.GroupBy(properties.DocumentTypeOf).Where(g => g.Key is not null).OrderByDescending(g => g.Count()).ToList();
    int lastYear = bundles.Count(b => properties.UploadedAtOf(b) > BenchProperties.UploadsEndAt.AddYears(-1));
    int firstYear = bundles.Count(b => properties.UploadedAtOf(b) <= BenchProperties.UploadsEndAt.AddYears(-2));

    Assert.Equal(properties.DocumentTypeId(0), byType[0].Key);
    Assert.True(lastYear > 2 * firstYear, $"last year {lastYear}, first year {firstYear}");
  }

  [Fact]
  public void SheetsOf_Bundle_EverySheetCarriesTheBundlesProperties()
  {
    BenchWorld world = TestWorlds.SmallGenerated;
    BenchProperties properties = new(world.Shape);
    BenchBundle bundle = world.Bundles.First(b => b.SheetCount > 2 && properties.DocumentTypeOf(b) is not null && properties.TagsOf(b).Length > 0);

    List<Dictionary<string, object>> sheets = new BenchDocuments(world).SheetsOf(bundle).ToList();

    Assert.All(sheets, sheet =>
    {
      Assert.Equal(properties.DocumentTypeOf(bundle), sheet[OpenSearchFields.DocumentTypeField]);
      Assert.Equal(properties.TagsOf(bundle), (string[])sheet[OpenSearchFields.TagsField]);
      Assert.Equal(properties.UploaderOf(bundle), sheet[OpenSearchFields.UploadedByField]);
      Assert.Equal(OpenSearchSheetDocument.FormatDate(properties.UploadedAtOf(bundle)), sheet[OpenSearchFields.UploadedAtField]);
    });
  }

  [Fact]
  public void SheetsOf_Bundle_OnlyTheFirstSheetIsTheAnchor()
  {
    BenchWorld world = TestWorlds.SmallGenerated;
    BenchBundle bundle = world.Bundles.First(b => b.SheetCount > 2);

    List<Dictionary<string, object>> sheets = new BenchDocuments(world).SheetsOf(bundle).ToList();

    Assert.Equal(true, sheets[0][BenchFields.BundleAnchor]);
    Assert.All(sheets.Skip(1), sheet => Assert.False(sheet.ContainsKey(BenchFields.BundleAnchor)));
  }

  [Fact]
  public void SheetsOf_UntypedBundleWithoutTags_LeavesTheFieldsOut()
  {
    BenchWorld world = TestWorlds.SmallGenerated;
    BenchProperties properties = new(world.Shape);
    BenchBundle bundle = world.Bundles.First(b => properties.DocumentTypeOf(b) is null && properties.TagsOf(b).Length == 0);

    Dictionary<string, object> sheet = new BenchDocuments(world).SheetsOf(bundle).First();

    Assert.False(sheet.ContainsKey(OpenSearchFields.DocumentTypeField));
    Assert.False(sheet.ContainsKey(OpenSearchFields.TagsField));
  }
}