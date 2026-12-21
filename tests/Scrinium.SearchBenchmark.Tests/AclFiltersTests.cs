using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Tests;

public sealed class AclFiltersTests
{
  private static readonly string[] Tokens = ["user_u", "dept_b"];

  [Fact]
  public void Build_BundleJoin_JoinsTheBundleDocumentsTokens()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.BundleJoin, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal("""{!join from=bundle_id to=bundle_id}allowed_access_tokens:("user_u" OR "dept_b")""", filter!.Filter);
    Assert.Empty(filter.Parameters);
  }

  [Fact]
  public void Build_ContainerIds_ListsGrantingContainersAndExcludesOverriddenSheets()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.ContainerIds, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal(
      """(bench_container_id:("cont_0001") AND -bench_override:true) OR bench_override_tokens:("user_u" OR "dept_b")""",
      filter!.Filter);
  }

  [Fact]
  public void Build_ContainerIdsWithoutGrantingContainers_MatchesOverridesOnly()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.ContainerIds, TestWorlds.HandBuilt(), ["user_u"]);

    Assert.Equal("""bench_override_tokens:("user_u")""", filter!.Filter);
  }

  [Fact]
  public void Build_SheetTokens_MatchesTheCopiedTokens()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.SheetTokens, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal("""bench_sheet_tokens:("user_u" OR "dept_b")""", filter!.Filter);
  }

  [Fact]
  public void Build_ContainerJoin_JoinsContainerDocumentsThroughAParameter()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.ContainerJoin, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal(
      """({!join from=bench_container_id to=bench_container_id v=$aclc} AND -bench_override:true) OR bench_override_tokens:("user_u" OR "dept_b")""",
      filter!.Filter);
    KeyValuePair<string, string> parameter = Assert.Single(filter.Parameters);
    Assert.Equal("aclc", parameter.Key);
    Assert.Equal("""bench_container_tokens:("user_u" OR "dept_b")""", parameter.Value);
  }

  [Fact]
  public void Build_SheetTokensCached_CachesGroupTokensButNotTheUserToken()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.SheetTokensCached, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal("""{!cache=false}bench_sheet_tokens:"user_u" OR filter(bench_sheet_tokens:"dept_b")""", filter!.Filter);
  }

  [Fact]
  public void Build_ContainerIdsCached_CachesEachContainerAndOverrideGroupToken()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.ContainerIdsCached, TestWorlds.HandBuilt(), Tokens);

    Assert.Equal(
      """{!cache=false}((filter(bench_container_id:"cont_0001")) AND -filter(bench_override:true)) OR bench_override_tokens:"user_u" OR filter(bench_override_tokens:"dept_b")""",
      filter!.Filter);
  }

  [Fact]
  public void Build_ContainerIdsCachedWithoutGrantingContainers_MatchesOverridesOnly()
  {
    AclFilter? filter = AclFilters.Build(AclVariant.ContainerIdsCached, TestWorlds.HandBuilt(), ["user_u"]);

    Assert.Equal("""{!cache=false}bench_override_tokens:"user_u" """.TrimEnd(), filter!.Filter);
  }

  [Theory]
  [MemberData(nameof(Variants))]
  public void Build_TokenWithQuoteAndBackslash_IsQuoted(AclVariant variant)
  {
    AclFilter? filter = AclFilters.Build(variant, TestWorlds.HandBuilt(), ["dept_x\"y\\z"]);

    Assert.Contains("""\"y\\z""", filter!.Filter + string.Concat(filter.Parameters.Select(p => p.Value)), StringComparison.Ordinal);
  }

  [Theory]
  [MemberData(nameof(Variants))]
  public void Build_NoUsableTokens_ReturnsNull(AclVariant variant)
  {
    Assert.Null(AclFilters.Build(variant, TestWorlds.HandBuilt(), [" ", ""]));
  }

  public static TheoryData<AclVariant> Variants() => new(AclVariants.All);
}