using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.API.Metadata;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Tests;

// POC-5 slice 2: search hits name their type and tags from a short-lived copy of the lists.
public sealed class ListNameCacheTests
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly FakeTimeProvider _time = new(Start);
  private readonly Mock<ITagRepository> _tags = new();
  private readonly Mock<IDocumentTypeRepository> _types = new();
  private readonly Mock<IStatusRepository> _statuses = new();
  private readonly Tag _finance = Tag.Create(Identity.FromGuid(Guid.NewGuid()), "Finance", TagColor.Teal, null, Start, Identity.FromGuid(Guid.NewGuid()));
  private readonly Tag _archive = Tag.Create(Identity.FromGuid(Guid.NewGuid()), "archive", TagColor.Red, null, Start, Identity.FromGuid(Guid.NewGuid()));
  private readonly DocumentType _contract = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), "Contract", null, Start, Identity.FromGuid(Guid.NewGuid()));

  public ListNameCacheTests()
  {
    _tags.Setup(t => t.ListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([_finance, _archive]);
    _types.Setup(t => t.ListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([_contract]);
    _statuses.Setup(s => s.ListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
  }

  [Fact]
  public async Task GetAsync_WithinMaxAge_ReadsTheListsOnce()
  {
    ListNameCache cache = new(_time);

    ListNames first = await cache.GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);
    _time.Advance(ListNameCache.MaxAge - TimeSpan.FromSeconds(1));
    ListNames second = await cache.GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);

    Assert.Same(first, second);
    Assert.Equal("Contract", first.DocumentTypes[_contract.Id].Name);
    _tags.Verify(t => t.ListAsync(true, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task GetAsync_AfterMaxAgeOrInvalidate_ReadsAgain()
  {
    ListNameCache cache = new(_time);
    await cache.GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);

    _time.Advance(ListNameCache.MaxAge);
    await cache.GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);
    cache.Invalidate();
    await cache.GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);

    _tags.Verify(t => t.ListAsync(true, It.IsAny<CancellationToken>()), Times.Exactly(3));
    _types.Verify(t => t.ListAsync(true, It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task ToHitResponse_HitWithIds_NamesTheTypeAndSortsTheTagsAndDropsUnknownIds()
  {
    ListNames names = await new ListNameCache(_time).GetAsync(_tags.Object, _types.Object, _statuses.Object, TestContext.Current.CancellationToken);
    SheetSearchHit hit = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, 7,
      Title: "Signed lease", DocumentTypeId: _contract.Id, TagIds: [_finance.Id, Identity.FromGuid(Guid.NewGuid()), _archive.Id]);

    SearchHitResponse response = SearchEndpoints.ToHitResponse(hit, new Dictionary<Identity, int>(), names);

    Assert.Equal("Signed lease", response.Title);
    Assert.Equal(new SearchHitDocumentTypeResponse(_contract.Id.Value, "Contract"), response.DocumentType);
    Assert.Equal(
      [new SearchHitTagResponse(_archive.Id.Value, "archive", "red", "tag"), new SearchHitTagResponse(_finance.Id.Value, "Finance", "teal", "tag")],
      response.Tags);
  }

  // WORK-1
  [Fact]
  public void ToHitResponse_HitWithStatusAssigneeAndDates_NamesThem()
  {
    Status paid = Status.Create(Identity.FromGuid(Guid.NewGuid()), "Paid", StatusCategory.Done, null, Start, Identity.FromGuid(Guid.NewGuid()));
    Principal dana = Principal.Create(Identity.FromGuid(Guid.NewGuid()), PrincipalKind.User, "https://idp.test", "dana", "Dana Fox", null, Start);
    ListNames names = ListNames.Empty with { Statuses = new Dictionary<Identity, Status> { [paid.Id] = paid } };
    SheetSearchHit hit = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, 7)
    {
      StatusId = paid.Id,
      AssignedToId = dana.Id,
      DueDate = new DateOnly(2026, 12, 2),
    };

    SearchHitResponse response = SearchEndpoints.ToHitResponse(hit, new Dictionary<Identity, int>(), names, new Dictionary<Identity, Principal> { [dana.Id] = dana });

    Assert.Equal(new SearchHitStatusResponse(paid.Id.Value, "Paid", "done"), response.Status);
    Assert.Equal(new SearchHitAssigneeResponse(dana.Id.Value, "user", "Dana Fox"), response.AssignedTo);
    Assert.Equal(new DateOnly(2026, 12, 2), response.DueDate);
    Assert.Null(response.ExpiresDate);
  }

  [Fact]
  public void ToHitResponse_HitWithoutProperties_HasNoTitleTypeOrTags()
  {
    SheetSearchHit hit = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, 7, DocumentTypeId: Identity.FromGuid(Guid.NewGuid()));

    SearchHitResponse response = SearchEndpoints.ToHitResponse(hit, new Dictionary<Identity, int>(), ListNames.Empty);

    Assert.Null(response.Title);
    Assert.Null(response.DocumentType);
    Assert.Empty(response.Tags ?? []);
  }
}