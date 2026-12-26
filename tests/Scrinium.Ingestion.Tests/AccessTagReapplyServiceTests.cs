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

// POC-5b slice 4: bringing the documents carrying an Access tag in line with its current grants, and the pending count.
public sealed class AccessTagReapplyServiceTests : IDisposable
{
  private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly string Coding = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("92000000-0000-4000-8000-000000000002")));
  private static readonly string Audit = PrincipalTokens.ForGroup(Identity.FromGuid(new Guid("93000000-0000-4000-8000-000000000003")));
  private static readonly Identity RuleChangeId = Identity.FromGuid(new Guid("0e000000-0000-4000-8000-000000000001"));

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start.AddMinutes(5));
  private readonly AclRepository _acls;
  private readonly AccessTagRepository _accessTags;
  private readonly BundlePropertiesService _properties;
  private readonly AccessTagReapplyService _service;
  private long _lastNumber;

  public AccessTagReapplyServiceTests()
  {
    _acls = new AclRepository(Db, _ids);
    _accessTags = new AccessTagRepository(Db, _ids, TestActors.PersonOrigin, _time);
    BundleRepository bundles = new(Db);
    OutboxRepository outbox = new(Db, _ids, _time);
    _properties = new BundlePropertiesService(Db, bundles, new TagRepository(Db, _ids, TestActors.PersonOrigin, _time), _accessTags, _acls, new DocumentTypeRepository(Db, _ids, TestActors.PersonOrigin, _time), new StatusRepository(Db, _ids, TestActors.PersonOrigin, _time), new PrincipalRepository(Db, _ids, _time), outbox, _ids, TestActors.PersonOrigin, _time);
    _service = new AccessTagReapplyService(Db, bundles, _accessTags, _acls, outbox, _ids, _time);
  }

  private ScriniumDbContext Db => _database.Context;

  public void Dispose() => _database.Dispose();

  [Theory]
  [InlineData(AccessLevel.Read, AccessLevel.Write)]
  [InlineData(AccessLevel.Write, AccessLevel.Read)]
  public async Task ReapplyAsync_LevelChanged_ChangesTheRowAndWritesTheEventsWithTheAdminsActor(AccessLevel from, AccessLevel to)
  {
    (Identity bundle, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, from, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Coding, to, false));

    int changed = await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal(1, changed);
    Assert.Equal(to, Assert.Single(await TagRowsAsync(bundle)).Level);
    OutboxMessage access = Assert.Single(await EventsAsync(OutboxMessageTypes.BundleAccessChanged));
    BundleAccessChange? payload = JsonSerializer.Deserialize<BundleAccessChange>(access.Payload, Web);
    Assert.NotNull(payload);
    Assert.Equal((BundleAccessCause.RuleChanged, (Guid?)RuleChangeId.Value), (payload.Cause, payload.RuleChangeId));
    TestActors.AssertRecorded(TestActors.System, _time.GetUtcNow(), access);
    TestActors.AssertRecorded(TestActors.System, _time.GetUtcNow(), Assert.Single(await EventsAsync(OutboxMessageTypes.BundleIndexed)));
  }

  [Fact]
  public async Task ReapplyAsync_GrantAdded_AddsItsRow()
  {
    (Identity bundle, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Coding, AccessLevel.Write, false), new AccessTagGrantSpec(Audit, AccessLevel.Read, false));

    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal([Coding, Audit], (await TagRowsAsync(bundle)).Select(r => r.PrincipalToken).Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task ReapplyAsync_GrantRemovedWithKeepRead_LeavesNoHandOffRow()
  {
    (Identity bundle, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, true), new AccessTagGrantSpec(Audit, AccessLevel.Read, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Audit, AccessLevel.Read, false));

    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Assert.DoesNotContain(await RowsAsync(bundle), r => r.PrincipalToken == Coding);
  }

  [Fact]
  public async Task ReapplyAsync_GroupChanged_MovesTheRow()
  {
    (Identity bundle, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Audit, AccessLevel.Write, false));

    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal(Audit, Assert.Single(await TagRowsAsync(bundle)).PrincipalToken);
  }

  [Fact]
  public async Task ReapplyAsync_UnchangedBundlesAndASecondRun_WriteNothing()
  {
    (_, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, false));

    int unchanged = await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Coding, AccessLevel.Read, false));
    int first = await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);
    int second = await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Assert.Equal((0, 1, 0), (unchanged, first, second));
    Assert.Single(await EventsAsync(OutboxMessageTypes.BundleAccessChanged));
  }

  [Fact]
  public async Task ReapplyAsync_TwoEditsInARow_ConvergesToTheLast()
  {
    (Identity bundle, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Audit, AccessLevel.Write, false));
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Audit, AccessLevel.Read, false));

    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);
    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);

    Acl row = Assert.Single(await TagRowsAsync(bundle));
    Assert.Equal((Audit, AccessLevel.Read), (row.PrincipalToken, row.Level));
  }

  [Fact]
  public async Task CountPendingAsync_BeforeAndAfterTheReapply_CountsTheBundlesOutOfLine()
  {
    (_, Identity tag) = await TaggedBundleAsync(new AccessTagGrantSpec(Coding, AccessLevel.Write, false));
    Identity second = await AddBundleAsync();
    await _properties.AddTagAsync(second, Alice(), tag, TestContext.Current.CancellationToken);

    IReadOnlyDictionary<Identity, int> inLine = await _accessTags.CountPendingAsync([tag], TestContext.Current.CancellationToken);
    await ReplaceGrantsAsync(tag, new AccessTagGrantSpec(Coding, AccessLevel.Read, false), new AccessTagGrantSpec(Audit, AccessLevel.Read, false));
    IReadOnlyDictionary<Identity, int> pending = await _accessTags.CountPendingAsync([tag], TestContext.Current.CancellationToken);
    await _service.ReapplyAsync(tag, RuleChangeId, TestActors.System, TestContext.Current.CancellationToken);
    IReadOnlyDictionary<Identity, int> done = await _accessTags.CountPendingAsync([tag], TestContext.Current.CancellationToken);

    Assert.Empty(inLine);
    Assert.Equal(2, pending[tag]);
    Assert.Empty(done);
  }

  [Fact]
  public async Task CountPendingAsync_NoTags_IsEmpty()
  {
    Assert.Empty(await _accessTags.CountPendingAsync([], TestContext.Current.CancellationToken));
  }

  private static AccessCaller Alice() => new(TestPrincipals.Alice, [TestPrincipals.AliceToken], ManageAny: false);

  private async Task<(Identity Bundle, Identity Tag)> TaggedBundleAsync(params AccessTagGrantSpec[] grants)
  {
    Identity bundle = await AddBundleAsync();
    Tag tag = Tag.Create(_ids.NewId(), "Coding", TagColor.Teal, null, Start, TestPrincipals.Alice, TagKind.Access);
    await _accessTags.AddAsync(tag, grants, AccessTagDelegation.None, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    await _properties.AddTagAsync(bundle, Alice(), tag.Id, TestContext.Current.CancellationToken);
    await Db.OutboxMessages.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return (bundle, tag.Id);
  }

  private async Task ReplaceGrantsAsync(Identity tag, params AccessTagGrantSpec[] grants)
  {
    await _accessTags.ReplaceGrantsAsync(tag, grants, TestPrincipals.Alice, TestContext.Current.CancellationToken);
    await Db.OutboxMessages.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
  }

  private async Task<Identity> AddBundleAsync()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    Db.Bundles.Add(bundle);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    await _acls.AddAsync(bundle.Id, [new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault)], Start, null, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return bundle.Id;
  }

  private async Task<IReadOnlyList<Acl>> RowsAsync(Identity bundleId)
  {
    Db.ChangeTracker.Clear();
    return await _acls.GetEntriesAsync(bundleId, TestContext.Current.CancellationToken);
  }

  private async Task<List<Acl>> TagRowsAsync(Identity bundleId) => (await RowsAsync(bundleId)).Where(r => r.Source == AclSource.TagGrant).ToList();

  private async Task<List<OutboxMessage>> EventsAsync(string type) =>
    await Db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);
}