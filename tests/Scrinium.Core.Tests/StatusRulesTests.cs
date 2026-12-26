using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

// WORK-1: the shared status list's rules, and which status a document gets.
public sealed class StatusRulesTests
{
  private static readonly DateTimeOffset At = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

  [Theory]
  [InlineData("new", StatusCategory.New)]
  [InlineData(" In_Progress ", StatusCategory.InProgress)]
  [InlineData("done", StatusCategory.Done)]
  [InlineData("canceled", StatusCategory.Canceled)]
  public void TryParseCategory_KnownName_ReturnsItAndRoundTrips(string name, StatusCategory expected)
  {
    Assert.True(StatusRules.TryParseCategory(name, out StatusCategory category));
    Assert.Equal(expected, category);
    Assert.Equal(name.Trim().ToLowerInvariant(), StatusRules.CategoryName(category));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("closed")]
  [InlineData("1")]
  public void TryParseCategory_Unknown_ReturnsFalse(string? name) => Assert.False(StatusRules.TryParseCategory(name, out _));

  [Theory]
  [InlineData(StatusCategory.New, false)]
  [InlineData(StatusCategory.InProgress, false)]
  [InlineData(StatusCategory.Done, true)]
  [InlineData(StatusCategory.Canceled, true)]
  public void IsClosed_Category_IsDoneOrCanceled(StatusCategory category, bool expected) => Assert.Equal(expected, StatusRules.IsClosed(category));

  [Fact]
  public void AfterTypeChange_StatusOnTheNewTypeEvenArchived_IsKept()
  {
    Status received = NewStatus("Received");
    Status paid = NewStatus("Paid", archived: true);

    Assert.Equal(paid.Id, StatusRules.AfterTypeChange(paid.Id, [received, paid]));
  }

  [Fact]
  public void AfterTypeChange_StatusNotOnTheNewType_IsTheFirstActiveOne()
  {
    Status old = NewStatus("Old", archived: true);
    Status received = NewStatus("Received");

    Assert.Equal(received.Id, StatusRules.AfterTypeChange(NewStatus("Draft").Id, [old, received]));
    Assert.Equal(received.Id, StatusRules.AfterTypeChange(null, [old, received]));
  }

  [Fact]
  public void AfterTypeChange_TypeWithoutActiveStatuses_IsNone()
  {
    Assert.Null(StatusRules.AfterTypeChange(NewStatus("Draft").Id, []));
    Assert.Null(StatusRules.AfterTypeChange(null, [NewStatus("Old", archived: true)]));
  }

  [Fact]
  public void CanPick_ActiveOnTheType_OnlyThen()
  {
    Status received = NewStatus("Received");
    Status old = NewStatus("Old", archived: true);

    Assert.True(StatusRules.CanPick(received.Id, [received, old]));
    Assert.False(StatusRules.CanPick(old.Id, [received, old]));
    Assert.False(StatusRules.CanPick(NewStatus("Other").Id, [received, old]));
  }

  [Theory]
  [InlineData(20, true)]
  [InlineData(21, false)]
  public void SetStatuses_UpToTwentyPerType_ElseThrows(int count, bool allowed)
  {
    DocumentType type = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), "Invoice", null, At, TestPrincipals.Alice);
    List<Identity> ids = Enumerable.Range(0, count).Select(_ => Identity.FromGuid(Guid.NewGuid())).ToList();

    Exception? error = Record.Exception(() => type.SetStatuses(ids));

    Assert.Equal(allowed, error is null);
    Assert.Equal(allowed ? ids : [], type.StatusIds);
  }

  [Fact]
  public void SetStatuses_SameStatusTwice_ThrowsArgumentException()
  {
    DocumentType type = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), "Invoice", null, At, TestPrincipals.Alice);
    Identity id = Identity.FromGuid(Guid.NewGuid());

    Assert.Throws<ArgumentException>(() => type.SetStatuses([id, id]));
  }

  [Fact]
  public void Create_Status_TrimsAndSetsTheKeyAndBadValuesThrow()
  {
    Status status = Status.Create(Identity.FromGuid(Guid.NewGuid()), " In review ", StatusCategory.InProgress, "  ", At, TestPrincipals.Alice);

    Assert.Equal(("In review", "IN REVIEW", (string?)null, StatusCategory.InProgress), (status.Name, status.NameKey, status.Description, status.Category));
    Assert.Throws<ArgumentException>(() => status.Change(new string('a', 81), StatusCategory.New, null));
    Assert.Throws<ArgumentException>(() => status.Change("x", (StatusCategory)9, null));
    Assert.Equal("In review", status.Name);
  }

  private static Status NewStatus(string name, bool archived = false)
  {
    Status status = Status.Create(Identity.FromGuid(Guid.NewGuid()), name, StatusCategory.New, null, At, TestPrincipals.Alice);
    if (archived)
    {
      status.Archive(At);
    }

    return status;
  }
}