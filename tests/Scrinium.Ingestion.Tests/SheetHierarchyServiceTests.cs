using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

public sealed class SheetHierarchyServiceTests : IDisposable
{
  private static readonly string[] AliceTokens = ["user_alice"];
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset MovedAt = new(2026, 12, 2, 9, 30, 0, TimeSpan.Zero);
  private static readonly Identity Uploader = TestPrincipals.Bob;

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(MovedAt);
  private readonly AclRepository _aclRepository;
  private readonly BundleRepository _bundleRepository;
  private readonly SheetRepository _sheetRepository;
  private readonly SheetHierarchyService _service;
  private readonly SourceFile _sourceFile;

  // Promotions draw from 500 up; bundles set up by the tests are numbered from 1.
  private readonly CountingDocumentNumberAllocator _numbers = new(first: 500);
  private long _lastSetupNumber;

  public SheetHierarchyServiceTests()
  {
    _aclRepository = new AclRepository(Db, _ids);
    _bundleRepository = new BundleRepository(Db);
    _sheetRepository = new SheetRepository(Db);
    _service = new SheetHierarchyService(Db, _bundleRepository, _sheetRepository, _aclRepository, new OutboxRepository(Db, _ids, _time), new IngestionJobRepository(Db, _time), new StatusRepository(Db, _ids, TestActors.PersonOrigin, _time), _numbers, _ids, TestActors.PersonOrigin, _time);
    _sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 10);
    Db.SourceFiles.Add(_sourceFile);
    Db.SaveChanges();
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task PromoteAsync_FirstPage_MovesItIntoANewBundleWithACopyOfTheAcl()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(3, "user_alice", "role_admin");

    Identity newBundleId = await _service.PromoteAsync(sheets[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet promoted = await Db.Sheets.SingleAsync(s => s.Id == sheets[0].Id, TestContext.Current.CancellationToken);
    Assert.Equal((newBundleId, SheetPositions.First), (promoted.BundleId, promoted.Position));
    Assert.Equal(["role_admin", "user_alice"], (await _aclRepository.GetEntriesAsync(newBundleId, TestContext.Current.CancellationToken)).Select(a => a.PrincipalToken).Order());
    Assert.Equal(["role_admin", "user_alice"], (await _aclRepository.GetEntriesAsync(bundle.Id, TestContext.Current.CancellationToken)).Select(a => a.PrincipalToken).Order());
  }

  // WORK-1: the new document is a new piece of work: the type's first status, nobody's, and without dates.
  [Fact]
  public async Task PromoteAsync_TypeWithStatuses_NewBundleStartsAtTheFirstStatusWithoutAssigneeOrDates()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(2, "user_alice");
    Status received = Status.Create(_ids.NewId(), "Received", StatusCategory.New, null, UploadedAt, Uploader);
    Status paid = Status.Create(_ids.NewId(), "Paid", StatusCategory.Done, null, UploadedAt, Uploader);
    DocumentType invoice = DocumentType.Create(_ids.NewId(), "Invoice", null, UploadedAt, Uploader);
    Db.Statuses.AddRange(received, paid);
    Db.DocumentTypes.Add(invoice);
    Db.Principals.Add(Principal.Create(Uploader, PrincipalKind.User, "https://idp.example.test", "bob", "Bob Example", null, UploadedAt));
    Db.DocumentTypeStatuses.AddRange(DocumentTypeStatus.Create(invoice.Id, received.Id, 0), DocumentTypeStatus.Create(invoice.Id, paid.Id, 1));
    await Db.SaveChangesAsync(ct);
    await Db.Bundles.Where(b => b.Id == bundle.Id).ExecuteUpdateAsync(
      s => s.SetProperty(b => b.DocumentTypeId, invoice.Id).SetProperty(b => b.StatusId, paid.Id).SetProperty(b => b.AssignedToId, Uploader).SetProperty(b => b.DueDate, new DateOnly(2026, 12, 31)),
      ct);
    Db.ChangeTracker.Clear();

    Identity promotedId = await _service.PromoteAsync(sheets[0].Id, AliceTokens, ct);

    Db.ChangeTracker.Clear();
    Bundle promoted = await Db.Bundles.SingleAsync(b => b.Id == promotedId, ct);
    Assert.Equal((invoice.Id, received.Id), (promoted.DocumentTypeId, promoted.StatusId));
    Assert.Null(promoted.AssignedToId);
    Assert.Null(promoted.DueDate);
    Assert.Equal(paid.Id, (await Db.Bundles.SingleAsync(b => b.Id == bundle.Id, ct)).StatusId);
  }

