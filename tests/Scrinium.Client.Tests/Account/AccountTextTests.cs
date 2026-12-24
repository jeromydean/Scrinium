using Scrinium.Client.Account;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests.Account;

public sealed class AccountTextTests
{
  private static readonly TimeZoneInfo PlusOne = TimeZoneInfo.CreateCustomTimeZone("test+1", TimeSpan.FromHours(1), "test+1", "test+1");

  [Theory]
  [InlineData("2026-12-24T14:32:00Z", "2026-12-24T15:00:00Z", "Access last checked today at 15:32")]
  [InlineData("2026-12-23T23:30:00Z", "2026-12-24T08:00:00Z", "Access last checked today at 00:30")]
  [InlineData("2026-12-23T14:32:00Z", "2026-12-24T08:00:00Z", "Access last checked on 23 Dec 2026 at 15:32")]
  public void Checked_TodayOrEarlier_UsesTheLocalDay(string checkedAt, string now, string expected)
  {
    Assert.Equal(expected, AccountText.Checked(At(checkedAt), At(now), PlusOne));
  }

  [Fact]
  public void Through_NoneOrSeveral_NamesTheGroups()
  {
    Assert.Equal(string.Empty, AccountText.Through([]));
    Assert.Equal("through a, b", AccountText.Through(["a", "b"]));
  }

  [Fact]
  public void Details_Contributor_HasTheRawFactsForAnAdministrator()
  {
    string[] lines = AccountText.Details(TestProfiles.Jane()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    Assert.Equal(
      [
        "Scrinium account",
        "Name: Jane Doe",
        "Email: jane@example.com",
        "Signed in through: keycloak",
        "Principal id: a11ce000-0000-4000-8000-000000000033",
        "Groups: engineering, scrinium-users",
        "Roles: Contributor (through scrinium-users)",
        "Permissions: documents.upload",
        "Access last checked: 2026-12-24 14:32:05 UTC",
      ],
      lines);
  }

  [Fact]
  public void Details_NothingKnown_SaysNone()
  {
    string text = AccountText.Details(TestProfiles.With("loner") with { Roles = [new UserRole("contributor", "Contributor", [])] });

    Assert.Contains("Email: none", text, StringComparison.Ordinal);
    Assert.Contains("Groups: none", text, StringComparison.Ordinal);
    Assert.Contains("Roles: Contributor" + Environment.NewLine, text, StringComparison.Ordinal);
    Assert.Contains("Permissions: none", text, StringComparison.Ordinal);
  }

  private static DateTimeOffset At(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}