using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class DependencyChecksJsonTests
{
  [Fact]
  public void Read_WhatWriteWrote_GivesTheSameChecks()
  {
    CheckedDependency check = new("OpenSearch", CheckStatus.Degraded, TimeSpan.FromMilliseconds(1500), "Cluster is yellow.", new Dictionary<string, long> { ["nodes"] = 1 });

    IReadOnlyList<CheckedDependency> read = DependencyChecksJson.Read(DependencyChecksJson.Write([check]));

    CheckedDependency only = Assert.Single(read);
    Assert.Equal(("OpenSearch", CheckStatus.Degraded, TimeSpan.FromMilliseconds(1500), "Cluster is yellow.", 1L), (only.Name, only.Status, only.Duration, only.Description, only.Data["nodes"]));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not json")]
  [InlineData("{}")]
  public void Read_BlankOrBrokenJson_GivesNoChecks(string? json)
  {
    Assert.Empty(DependencyChecksJson.Read(json));
  }
}