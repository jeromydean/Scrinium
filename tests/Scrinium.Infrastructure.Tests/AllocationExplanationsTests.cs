using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class AllocationExplanationsTests
{
  [Theory]
  [InlineData("same_shard", AllocationExplanations.SameNode)]
  [InlineData("disk_threshold", AllocationExplanations.DiskFull)]
  [InlineData("max_retry", AllocationExplanations.TooManyRetries)]
  public void Describe_KnownDecider_UsesScriniumsWords(string decider, string expected)
  {
    string json = """{"node_allocation_decisions":[{"deciders":[{"decider":"DECIDER"}]}]}""".Replace("DECIDER", decider, StringComparison.Ordinal);

    Assert.Equal(expected, AllocationExplanations.Describe(json));
  }

  [Fact]
  public void Describe_NoValidCopy_SaysTheDocumentsCantBeSearched()
  {
    Assert.Equal(AllocationExplanations.NoValidCopy, AllocationExplanations.Describe("""{"primary":true,"can_allocate":"no_valid_shard_copy"}"""));
  }

  [Fact]
  public void Describe_UnknownDecider_KeepsOpenSearchsExplanation()
  {
    Assert.Equal("cannot allocate because of x", AllocationExplanations.Describe("""{"allocate_explanation":"cannot allocate because of x"}"""));
  }

  [Fact]
  public void Describe_Nothing_SaysOpenSearchDidntSay()
  {
    Assert.Equal(AllocationExplanations.Unknown, AllocationExplanations.Describe("{}"));
  }
}