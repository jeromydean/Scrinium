using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class BundleTests
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
  private const string Creator = "alice";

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

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData(null)]
  public void Create_BlankCreator_ThrowsArgumentException(string? createdBy)
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentException>(() => Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, createdBy!));
  }

  [Fact]
  public void Create_CreatorAtMaxLength_IsAccepted()
  {
    string createdBy = new('a', Bundle.MaxCreatedByLength);

    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, createdBy);

    Assert.Equal(createdBy, bundle.CreatedBy);
  }

  [Fact]
  public void Create_CreatorOverMaxLength_ThrowsArgumentException()
  {
    string createdBy = new('a', Bundle.MaxCreatedByLength + 1);

    Assert.Throws<ArgumentException>(() => Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, createdBy));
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

    bundle.SetAllowedAccessTokens(["user:alice", "group:staff"]);

    Assert.Equal(["user:alice", "group:staff"], bundle.AllowedAccessTokens);
  }

  [Fact]
  public void SetAllowedAccessTokens_Null_ThrowsArgumentNullException()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, CreatedAt, Creator);

    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => bundle.SetAllowedAccessTokens(null!));
  }
}