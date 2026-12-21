using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class WorldGeneratorTests
{
  [Fact]
  public void Generate_SameSeed_GivesTheSameBundlesTokensAndUsers()
  {
    BenchWorld first = WorldGenerator.Generate(TestWorlds.SmallShape);
    BenchWorld second = WorldGenerator.Generate(TestWorlds.SmallShape);

    Assert.Equal(first.Bundles.Count, second.Bundles.Count);
    for (int i = 0; i < first.Bundles.Count; i++)
    {
      Assert.Equal(first.Bundles[i].Id, second.Bundles[i].Id);
      Assert.Equal(first.Bundles[i].SheetCount, second.Bundles[i].SheetCount);
      Assert.Equal(first.Bundles[i].ContainerIndex, second.Bundles[i].ContainerIndex);
      Assert.Equal(first.Bundles[i].OverrideTokens, second.Bundles[i].OverrideTokens);
    }

    Assert.Equal(first.Containers.Select(c => c.Tokens), second.Containers.Select(c => c.Tokens));
    Assert.Equal(first.Users.Select(u => u.Tokens), second.Users.Select(u => u.Tokens));
  }

  [Fact]
  public void Generate_AnotherSeed_GivesOtherBundles()
  {
    BenchWorld first = WorldGenerator.Generate(TestWorlds.SmallShape);
    BenchWorld other = WorldGenerator.Generate(TestWorlds.SmallShape with { Seed = 8 });

    Assert.NotEqual(first.Bundles[0].Id, other.Bundles[0].Id);
    Assert.NotEqual(first.Bundles.Select(b => b.SheetCount).Take(50), other.Bundles.Select(b => b.SheetCount).Take(50));
  }

  [Fact]
  public void Generate_BundleSizes_StayWithinBoundsAndAverageAboutTheMean()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    Assert.Equal(TestWorlds.SmallShape.Sheets, world.TotalSheets);
    Assert.All(world.Bundles, b => Assert.InRange(b.SheetCount, 1, TestWorlds.SmallShape.MaxBundleSize));
    Assert.InRange(world.Bundles.Average(b => b.SheetCount), 7.0, 13.0);
  }

  [Fact]
  public void Generate_FirstSheets_AreConsecutive()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    long expected = 0;
    foreach (BenchBundle bundle in world.Bundles)
    {
      Assert.Equal(expected, bundle.FirstSheet);
      expected += bundle.SheetCount;
    }
  }

  [Fact]
  public void Generate_Overrides_AreAboutTheShapesShareAndAlwaysGrantAdmin()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    double share = (double)world.OverriddenBundleCount / world.Bundles.Count;
    Assert.InRange(share, 0.03, 0.07);
    Assert.All(world.Bundles.Where(b => b.IsOverridden), b =>
    {
      Assert.Contains(WorldGenerator.AdminToken, b.OverrideTokens!);
      Assert.InRange(b.OverrideTokens!.Count, 2, 4);
    });
    Assert.Contains(world.Bundles, b => b.IsOverridden && b.OverrideTokens!.Any(t => t.StartsWith("user_", StringComparison.Ordinal)));
  }

  [Fact]
  public void Generate_Containers_GrantAdminAndOneToFiveGroupTokens()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    Assert.All(world.Containers, c =>
    {
      Assert.Equal(WorldGenerator.AdminToken, c.Tokens[^1]);
      int groups = c.Tokens.Count(t => t != WorldGenerator.AdminToken && !t.StartsWith("role_r00", StringComparison.Ordinal));
      Assert.InRange(groups, 0, 5);
    });
  }

  [Fact]
  public void Generate_ContainerSizes_AreSkewed()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    int largest = world.BundlesIn(0).Count;
    int median = world.Containers.Select(c => world.BundlesIn(c.Index).Count).Order().ElementAt(world.Containers.Count / 2);
    Assert.True(largest > 5 * median, $"largest {largest}, median {median}");
  }

  [Fact]
  public void Generate_Users_HaveAUserTokenFirstAndOneToThreeDepartments()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    Assert.All(world.Users, u =>
    {
      Assert.StartsWith("user_", u.UserToken, StringComparison.Ordinal);
      Assert.Equal(37, u.UserToken.Length);
      Assert.InRange(u.Tokens.Count(t => t.StartsWith("dept_", StringComparison.Ordinal)), 1, 3);
    });
    Assert.Equal(world.Users.Count, world.Users.Select(u => u.UserToken).Distinct().Count());
  }

  [Fact]
  public void Generate_InvalidShape_Throws()
  {
    Assert.Throws<ArgumentException>(() => WorldGenerator.Generate(new DataShape { Sheets = 0 }));
  }
}