  [Fact]
  public async Task PromoteAsync_MiddlePage_LeavesTheOtherSheetsWhereTheyAre()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(3, "user_alice");

    await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    IReadOnlyList<Sheet> remaining = await _sheetRepository.GetByBundleAsync(bundle.Id, TestContext.Current.CancellationToken);
    Assert.Equal([sheets[0].Id, sheets[2].Id], remaining.Select(s => s.Id));
    Assert.Equal([sheets[0].Position, sheets[2].Position], remaining.Select(s => s.Position));
  }

  [Fact]
  public async Task PromoteAsync_Sheet_NewBundleGetsANewNumberTheUploaderAndTheCurrentTime()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(2, "user_alice");

    Identity newBundleId = await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Bundle created = await Db.Bundles.SingleAsync(b => b.Id == newBundleId, TestContext.Current.CancellationToken);
    Bundle old = await Db.Bundles.SingleAsync(b => b.Id == bundle.Id, TestContext.Current.CancellationToken);
    Assert.Equal((500L, Uploader, MovedAt, MovedAt), (created.DocumentNumber, created.CreatedBy, created.CreatedAt, created.UpdatedAt));
    Assert.Equal((bundle.DocumentNumber, MovedAt), (old.DocumentNumber, old.UpdatedAt));
    Assert.Equal(1, _numbers.Allocated);
  }

  [Fact]
  public async Task PromoteAsync_Sheet_KeepsUploadFacts()
  {
    (_, List<Sheet> sheets) = await AddBundleAsync(2, "user_alice");

    await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet promoted = await Db.Sheets.SingleAsync(s => s.Id == sheets[1].Id, TestContext.Current.CancellationToken);
    Assert.Equal((UploadedAt, Uploader), (promoted.UploadedAt, promoted.UploadedBy));
  }

  [Fact]
  public async Task PromoteAsync_Sheet_WritesEventsForTheNewBundleTheOldBundleAndTheMovedSheet()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(3, "user_alice");
    long before = _ids.Count;

    Identity newBundleId = await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    // Ids in order: the new bundle, its one ACL row, then the three events.
    Db.ChangeTracker.Clear();
    List<OutboxMessage> messages = await Db.OutboxMessages.OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(SequentialIdGenerator.Expected(before + 1), newBundleId);
    Assert.All(messages, m => TestActors.AssertRecorded(TestActors.Person, MovedAt, m));
    Assert.Collection(
      messages,
      m =>
      {
        Assert.Equal((SequentialIdGenerator.Expected(before + 3), OutboxMessageTypes.BundleIndexed), (m.Id, m.Type));
        Assert.Equal(OutboxPayload.ForEntity(newBundleId), m.Payload);
      },
      m =>
      {
        // The old bundle lost a page, so its remaining sheets get the new page count (UI-30).
        Assert.Equal((SequentialIdGenerator.Expected(before + 4), OutboxMessageTypes.BundleIndexed), (m.Id, m.Type));
        Assert.Equal(OutboxPayload.ForEntity(bundle.Id), m.Payload);
      },
      m =>
      {
        Assert.Equal((SequentialIdGenerator.Expected(before + 5), OutboxMessageTypes.SheetIndexed), (m.Id, m.Type));

        // Names the bundle the sheet left, so the indexer deletes its old document.
        Assert.Equal(OutboxPayload.ForSheet(sheets[1].Id, bundle.Id), m.Payload);
      });
    Assert.All(messages, m => Assert.Equal(MovedAt.UtcDateTime, m.CreatedAt));
  }

  [Fact]
  public async Task PromoteAsync_OnlySheetOfItsBundle_ThrowsAndChangesNothing()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<InvalidOperationException>(() => _service.PromoteAsync(sheets[0].Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Equal(bundle.Id, (await Db.Sheets.SingleAsync(TestContext.Current.CancellationToken)).BundleId);
    Assert.Single(await Db.Bundles.ToListAsync(TestContext.Current.CancellationToken));
    Assert.Empty(await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, _numbers.Allocated);
  }

  [Fact]
  public async Task PromoteAsync_CallerWithoutAccess_ThrowsUnauthorizedAccessException()
  {
    (_, List<Sheet> sheets) = await AddBundleAsync(2, "user_bob");

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Single(await Db.Bundles.ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PromoteAsync_UnknownSheet_ThrowsKeyNotFoundException()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.PromoteAsync(Identity.FromGuid(Guid.NewGuid()), AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task MoveToBundleAsync_Sheet_AppendsAfterTheTargetsLastSheetAndTouchesBoth()
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(2, "user_alice");
    (Bundle target, List<Sheet> targetSheets) = await AddBundleAsync(3, "user_alice");

    await _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    IReadOnlyList<Sheet> targetNow = await _sheetRepository.GetByBundleAsync(target.Id, TestContext.Current.CancellationToken);
    Assert.Equal([.. targetSheets.Select(s => s.Id), sourceSheets[0].Id], targetNow.Select(s => s.Id));
    Assert.Equal(targetSheets[2].Position + SheetPositions.Step, targetNow[3].Position);
    Assert.Equal([sourceSheets[1].Position], (await _sheetRepository.GetByBundleAsync(source.Id, TestContext.Current.CancellationToken)).Select(s => s.Position));
    Assert.All(await Db.Bundles.ToListAsync(TestContext.Current.CancellationToken), b => Assert.Equal(MovedAt, b.UpdatedAt));
  }

  [Fact]
  public async Task MoveToBundleAsync_SourceSurvives_ReindexesBothBundlesAndNamesTheBundleTheSheetLeft()
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(2, "user_alice");
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");

    await _service.MoveToBundleAsync(sourceSheets[1].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    // Both bundles' sets of sheets changed, so both are re-indexed for their page counts (UI-30).
    Db.ChangeTracker.Clear();
    List<OutboxMessage> messages = await Db.OutboxMessages.OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(target.Id)),
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(source.Id)),
        (OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sourceSheets[1].Id, source.Id)),
      ],
      messages.Select(m => (m.Type, m.Payload)));
    Assert.All(messages, m => Assert.Equal(MovedAt.UtcDateTime, m.CreatedAt));
  }

  [Fact]
  public async Task MoveToBundleAsync_LastSheetOfItsBundle_DeletesThatBundleWithItsAcl()
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(1, "user_alice", "role_admin");
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");

    await _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Assert.False(await Db.Bundles.AnyAsync(b => b.Id == source.Id, TestContext.Current.CancellationToken));
    Assert.Empty(await _aclRepository.GetEntriesAsync(source.Id, TestContext.Current.CancellationToken));
    List<OutboxMessage> messages = await Db.OutboxMessages.OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(target.Id)),
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(source.Id)),
        (OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sourceSheets[0].Id, source.Id)),
      ],
      messages.Select(m => (m.Type, m.Payload)));
    Assert.All(messages, m => TestActors.AssertRecorded(TestActors.Person, MovedAt, m));
  }

  [Fact]
  public async Task MoveToBundleAsync_LastSheetOfABundleAnUploadWillStillFill_KeepsThatBundle()
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(1, "user_alice");
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");
    await new IngestionJobRepository(Db, _time).AddAsync(
      IngestionJob.Create(_ids.NewId(), _sourceFile.Id, source.Id, ownsSourceFile: false, ContentTypes.Pdf, UploadedAt, Uploader),
      TestContext.Current.CancellationToken);

    await _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Bundle kept = await Db.Bundles.SingleAsync(b => b.Id == source.Id, TestContext.Current.CancellationToken);
    Assert.Equal(MovedAt, kept.UpdatedAt);
    Assert.Equal(["user_alice"], (await _aclRepository.GetEntriesAsync(source.Id, TestContext.Current.CancellationToken)).Select(a => a.PrincipalToken));
    Assert.Equal(
      [
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(target.Id)),
        (OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(source.Id)),
        (OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sourceSheets[0].Id, source.Id)),
      ],
      (await Db.OutboxMessages.OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken)).Select(m => (m.Type, m.Payload)));
  }

  [Fact]
  public async Task MoveToBundleAsync_SameBundle_ThrowsArgumentException()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(2, "user_alice");

    await Assert.ThrowsAsync<ArgumentException>(() => _service.MoveToBundleAsync(sheets[0].Id, bundle.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("user_bob", "user_alice")]
  [InlineData("user_alice", "user_bob")]
  public async Task MoveToBundleAsync_NoAccessToOneBundle_ThrowsAndChangesNothing(string sourceToken, string targetToken)
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(1, sourceToken);
    (Bundle target, _) = await AddBundleAsync(1, targetToken);

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Equal(source.Id, (await Db.Sheets.SingleAsync(s => s.Id == sourceSheets[0].Id, TestContext.Current.CancellationToken)).BundleId);
    Assert.Empty(await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task MoveToBundleAsync_UnknownTarget_ThrowsKeyNotFoundException()
  {
    (_, List<Sheet> sheets) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.MoveToBundleAsync(sheets[0].Id, Identity.FromGuid(Guid.NewGuid()), AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task MoveToBundleAsync_UnknownSheet_ThrowsKeyNotFoundException()
  {
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.MoveToBundleAsync(Identity.FromGuid(Guid.NewGuid()), target.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PromoteAsync_CallerWithReadOnly_ThrowsUnauthorizedAccessException()
  {
    (_, List<Sheet> sheets) = await AddBundleAsync(2, new AccessEntry("user_alice", AccessLevel.Read, AclSource.Person));

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PromoteAsync_CallerWithWrite_CopiesEachEntryWithItsLevelAndSource()
  {
    (_, List<Sheet> sheets) = await AddBundleAsync(
      2,
      new AccessEntry("user_alice", AccessLevel.Write, AclSource.Person),
      new AccessEntry("user_owner", AccessLevel.Manage, AclSource.UploadDefault),
      new AccessEntry("group_staff", AccessLevel.Read, AclSource.UploadDefault));

    Identity newBundleId = await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    IReadOnlyList<Acl> copied = await _aclRepository.GetEntriesAsync(newBundleId, TestContext.Current.CancellationToken);
    Assert.Equal(
      new[] { ("group_staff", AccessLevel.Read, AclSource.UploadDefault), ("user_alice", AccessLevel.Write, AclSource.Person), ("user_owner", AccessLevel.Manage, AclSource.UploadDefault) },
      copied.Select(a => (a.PrincipalToken, a.Level, a.Source)).OrderBy(e => e.PrincipalToken, StringComparer.Ordinal));
  }

  [Theory]
  [InlineData(AccessLevel.Read, AccessLevel.Write)]
  [InlineData(AccessLevel.Write, AccessLevel.Read)]
  public async Task MoveToBundleAsync_ReadOnlyOnOneBundle_ThrowsAndChangesNothing(AccessLevel sourceLevel, AccessLevel targetLevel)
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(1, new AccessEntry("user_alice", sourceLevel, AclSource.Person));
    (Bundle target, _) = await AddBundleAsync(1, new AccessEntry("user_alice", targetLevel, AclSource.Person));

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Equal(source.Id, (await Db.Sheets.SingleAsync(s => s.Id == sourceSheets[0].Id, TestContext.Current.CancellationToken)).BundleId);
  }

  [Fact]
  public async Task MoveToBundleAsync_WriteOnBoth_MovesTheSheet()
  {
    (_, List<Sheet> sourceSheets) = await AddBundleAsync(2, new AccessEntry("user_alice", AccessLevel.Write, AclSource.Person));
    (Bundle target, _) = await AddBundleAsync(1, new AccessEntry("user_alice", AccessLevel.Write, AclSource.Person));

    await _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Assert.Equal(target.Id, (await Db.Sheets.SingleAsync(s => s.Id == sourceSheets[0].Id, TestContext.Current.CancellationToken)).BundleId);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task PromoteAsync_BundleWithTitleTypeAndTags_CopiesTheTagsAndTypeButNotTheTitle()
  {
    (Bundle bundle, List<Sheet> sheets) = await AddBundleAsync(2, "user_alice");
    (Identity typeId, Identity tagId) = await AddPropertiesAsync(bundle.Id);

    Identity newBundleId = await _service.PromoteAsync(sheets[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Bundle promoted = await _bundleRepository.GetByIdAsync(newBundleId, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Not promoted.");
    Assert.Equal(((Identity?)typeId, (string?)null, 1L), (promoted.DocumentTypeId, promoted.Title, promoted.PropertiesVersion));
    Assert.Equal([tagId], promoted.TagIds);
    BundleTag copied = await Db.BundleTags.AsNoTracking().SingleAsync(t => t.BundleId == newBundleId, TestContext.Current.CancellationToken);
    Assert.Equal((UploadedAt, TestPrincipals.Carol), (copied.AddedAt, copied.AddedBy));
    Bundle source = await _bundleRepository.GetByIdAsync(bundle.Id, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Gone.");
    Assert.Equal("Signed lease", source.Title);
    Assert.Equal([tagId], source.TagIds);
  }

  [Fact]
  public async Task MoveToBundleAsync_SheetIntoATaggedBundle_HasTheTargetsPropertiesAndNotItsOldOnes()
  {
    (Bundle source, List<Sheet> sourceSheets) = await AddBundleAsync(2, "user_alice");
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");
    (Identity typeId, Identity tagId) = await AddPropertiesAsync(target.Id);

    await _service.MoveToBundleAsync(sourceSheets[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet moved = await Db.Sheets.AsNoTracking().SingleAsync(s => s.Id == sourceSheets[0].Id, TestContext.Current.CancellationToken);
    Bundle home = await _bundleRepository.GetByIdAsync(moved.BundleId, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Gone.");
    Assert.Equal((target.Id, (Identity?)typeId, "Signed lease"), (home.Id, home.DocumentTypeId, home.Title));
    Assert.Equal([tagId], home.TagIds);
    Bundle left = await _bundleRepository.GetByIdAsync(source.Id, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Gone.");
    Assert.Empty(left.TagIds);
  }

  // Gives the bundle a title, a type and one tag, set up without the service under test.
  private async Task<(Identity TypeId, Identity TagId)> AddPropertiesAsync(Identity bundleId)
  {
    DocumentType type = DocumentType.Create(_ids.NewId(), "Contract " + bundleId.Value.ToString("N")[..6], null, UploadedAt, TestPrincipals.Alice);
    Tag tag = Tag.Create(_ids.NewId(), "Finance " + bundleId.Value.ToString("N")[..6], TagColor.Teal, null, UploadedAt, TestPrincipals.Alice);
    Db.DocumentTypes.Add(type);
    Db.Tags.Add(tag);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Bundle bundle = await Db.Bundles.SingleAsync(b => b.Id == bundleId, TestContext.Current.CancellationToken);
    bundle.ChangeProperties(new BundlePropertiesChange(true, "Signed lease", true, type.Id), UploadedAt, TestPrincipals.Alice);
    Db.BundleTags.Add(BundleTag.Create(bundleId, tag.Id, UploadedAt, TestPrincipals.Carol));
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return (type.Id, tag.Id);
  }

  private Task<(Bundle Bundle, List<Sheet> Sheets)> AddBundleAsync(int sheetCount, params string[] tokens) =>
    AddBundleAsync(sheetCount, AccessEntry.ForTokens(tokens, AccessLevel.Manage, AclSource.Person).ToArray());

  // A bundle with an ACL and sheets at the first positions, set up without the service under test.
  private async Task<(Bundle Bundle, List<Sheet> Sheets)> AddBundleAsync(int sheetCount, params AccessEntry[] entries)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastSetupNumber, UploadedAt, Uploader);
    Db.Bundles.Add(bundle);
    await Db.SaveChangesAsync();
    await _aclRepository.AddAsync(bundle.Id, entries, DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);

    List<Sheet> sheets = [];
    long position = SheetPositions.First;
    for (int i = 0; i < sheetCount; i++)
    {
      Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, _sourceFile.Id, i, UploadedAt, Uploader);
      Db.Sheets.Add(sheet);
      sheets.Add(sheet);
      position = SheetPositions.After(position);
    }

    await Db.SaveChangesAsync();
    Db.ChangeTracker.Clear();
    return (bundle, sheets);
  }

  [Fact]
  public async Task PromoteAndMove_PageWithABarcode_KeepsItForTheIndex()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (Bundle source, List<Sheet> sheets) = await AddBundleAsync(3, "user_alice");
    (Bundle target, _) = await AddBundleAsync(1, "user_alice");
    BarcodeCorners corners = new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2));
    Db.PageBarcodes.AddRange(sheets.Take(2).Select(s => PageBarcode.Create(s.SourceFileId, s.SourceIndex, 0, BarcodeType.Qr, "page " + s.SourceIndex, corners)));
    await Db.SaveChangesAsync(ct);

    Identity promoted = await _service.PromoteAsync(sheets[0].Id, AliceTokens, ct);
    await _service.MoveToBundleAsync(sheets[1].Id, target.Id, AliceTokens, ct);

    Db.ChangeTracker.Clear();
    Sheet promotedSheet = Assert.Single(await _sheetRepository.GetByBundleAsync(promoted, ct));
    Sheet movedSheet = (await _sheetRepository.GetByBundleAsync(target.Id, ct)).Single(s => s.Id == sheets[1].Id);
    Assert.Equal("page " + sheets[0].SourceIndex, Assert.Single(promotedSheet.Barcodes).Value);
    Assert.Equal("page " + sheets[1].SourceIndex, Assert.Single(movedSheet.Barcodes).Value);
  }
}