using Scrinium.Core.Security;

namespace Scrinium.Core.Tests;

public sealed class AccessEntryTests
{
  [Fact]
  public void ForTokens_TokensWithBlanksAndDuplicates_GivesOneEntryPerUsableToken()
  {
    IReadOnlyList<AccessEntry> entries = AccessEntry.ForTokens([TestPrincipals.AliceToken, " ", TestPrincipals.StaffToken, TestPrincipals.AliceToken], AccessLevel.Write, AclSource.Person);

    Assert.Equal([new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Write, AclSource.Person), new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.Person)], entries);
  }

  [Fact]
  public void ForTokens_Null_Throws()
  {
    Assert.Throws<ArgumentNullException>(() => AccessEntry.ForTokens(null!, AccessLevel.Read, AclSource.Person)); // The null is the case under test.
  }
}