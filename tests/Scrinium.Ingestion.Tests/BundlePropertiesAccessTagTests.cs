using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Access;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

// POC-5b slice 3: adding an Access tag grants, removing it takes back exactly that, in the tag change's transaction.
public sealed class BundlePropertiesAccessTagTests : IDisposable
{
  private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly string Coding = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("92000000-0000-4000-8000-000000000002")));
  private static readonly string Intake = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("91000000-0000-4000-8000-000000000001")));

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start.AddMinutes(5));
  private readonly AclRepository _acls;
  private readonly AccessTagRepository _accessTags;
  private readonly BundlePropertiesService _service;
  private long _lastNumber;

  public BundlePropertiesAccessTagTests()
  {
    _acls = new AclRepository(Db, _ids);
    _accessTags = new AccessTagRepository(Db, _ids, TestActors.PersonOrigin, _time);
    _service = new BundlePropertiesService(
      Db,
      new BundleRepository(Db),
      new TagRepository(Db, _ids, TestActors.PersonOrigin, _time),
      _accessTags,
      _acls,
      new DocumentTypeRepository(Db, _ids, TestActors.PersonOrigin, _time),
      new StatusRepository(Db, _ids, TestActors.PersonOrigin, _time),
      new PrincipalRepository(Db, _ids, _time),
      new OutboxRepository(Db, _ids, _time),
      _ids,
      TestActors.PersonOrigin,
      _time);
  }

  private ScriniumDbContext Db => _database.Context;

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddTagAsync_AccessTag_WritesTheGrantRowsTheAuditEventsAndOneBundleIndexed()
  {
    Identity bundle = await AddBundleAsync();
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: false);

    BundleEditResult result = await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, true), (result.Status, result.Changed));
    Acl row = Assert.Single(await RowsAsync(bundle), r => r.Source == AclSource.TagGrant);
    Assert.Equal((Coding, AccessLevel.Write, tag), (row.PrincipalToken, row.Level, row.SourceTagId));
    OutboxMessage access = Assert.Single(await EventsAsync(OutboxMessageTypes.BundleAccessChanged));
    BundleAccessChange? payload = JsonSerializer.Deserialize<BundleAccessChange>(access.Payload, Web);
    Assert.NotNull(payload);
    Assert.Equal((BundleAccessCause.TagAdded, tag.Value, Coding), (payload.Cause, payload.TagId, Assert.Single(payload.Added).Token));
    TestActors.AssertRecorded(TestActors.Person, _time.GetUtcNow(), access);
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleTagged));
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed));
  }

  [Fact]
  public async Task RemoveTagAsync_AccessTag_TakesBackOnlyItsRowsAndKeepsAPersonsRead()
  {
    Identity bundle = await AddBundleAsync(new AccessEntry(Coding, AccessLevel.Read, AclSource.Person));
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: false);
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    BundleEditResult result = await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal(BundleEditStatus.Ok, result.Status);
    Acl coding = Assert.Single(await RowsAsync(bundle), r => r.PrincipalToken == Coding);
    Assert.Equal((AclSource.Person, AccessLevel.Read), (coding.Source, coding.Level));
    Assert.Equal(2, (await EventsAsync(OutboxMessageTypes.BundleAccessChanged)).Count);
  }

  [Fact]
  public async Task RemoveTagAsync_TwoTagsGrantingOneGroup_KeepsTheOthersRow()
  {
    Identity bundle = await AddBundleAsync();
    Identity coding = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: false);
    Identity review = await AddAccessTagAsync("Review", AccessLevel.Read, keepRead: false);
    await _service.ChangeTagsAsync(bundle, Alice(), [coding, review], [], TestContext.Current.CancellationToken);

    await _service.RemoveTagAsync(bundle, Alice(), coding, TestContext.Current.CancellationToken);

    Acl left = Assert.Single(await RowsAsync(bundle), r => r.PrincipalToken == Coding);
    Assert.Equal((review, AccessLevel.Read), (left.SourceTagId, left.Level));
  }

  [Fact]
  public async Task RemoveTagAsync_KeepRead_AddsAHandOffRowThatReAddingReplaces()
  {
    Identity bundle = await AddBundleAsync();
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: true);
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    Acl handOff = Assert.Single(await RowsAsync(bundle), r => r.PrincipalToken == Coding);
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    Acl regranted = Assert.Single(await RowsAsync(bundle), r => r.PrincipalToken == Coding);

    Assert.Equal((AclSource.TagHandOff, AccessLevel.Read), (handOff.Source, handOff.Level));
    Assert.Equal((AclSource.TagGrant, AccessLevel.Write), (regranted.Source, regranted.Level));
  }

  [Fact]
  public async Task RemoveTagAsync_KeepReadWhenAPersonGivesRead_AddsNoHandOffRow()
  {
    Identity bundle = await AddBundleAsync(new AccessEntry(Coding, AccessLevel.Read, AclSource.Person));
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: true);
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal(AclSource.Person, Assert.Single(await RowsAsync(bundle), r => r.PrincipalToken == Coding).Source);
  }

  [Fact]
  public async Task ChangeTagsAsync_ArchivedAccessTag_RefusedOnAddAllowedOnRemove()
  {
    Identity tagged = await AddBundleAsync();
    Identity untagged = await AddBundleAsync();
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: false);
    await _service.AddTagAsync(tagged, Alice(), tag, TestContext.Current.CancellationToken);
    await ArchiveAsync(tag);

    BundleEditResult add = await _service.AddTagAsync(untagged, Alice(), tag, TestContext.Current.CancellationToken);
    BundleEditResult remove = await _service.RemoveTagAsync(tagged, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Invalid, BundleEditStatus.Ok), (add.Status, remove.Status));
    Assert.DoesNotContain(await RowsAsync(tagged), r => r.Source == AclSource.TagGrant);
  }

  [Fact]
  public async Task ChangeTagsAsync_ReadWithDelegation_AllowedAndWithoutIt_ForbiddenWithTheReason()
  {
    Identity bundle = await AddBundleAsync(new AccessEntry(Intake, AccessLevel.Read, AclSource.Person));
    Identity tag = await AddAccessTagAsync("Coding", AccessLevel.Write, keepRead: false);
    AccessCaller intake = new(TestPrincipals.Bob, [TestPrincipals.BobToken, Intake], ManageAny: false);

    BundleEditResult added = await _service.AddTagAsync(bundle, intake, tag, TestContext.Current.CancellationToken);
    BundleEditResult removed = await _service.RemoveTagAsync(bundle, intake, tag, TestContext.Current.CancellationToken);

    Assert.Equal(BundleEditStatus.Ok, added.Status);
    Assert.Equal((BundleEditStatus.Forbidden, "Only " + Coding + " may remove this tag."), (removed.Status, removed.Message));
  }

  private static AccessCaller Alice() => new(TestPrincipals.Alice, [TestPrincipals.AliceToken], ManageAny: false);

  private async Task<Identity> AddBundleAsync(params AccessEntry[] extra)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    Db.Bundles.Add(bundle);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    await _acls.AddAsync(bundle.Id, [new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault), .. extra], Start, null, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return bundle.Id;
  }

  // Coding gets the level; Intake may add the tag, Coding may remove it. The groups have no principal rows, so their
  // tokens stand in for their names.
  private async Task<Identity> AddAccessTagAsync(string name, AccessLevel level, bool keepRead)
  {
    Tag tag = Tag.Create(_ids.NewId(), name, TagColor.Teal, null, Start, TestPrincipals.Alice, TagKind.Access);
    await _accessTags.AddAsync(tag, [new AccessTagGrantSpec(Coding, level, keepRead)], new AccessTagDelegation([Intake], [Coding]), TestContext.Current.CancellationToken);
    await Db.OutboxMessages.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return tag.Id;
  }

  private async Task ArchiveAsync(Identity tagId)
  {
    Tag tag = await Db.Tags.SingleAsync(t => t.Id == tagId, TestContext.Current.CancellationToken);
    tag.Archive(Start);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
  }

  private async Task<IReadOnlyList<Acl>> RowsAsync(Identity bundleId)
  {
    Db.ChangeTracker.Clear();
    return await _acls.GetEntriesAsync(bundleId, TestContext.Current.CancellationToken);
  }

  private async Task<List<OutboxMessage>> EventsAsync(string type) =>
    await Db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);
}