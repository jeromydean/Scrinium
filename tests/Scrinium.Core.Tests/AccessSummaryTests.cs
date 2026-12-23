using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public sealed class AccessSummaryTests
{
  [Fact]
  public void From_TokensOfEachKind_CountsThemByPrefix()
  {
    AccessSummary summary = AccessSummary.From(["role_clerk", "dept_finance", "user_alice", "role_audit", "group_x"]);

    Assert.Equal(new AccessSummary(Roles: 2, Departments: 1, People: 1, Other: 1), summary);
  }

  [Fact]
  public void From_DuplicateAndBlankTokens_CountsEachTokenOnce()
  {
    AccessSummary summary = AccessSummary.From(["role_clerk", "role_clerk", " ", ""]);

    Assert.Equal(new AccessSummary(1, 0, 0, 0), summary);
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