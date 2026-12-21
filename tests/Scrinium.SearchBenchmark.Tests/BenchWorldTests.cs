using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class BenchWorldTests
{
  [Fact]
  public void VisibleBundleCount_ContainerGrant_CountsItsBundlesWithoutOverrides()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    Assert.Equal(1, world.VisibleBundleCount(["user_u", "dept_a"]));
  }

  [Fact]
  public void VisibleBundleCount_OverrideReplacesTheContainersAcl()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    // dept_b sees bundle 2 (container c1) and bundle 1 (its override), though bundle 1 is in c0.
    Assert.Equal(2, world.VisibleBundleCount(["dept_b"]));
    Assert.False(world.CanSee(world.Bundles[1], ["dept_a"]));
    Assert.True(world.CanSee(world.Bundles[1], ["dept_b"]));
  }

  [Fact]
  public void VisibleBundleCount_NoTokens_IsZero()
  {
    Assert.Equal(0, TestWorlds.HandBuilt().VisibleBundleCount([]));
  }

  [Fact]
  public void VisibleBundles_AgreesWithTheCountForGeneratedUsers()
  {
    BenchWorld world = TestWorlds.SmallGenerated;

    foreach (BenchUser user in world.Users.Take(50))
    {
      Assert.Equal(world.VisibleBundles(user.Tokens).Count, world.VisibleBundleCount(user.Tokens));
    }
  }

  [Fact]
  public void GrantingContainers_ReturnsOnlyContainersWithAMatchingToken()
  {
    BenchWorld world = TestWorlds.HandBuilt();

    Assert.Equal(["cont_0001"], world.GrantingContainers(["dept_b", "user_x"]).Select(c => c.Id));
  }

  [Fact]
  public void Constructor_BundleInAMissingContainer_Throws()
  {
    BenchBundle stray = new(0, Guid.NewGuid(), 5, 1, 0, null);

    Assert.Throws<ArgumentException>(() => new BenchWorld(new DataShape(), new Vocabulary(100, 1), [new(0, "c", ["t"])], [stray], []));
  }
}