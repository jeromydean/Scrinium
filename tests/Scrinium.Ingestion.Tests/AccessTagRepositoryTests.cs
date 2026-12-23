using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// POC-5b slice 2: Access tags with their grants and delegation on SQLite.
public sealed class AccessTagRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly string Coding = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("c0d10000-0000-4000-8000-000000000001")));
  private static readonly string Intake = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("1a7a0000-0000-4000-8000-000000000002")));

  private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly AccessTagRepository _repository;
  private readonly TagRepository _tags;
  private long _lastNumber;

  public AccessTagRepositoryTests()
  {
    _repository = new AccessTagRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
    _tags = new TagRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_AccessTag_StoresItsGrantsDelegationAndBothEventsWithTheActor()
  {
    Tag tag = NewTag("Coding");

    ListSaveStatus status = await _repository.AddAsync(tag, [new AccessTagGrantSpec(Coding, AccessLevel.Write, true)], new AccessTagDelegation([Intake], [Coding]), TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, status);
    AccessTagDefinition? stored = await _repository.GetAsync(tag.Id, TestContext.Current.CancellationToken);
    Assert.NotNull(stored);
    AccessTagGrant grant = Assert.Single(stored.Grants);
    Assert.Equal((Coding, AccessLevel.Write, true, 1L, TestPrincipals.Alice), (grant.GroupToken, grant.Level, grant.KeepReadAfterHandOff, grant.Version, grant.CreatedBy));
    Assert.Equal([Intake], stored.Adders);
    Assert.Equal([Coding], stored.Removers);
    List<OutboxMessage> messages = await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([OutboxMessageTypes.AccessTagRuleChanged, OutboxMessageTypes.TagDefinitionChanged], messages.Select(m => m.Type).Order(StringComparer.Ordinal));
    Assert.All(messages, m => TestActors.AssertRecorded(TestActors.Person, Start, m));
  }

  [Fact]
  public async Task AddAsync_NameATagHas_ReturnsDuplicateName()
  {
    await _tags.AddAsync(Tag.Create(_ids.NewId(), "Coding", TagColor.Blue, null, Start, TestPrincipals.Alice), TestContext.Current.CancellationToken);

    ListSaveStatus status = await _repository.AddAsync(NewTag("CODING"), [new AccessTagGrantSpec(Coding, AccessLevel.Read, false)], AccessTagDelegation.None, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.DuplicateName, status);
    Assert.Empty(_database.Context.AccessTagGrants);
  }

  [Fact]
  public async Task AddAsync_PlainTagOrBadGrants_Throws()
  {
    await Assert.ThrowsAsync<ArgumentException>(() => _repository.AddAsync(Tag.Create(_ids.NewId(), "Plain", TagColor.Blue, null, Start, TestPrincipals.Alice), [new AccessTagGrantSpec(Coding, AccessLevel.Read, false)], AccessTagDelegation.None, TestContext.Current.CancellationToken));
    await Assert.ThrowsAsync<ArgumentException>(() => _repository.AddAsync(NewTag("Empty"), [], AccessTagDelegation.None, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceGrantsAsync_LevelChangedGroupAddedAndGroupDropped_KeepsTheChangedGrantsIdAndWritesTheDiff()
  {
    Tag tag = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Write, false), new AccessTagGrantSpec(Intake, AccessLevel.Read, false)]);
    Identity codingGrant = (await GrantsAsync(tag.Id)).Single(g => g.GroupToken == Coding).Id;
    string audit = PrincipalTokens.ForGroup(Identity.FromGuid(Guid.NewGuid()));
    _time.Advance(TimeSpan.FromMinutes(5));

    (ListSaveStatus status, AccessTagDefinition? after) = await _repository.ReplaceGrantsAsync(tag.Id, [new AccessTagGrantSpec(Coding, AccessLevel.Read, true), new AccessTagGrantSpec(audit, AccessLevel.Read, false)], TestPrincipals.Bob, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Saved, status);
    Assert.NotNull(after);
    AccessTagGrant coding = after.Grants.Single(g => g.GroupToken == Coding);
    Assert.Equal((codingGrant, AccessLevel.Read, true, 2L, (Identity?)TestPrincipals.Bob), (coding.Id, coding.Level, coding.KeepReadAfterHandOff, coding.Version, coding.ChangedBy));
    Assert.Equal(new[] { Coding, audit }.Order(StringComparer.Ordinal), after.Grants.Select(g => g.GroupToken).Order(StringComparer.Ordinal));
    OutboxMessage message = (await RuleChangesAsync()).Last();
    TestActors.AssertRecorded(TestActors.Person, Start.AddMinutes(5), message);
    AccessTagRuleChange? change = JsonSerializer.Deserialize<AccessTagRuleChange>(message.Payload, Web);
    Assert.NotNull(change);
    Assert.True(change.GrantsChanged);
    Assert.Equal((2, 2), (change.OldGrants.Count, change.NewGrants.Count));
  }

  [Fact]
  public async Task ReplaceGrantsAsync_SameGrants_ReturnsUnchangedAndWritesNoEvent()
  {
    Tag tag = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Write, false)]);

    (ListSaveStatus status, _) = await _repository.ReplaceGrantsAsync(tag.Id, [new AccessTagGrantSpec(Coding, AccessLevel.Write, false)], TestPrincipals.Bob, TestContext.Current.CancellationToken);

    Assert.Equal(ListSaveStatus.Unchanged, status);
    Assert.Single(await RuleChangesAsync());
  }

  [Fact]
  public async Task ReplaceGrantsAsync_UnknownOrPlainTag_ReturnsNotFound()
  {
    Tag plain = Tag.Create(_ids.NewId(), "Plain", TagColor.Blue, null, Start, TestPrincipals.Alice);
    await _tags.AddAsync(plain, TestContext.Current.CancellationToken);

    (ListSaveStatus unknown, _) = await _repository.ReplaceGrantsAsync(Identity.FromGuid(Guid.NewGuid()), [new AccessTagGrantSpec(Coding, AccessLevel.Read, false)], TestPrincipals.Bob, TestContext.Current.CancellationToken);
    (ListSaveStatus tag, _) = await _repository.ReplaceGrantsAsync(plain.Id, [new AccessTagGrantSpec(Coding, AccessLevel.Read, false)], TestPrincipals.Bob, TestContext.Current.CancellationToken);

    Assert.Equal((ListSaveStatus.NotFound, ListSaveStatus.NotFound), (unknown, tag));
  }

  [Fact]
  public async Task ReplaceDelegationAsync_NewGroups_ReplacesThemWithAnEvent()
  {
    Tag tag = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Write, false)], new AccessTagDelegation([Intake], [Coding]));

    (ListSaveStatus status, AccessTagDefinition? after) = await _repository.ReplaceDelegationAsync(tag.Id, new AccessTagDelegation([Intake, Coding], []), TestContext.Current.CancellationToken);
    (ListSaveStatus again, _) = await _repository.ReplaceDelegationAsync(tag.Id, new AccessTagDelegation([Coding, Intake], []), TestContext.Current.CancellationToken);

    Assert.Equal((ListSaveStatus.Saved, ListSaveStatus.Unchanged), (status, again));
    Assert.NotNull(after);
    Assert.Equal(new[] { Coding, Intake }.Order(StringComparer.Ordinal), after.Adders.Order(StringComparer.Ordinal));
    Assert.Empty(after.Removers);
    Assert.Equal(2, (await RuleChangesAsync()).Count);
  }

  [Fact]
  public async Task SaveChanges_SameGroupGrantedTwice_IsRefusedByTheUniqueIndex()
  {
    Tag tag = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Write, false)]);

    _database.Context.AccessTagGrants.Add(AccessTagGrant.Create(_ids.NewId(), tag.Id, Coding, AccessLevel.Read, false, Start, TestPrincipals.Alice));

    await Assert.ThrowsAsync<DbUpdateException>(() => _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListAsync_AccessTagsOnly_WithUseCountsFromTheTagList()
  {
    Tag access = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Write, false)]);
    Tag archived = await AddAsync([new AccessTagGrantSpec(Coding, AccessLevel.Read, false)], name: "Old");
    await _tags.ChangeAsync(archived.Id, ListChangeAction.Archived, t => t.Archive(Start), TestContext.Current.CancellationToken);
    await _tags.AddAsync(Tag.Create(_ids.NewId(), "Plain", TagColor.Blue, null, Start, TestPrincipals.Alice), TestContext.Current.CancellationToken);
    await TagBundleAsync(access.Id);

    IReadOnlyList<AccessTagDefinition> active = await _repository.ListAsync(includeArchived: false, TestContext.Current.CancellationToken);
    IReadOnlyList<AccessTagDefinition> all = await _repository.ListAsync(includeArchived: true, TestContext.Current.CancellationToken);

    Assert.Equal([access.Id], active.Select(t => t.Tag.Id));
    Assert.Equal(2, all.Count);
    Assert.Equal(1, (await _tags.CountUsesAsync([access.Id], TestContext.Current.CancellationToken))[access.Id]);
  }

  private Tag NewTag(string name) => Tag.Create(_ids.NewId(), name, TagColor.Teal, null, Start, TestPrincipals.Alice, TagKind.Access);

  private async Task<Tag> AddAsync(IReadOnlyList<AccessTagGrantSpec> grants, AccessTagDelegation? delegation = null, string name = "Coding")
  {
    Tag tag = NewTag(name);
    Assert.Equal(ListSaveStatus.Saved, await _repository.AddAsync(tag, grants, delegation ?? AccessTagDelegation.None, TestContext.Current.CancellationToken));
    _database.Context.ChangeTracker.Clear();
    return tag;
  }

  private async Task<List<AccessTagGrant>> GrantsAsync(Identity tagId) =>
    await _database.Context.AccessTagGrants.AsNoTracking().Where(g => g.TagId == tagId).ToListAsync(TestContext.Current.CancellationToken);

  private async Task<List<OutboxMessage>> RuleChangesAsync() =>
    (await _database.Context.OutboxMessages.AsNoTracking().Where(m => m.Type == OutboxMessageTypes.AccessTagRuleChanged).ToListAsync(TestContext.Current.CancellationToken))
      .OrderBy(m => m.Id.Value).ToList();

  private async Task TagBundleAsync(Identity tagId)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    _database.Context.Bundles.Add(bundle);
    _database.Context.BundleTags.Add(BundleTag.Create(bundle.Id, tagId, Start, TestPrincipals.Alice));
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
  }
}
