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

// POC-5 slice 2: changing a bundle's title, type and tags over a real (SQLite) database.
public sealed class BundlePropertiesServiceTests : IDisposable
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset Later = Start.AddMinutes(5);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Later);
  private readonly AclRepository _acls;
  private readonly BundlePropertiesService _service;
  private long _lastNumber;

  public BundlePropertiesServiceTests()
  {
    _acls = new AclRepository(Db, _ids);
    _service = new BundlePropertiesService(
      Db,
      new BundleRepository(Db),
      new TagRepository(Db, _ids, TestActors.PersonOrigin, _time),
      new AccessTagRepository(Db, _ids, TestActors.PersonOrigin, _time),
      _acls,
      new DocumentTypeRepository(Db, _ids, TestActors.PersonOrigin, _time),
      new OutboxRepository(Db, _ids, _time),
      _ids,
      TestActors.PersonOrigin,
      _time);
  }

  private ScriniumDbContext Db => _database.Context;

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task UpdateAsync_CurrentVersion_SavesBumpsAndWritesTheEventsWithTheActorAndOldAndNewValues()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity type = await AddTypeAsync("Contract");

    BundleEditResult result = await _service.UpdateAsync(bundle, Alice(), 1, new BundlePropertiesChange(true, "Signed lease", true, type), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, true), (result.Status, result.Changed));
    Assert.Equal((2L, "Signed lease", (Identity?)type, (DateTimeOffset?)Later, (Identity?)TestPrincipals.Alice), (result.Properties?.Version, result.Properties?.Title, result.Properties?.DocumentTypeId, result.Properties?.ChangedAt, result.Properties?.ChangedBy));
    Bundle stored = await StoredAsync(bundle);
    Assert.Equal((2L, "Signed lease", (Identity?)type), (stored.PropertiesVersion, stored.Title, stored.DocumentTypeId));
    OutboxMessage changed = await SingleEventAsync(OutboxMessageTypes.BundlePropertiesChanged);
    TestActors.AssertRecorded(TestActors.Person, Later, changed);
    using (JsonDocument payload = JsonDocument.Parse(changed.Payload))
    {
      Assert.Equal(2, payload.RootElement.GetProperty("version").GetInt64());
      JsonElement title = payload.RootElement.GetProperty("changes")[0];
      Assert.Equal(("title", JsonValueKind.Null, "Signed lease"), (title.GetProperty("field").GetString(), title.GetProperty("old").ValueKind, title.GetProperty("new").GetString()));
    }

    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed));
  }

  [Fact]
  public async Task UpdateAsync_StaleVersion_ReturnsConflictWithTheCurrentValuesAndChangesNothing()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle("Theirs"), TestContext.Current.CancellationToken);

    BundleEditResult result = await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle("Mine"), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Conflict, 2L, "Theirs"), (result.Status, result.Properties?.Version, result.Properties?.Title));
    Assert.Equal("Theirs", (await StoredAsync(bundle)).Title);
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundlePropertiesChanged));
  }

  [Fact]
  public async Task UpdateAsync_SameValue_ChangesNothingBumpsNothingAndWritesNoEvent()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle("Signed lease"), TestContext.Current.CancellationToken);

    BundleEditResult result = await _service.UpdateAsync(bundle, Alice(), 2, BundlePropertiesChange.OfTitle(" Signed lease "), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, false, 2L), (result.Status, result.Changed, result.Properties?.Version));
    Assert.Empty(result.Changes);
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundlePropertiesChanged));
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed));
  }

  [Fact]
  public async Task UpdateAsync_ArchivedOrUnknownType_IsInvalid()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity archived = await AddTypeAsync("Old", archived: true);

    BundleEditResult archivedResult = await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfDocumentType(archived), TestContext.Current.CancellationToken);
    BundleEditResult unknownResult = await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfDocumentType(Identity.FromGuid(Guid.NewGuid())), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Invalid, BundlePropertiesService.BadDocumentTypeMessage), (archivedResult.Status, archivedResult.Message));
    Assert.Equal(BundleEditStatus.Invalid, unknownResult.Status);
    Assert.Null((await StoredAsync(bundle)).DocumentTypeId);
  }

  [Fact]
  public async Task UpdateAsync_ClearingTheType_IsAllowed()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity type = await AddTypeAsync("Contract");
    await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfDocumentType(type), TestContext.Current.CancellationToken);

    BundleEditResult result = await _service.UpdateAsync(bundle, Alice(), 2, BundlePropertiesChange.OfDocumentType(null), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, (Identity?)null), (result.Status, result.Properties?.DocumentTypeId));
  }

  [Fact]
  public async Task UpdateAsync_InvalidTitle_IsInvalidWithTheMessage()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);

    BundleEditResult result = await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle(new string('a', 201)), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Invalid, "The title can be at most 200 characters."), (result.Status, result.Message));
  }

  [Fact]
  public async Task UpdateAsync_ReadOnly_IsForbiddenAndNoAccessIsNotFound()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Read);

    BundleEditResult readOnly = await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle("x"), TestContext.Current.CancellationToken);
    BundleEditResult stranger = await _service.UpdateAsync(bundle, new AccessCaller(TestPrincipals.Bob, [TestPrincipals.BobToken], ManageAny: true), 1, BundlePropertiesChange.OfTitle("x"), TestContext.Current.CancellationToken);
    BundleEditResult missing = await _service.UpdateAsync(Identity.FromGuid(Guid.NewGuid()), Alice(), 1, BundlePropertiesChange.OfTitle("x"), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Forbidden, TagChangePolicy.ReadOnlyReason), (readOnly.Status, readOnly.Message));
    Assert.Equal(BundleEditStatus.NotFound, stranger.Status);
    Assert.Equal(BundleEditStatus.NotFound, missing.Status);
    Assert.Empty(await EventsAsync(OutboxMessageTypes.BundlePropertiesChanged));
  }

  [Fact]
  public async Task UpdateUncheckedAsync_AnyVersion_SavesAndBumps()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    await _service.UpdateAsync(bundle, Alice(), 1, BundlePropertiesChange.OfTitle("First"), TestContext.Current.CancellationToken);
    Identity type = await AddTypeAsync("Contract");

    BundleEditResult result = await _service.UpdateUncheckedAsync(bundle, Alice(), BundlePropertiesChange.OfDocumentType(type), TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, 3L), (result.Status, result.Properties?.Version));
  }

  [Fact]
  public async Task AddTagAsync_NewTag_AddsItWithEventsAndTwiceWritesNothingMore()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Finance");

    BundleEditResult first = await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    BundleEditResult again = await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, true, BundleEditStatus.Ok, false), (first.Status, first.Changed, again.Status, again.Changed));
    BundleTag row = await Db.BundleTags.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((tag, Later, TestPrincipals.Alice), (row.TagId, row.AddedAt, row.AddedBy));
    OutboxMessage tagged = await SingleEventAsync(OutboxMessageTypes.BundleTagged);
    TestActors.AssertRecorded(TestActors.Person, Later, tagged);
    Assert.Contains(tag.Value.ToString(), tagged.Payload, StringComparison.Ordinal);
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed));
    Assert.Equal(1L, (await StoredAsync(bundle)).PropertiesVersion);
  }

  [Fact]
  public async Task RemoveTagAsync_PresentThenGone_RemovesWithEventsAndThenWritesNothing()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Finance");
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    BundleEditResult removed = await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    BundleEditResult again = await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal((true, false), (removed.Changed, again.Changed));
    Assert.False(await Db.BundleTags.AnyAsync(TestContext.Current.CancellationToken));
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleUntagged));
    Assert.Equal(2, (await EventsAsync(OutboxMessageTypes.BundleIndexed)).Count);
  }

  [Fact]
  public async Task AddTagAsync_ArchivedTag_IsInvalidButRemovingOneIsAllowed()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Finance");
    await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    Identity archived = await AddTagAsync("Old", archived: true);
    await ArchiveTagAsync(tag);

    BundleEditResult add = await _service.AddTagAsync(bundle, Alice(), archived, TestContext.Current.CancellationToken);
    BundleEditResult remove = await _service.RemoveTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Invalid, BundlePropertiesService.ArchivedTagMessage), (add.Status, add.Message));
    Assert.Equal((BundleEditStatus.Ok, true), (remove.Status, remove.Changed));
  }

  [Fact]
  public async Task AddTagAsync_ReadOnlyUnknownTagAndInvisibleBundle_AreRefused()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Read);
    Identity tag = await AddTagAsync("Finance");

    BundleEditResult readOnly = await _service.AddTagAsync(bundle, Alice(), tag, TestContext.Current.CancellationToken);
    BundleEditResult unknown = await _service.AddTagAsync(bundle, Alice(), Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken);
    BundleEditResult invisible = await _service.AddTagAsync(bundle, new AccessCaller(TestPrincipals.Bob, [TestPrincipals.BobToken], false), tag, TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Forbidden, TagChangePolicy.ReadOnlyReason), (readOnly.Status, readOnly.Message));
    Assert.Equal(BundleEditStatus.TagNotFound, unknown.Status);
    Assert.Equal(BundleEditStatus.NotFound, invisible.Status);
    Assert.False(await Db.BundleTags.AnyAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ChangeTagsAsync_AddAndRemove_ReportsOnlyRealChangesWithOneEventEachAndOneReindex()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity kept = await AddTagAsync("Kept");
    Identity gone = await AddTagAsync("Gone");
    Identity added = await AddTagAsync("Added");
    Identity absent = await AddTagAsync("Absent");
    await _service.AddTagAsync(bundle, Alice(), kept, TestContext.Current.CancellationToken);
    await _service.AddTagAsync(bundle, Alice(), gone, TestContext.Current.CancellationToken);

    BundleTagsResult result = await _service.ChangeTagsAsync(bundle, Alice(), [kept, added], [gone, absent], TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, true), (result.Status, result.Changed));
    Assert.Equal([added], result.Added);
    Assert.Equal([gone], result.Removed);
    List<Identity> stored = await Db.BundleTags.AsNoTracking().Select(t => t.TagId).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(new[] { added, kept }.OrderBy(id => id.Value), stored.OrderBy(id => id.Value));
    Assert.Equal(3, (await EventsAsync(OutboxMessageTypes.BundleTagged)).Count);
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleUntagged));
    Assert.Equal(3, (await EventsAsync(OutboxMessageTypes.BundleIndexed)).Count);
  }

  [Fact]
  public async Task ChangeTagsAsync_NothingToDo_IsOkUnchangedWithoutEvents()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Absent");

    BundleTagsResult result = await _service.ChangeTagsAsync(bundle, Alice(), [], [tag], TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Ok, false), (result.Status, result.Changed));
    Assert.Empty(await EventsAsync(OutboxMessageTypes.BundleIndexed));
  }

  [Fact]
  public async Task ChangeTagsAsync_OneArchivedTagToAdd_ChangesNothing()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity fine = await AddTagAsync("Fine");
    Identity archived = await AddTagAsync("Old", archived: true);

    BundleTagsResult result = await _service.ChangeTagsAsync(bundle, Alice(), [fine, archived], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleEditStatus.Invalid, result.Status);
    Assert.False(await Db.BundleTags.AnyAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ChangeTagsAsync_ReadOnlyAndInvisible_AreForbiddenAndNotFound()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Read);
    Identity tag = await AddTagAsync("Finance");

    BundleTagsResult readOnly = await _service.ChangeTagsAsync(bundle, Alice(), [tag], [], TestContext.Current.CancellationToken);
    BundleTagsResult invisible = await _service.ChangeTagsAsync(bundle, new AccessCaller(TestPrincipals.Bob, [TestPrincipals.BobToken], false), [tag], [], TestContext.Current.CancellationToken);

    Assert.Equal((BundleEditStatus.Forbidden, TagChangePolicy.ReadOnlyReason), (readOnly.Status, readOnly.Message));
    Assert.Equal(BundleEditStatus.NotFound, invisible.Status);
  }

  [Fact]
  public async Task ChangeTagsAsync_SameTagAddedAndRemoved_ThrowsArgumentException()
  {
    Identity bundle = await AddBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Finance");

    await Assert.ThrowsAsync<ArgumentException>(() => _service.ChangeTagsAsync(bundle, Alice(), [tag], [tag], TestContext.Current.CancellationToken));
  }

  private static AccessCaller Alice() => new(TestPrincipals.Alice, [TestPrincipals.AliceToken], ManageAny: false);

  private async Task<Identity> AddBundleAsync(AccessLevel aliceLevel)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    Db.Bundles.Add(bundle);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    await _acls.AddAsync(bundle.Id, [new AccessEntry(TestPrincipals.AliceToken, aliceLevel, AclSource.Person)], Start, null, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return bundle.Id;
  }

  private async Task<Identity> AddTypeAsync(string name, bool archived = false)
  {
    DocumentType type = DocumentType.Create(_ids.NewId(), name, null, Start, TestPrincipals.Alice);
    if (archived)
    {
      type.Archive(Start);
    }

    Db.DocumentTypes.Add(type);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return type.Id;
  }

  private async Task<Identity> AddTagAsync(string name, bool archived = false)
  {
    Tag tag = Tag.Create(_ids.NewId(), name, TagColor.Teal, null, Start, TestPrincipals.Alice);
    if (archived)
    {
      tag.Archive(Start);
    }

    Db.Tags.Add(tag);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return tag.Id;
  }

  private async Task ArchiveTagAsync(Identity tagId)
  {
    Tag tag = await Db.Tags.SingleAsync(t => t.Id == tagId, TestContext.Current.CancellationToken);
    tag.Archive(Start);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
  }

  private async Task<Bundle> StoredAsync(Identity bundleId)
  {
    Db.ChangeTracker.Clear();
    return await Db.Bundles.AsNoTracking().SingleAsync(b => b.Id == bundleId, TestContext.Current.CancellationToken);
  }

  private async Task<List<OutboxMessage>> EventsAsync(string type) =>
    await Db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);

  private async Task<OutboxMessage> SingleEventAsync(string type) => Assert.Single(await EventsAsync(type));
}