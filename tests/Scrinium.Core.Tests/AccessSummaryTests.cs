using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public sealed class AccessSummaryTests
{
  [Fact]
  public void From_TokensOfEachKind_CountsThemByPrefix()
  {
    AccessSummary summary = AccessSummary.From(["r_1", "g_finance", "u_alice", "g_audit", "dept_x"]);

    Assert.Equal(new AccessSummary(People: 1, Groups: 2, Roles: 1, Other: 1), summary);
  }

  [Fact]
  public void From_DuplicateAndBlankTokens_CountsEachTokenOnce()
  {
    AccessSummary summary = AccessSummary.From(["g_clerk", "g_clerk", " ", ""]);

    Assert.Equal(new AccessSummary(0, 1, 0, 0), summary);
  }

  [Fact]
  public void From_NoTokens_CountsZero()
  {
    Assert.Equal(new AccessSummary(0, 0, 0, 0), AccessSummary.From([]));
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => AccessSummary.From(null!));
  }
}