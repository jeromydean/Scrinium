using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class QueryTests
{
  [Fact]
  public void SelectUrl_HasTheProductionShape()
  {
    AclFilter filter = new("bench_sheet_tokens:(\"dept_b\")", []);

    string url = Uri.UnescapeDataString(BenchRequests.SelectUrl(QueryKind.CommonWord, "word", filter));

    Assert.Contains("fq=doc_type:sheet", url, StringComparison.Ordinal);
    Assert.Contains("fq=bench_sheet_tokens:(\"dept_b\")", url, StringComparison.Ordinal);
    Assert.Contains("fq={!collapse tag=bundle field=bundle_id sort='score desc,position asc'}", url, StringComparison.Ordinal);
    Assert.Contains("rows=50", url, StringComparison.Ordinal);
    Assert.Contains("q=word&", url, StringComparison.Ordinal);
    Assert.Contains("&defType=edismax&qf=page_text file_name", url, StringComparison.Ordinal);
    Assert.DoesNotContain("hl=", url, StringComparison.Ordinal);
    Assert.DoesNotContain("json.facet", url, StringComparison.Ordinal);
  }

  [Fact]
  public void SelectUrl_FacetKind_AddsTheFacetExcludingTheCollapse()
  {
    string url = Uri.UnescapeDataString(BenchRequests.SelectUrl(QueryKind.Facet, "", new AclFilter("x:1", [new("aclc", "y:2")])));

    Assert.Contains("q=*:*", url, StringComparison.Ordinal);
    Assert.Contains("aclc=y:2", url, StringComparison.Ordinal);
    Assert.Contains("json.facet={\"ext\":{\"type\":\"terms\",\"field\":\"file_ext\",\"domain\":{\"excludeTags\":\"bundle\"},\"facet\":{\"bundles\":\"unique(bundle_id)\"}}}", url, StringComparison.Ordinal);
  }

  [Fact]
  public void QueryWords_PickCommonRareAndSecondWordsByExpectedShare()
  {
    BenchWorld world = WorldGenerator.Generate(new DataShape { Sheets = 100, Users = 10, Containers = 2 });
    QueryWords words = QueryWords.For(world);

    Assert.Equal(QueryWords.Rotation, words.CommonRanks.Count);
    Assert.All(words.CommonRanks, r => Assert.True(r < world.Vocabulary.Words.Count / 100));
    Assert.True(words.MeanSheetShare(words.CommonRanks) > words.MeanSheetShare(words.SecondRanks));
    Assert.True(words.MeanSheetShare(words.SecondRanks) > words.MeanSheetShare(words.RareRanks));
    Assert.Equal(string.Empty, words.QueryFor(QueryKind.All, 3));
    Assert.Equal(2, words.QueryFor(QueryKind.TwoWords, 3).Split(' ').Length);
    Assert.NotEqual(words.QueryFor(QueryKind.RareWord, 0), words.QueryFor(QueryKind.RareWord, 1));
    Assert.Equal(words.QueryFor(QueryKind.RareWord, 0), words.QueryFor(QueryKind.RareWord, QueryWords.Rotation));
  }

  [Theory]
  [InlineData(0, 1000, null)]
  [InlineData(1, 1000, UserProfile.Narrow)]
  [InlineData(5, 1000, UserProfile.Narrow)]
  [InlineData(6, 1000, null)]
  [InlineData(25, 1000, UserProfile.Medium)]
  [InlineData(100, 1000, UserProfile.Medium)]
  [InlineData(200, 1000, null)]
  [InlineData(300, 1000, UserProfile.Broad)]
  [InlineData(700, 1000, UserProfile.Broad)]
  [InlineData(999, 1000, null)]
  [InlineData(1000, 1000, UserProfile.Everything)]
  [InlineData(5, 0, null)]
  public void Classify_Share_GivesTheProfile(int visible, int total, UserProfile? expected)
  {
    Assert.Equal(expected, UserProfiles.Classify(visible, total));
  }

  [Fact]
  public void Select_DefaultShapeAtSmallScale_FillsEveryProfileWithinItsBand()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    IReadOnlyDictionary<UserProfile, IReadOnlyList<BenchUser>> pools = UserProfiles.Select(world);

    Assert.All(UserProfiles.All, p => Assert.NotEmpty(pools[p]));
    Assert.All(pools[UserProfile.Narrow], u => Assert.InRange(world.VisibleShare(u.Tokens), 0.000001, 0.005));
    Assert.All(pools[UserProfile.Medium], u => Assert.InRange(world.VisibleShare(u.Tokens), 0.025, 0.10));
    Assert.All(pools[UserProfile.Broad], u => Assert.InRange(world.VisibleShare(u.Tokens), 0.30, 0.70));
    Assert.All(pools[UserProfile.Everything], u => Assert.Equal(1.0, world.VisibleShare(u.Tokens)));
  }

  [Fact]
  public void WithUserToken_KeepsTheGroupsAndReplacesTheUserToken()
  {
    BenchUser user = new(0, ["user_a", "dept_x", "role_y"]);

    BenchUser other = user.WithUserToken("user_b");

    Assert.Equal(["user_b", "dept_x", "role_y"], other.Tokens);
  }
}