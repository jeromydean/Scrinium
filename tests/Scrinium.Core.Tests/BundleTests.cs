using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class BundleTests
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
  private static readonly Identity Creator = TestPrincipals.Alice;

  [Fact]
  public void Create_ValidInputs_SetsFieldsAndUpdatedAtToCreatedAt()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    Bundle bundle = Bundle.Create(id, 10423, CreatedAt, Creator);

    Assert.Equal(id, bundle.Id);
    Assert.Equal(10423, bundle.DocumentNumber);
    Assert.Equal(CreatedAt, bundle.CreatedAt);
    Assert.Equal(CreatedAt, bundle.UpdatedAt);
    Assert.Equal(Creator, bundle.CreatedBy);
    Assert.Empty(bundle.AllowedAccessTokens);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void Create_DocumentNumberBelowOne_ThrowsArgumentOutOfRangeException(long documentNumber)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, CreatedAt, Creator));
  }

  [Fact]
  public void Create_NullId_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => Bundle.Create(null!, 1, CreatedAt, Creator));
  }

  [Fact]
  public void Create_NullCreator_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    ArgumentNullException ex = Assert.Throws<ArgumentNullException>(() => Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, null!));

    Assert.Equal("createdBy", ex.ParamName);
  }

  [Fact]
  public void Touch_LaterTime_SetsUpdatedAtOnly()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, Creator);
    DateTimeOffset later = CreatedAt.AddHours(2);

    bundle.Touch(later);

    Assert.Equal(later, bundle.UpdatedAt);
    Assert.Equal(CreatedAt, bundle.CreatedAt);
  }

  [Fact]
  public void SetAllowedAccessTokens_Tokens_AreKept()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, Creator);

    bundle.SetAccess(AccessEntry.ForTokens(["user:alice", "group:staff"], AccessLevel.Manage, AclSource.Person));

    Assert.Equal(["user:alice", "group:staff"], bundle.AllowedAccessTokens);
  }

  [Fact]
  public void SetAccess_SeveralRowsForOneToken_ListsTheTokenOnce()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, Creator);
    Identity grant = Identity.FromGuid(Guid.NewGuid());
    Identity tag = Identity.FromGuid(Guid.NewGuid());

    bundle.SetAccess([
      new AccessEntry("group:staff", AccessLevel.Read, AclSource.Person),
      new AccessEntry("user:alice", AccessLevel.Manage, AclSource.UploadDefault),
      new AccessEntry("group:staff", AccessLevel.Write, AclSource.TagGrant, grant, tag),
    ]);

    Assert.Equal(["group:staff", "user:alice"], bundle.AllowedAccessTokens);
    Assert.Equal(3, bundle.AccessEntries.Count);
  }

  [Fact]
  public void SetAllowedAccessTokens_Null_ThrowsArgumentNullException()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, Creator);

    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => bundle.SetAccess(AccessEntry.ForTokens(null!, AccessLevel.Manage, AclSource.Person)));
  }
}