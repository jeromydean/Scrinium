using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

public sealed class SheetHierarchyServiceTests : IDisposable
{
  private static readonly string[] AliceTokens = ["user_alice"];
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset PromotedAt = new(2026, 12, 2, 9, 30, 0, TimeSpan.Zero);
  private const string Uploader = "bob";

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(PromotedAt);
  private readonly AclRepository _aclRepository;
  private readonly SheetRepository _sheetRepository;
  private readonly SheetHierarchyService _service;
  private readonly SourceFile _sourceFile;

  // Promotions draw from 500 up; bundles set up by the tests are numbered from 1.
  private readonly CountingDocumentNumberAllocator _numbers = new(first: 500);
  private long _lastSetupNumber;

  public SheetHierarchyServiceTests()
  {
    _aclRepository = new AclRepository(Db, _ids);
    _sheetRepository = new SheetRepository(Db, _aclRepository);
    _service = new SheetHierarchyService(Db, _sheetRepository, _aclRepository, new OutboxRepository(Db, _ids, _time), _numbers, _ids, _time);
    _sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 10);
    Db.SourceFiles.Add(_sourceFile);
    Db.SaveChanges();
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task PromoteAsync_Child_BecomesRootWithCopyOfOldRootsAcl()
  {
    (Sheet root, List<Sheet> children) = await AddBundleAsync(3, "user_alice", "role_admin");

    await _service.PromoteAsync(children[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet promoted = await Db.Sheets.SingleAsync(s => s.Id == children[1].Id, TestContext.Current.CancellationToken);
    Assert.Null(promoted.ParentSheetId);
    Assert.Equal(0, promoted.SequenceNumber);
    Assert.Equal(["role_admin", "user_alice"], (await _aclRepository.GetTokensForResourceAsync(promoted.Id, TestContext.Current.CancellationToken)).Order());
    Assert.Equal(["role_admin", "user_alice"], (await _aclRepository.GetTokensForResourceAsync(root.Id, TestContext.Current.CancellationToken)).Order());
  }

  [Fact]
  public async Task PromoteAsync_MiddleChild_IndexEventsTakeTheGeneratorsIdsAndTheCurrentTime()
  {
    (_, List<Sheet> children) = await AddBundleAsync(3, "user_alice");
    long before = _ids.Count;

    await _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    // The promoted sheet's ACL row takes the first id; its event and the two moved siblings' follow.
    Db.ChangeTracker.Clear();
    Assert.Equal(SequentialIdGenerator.Expected(before + 1), (await Db.Acls.SingleAsync(a => a.ResourceId == children[0].Id, TestContext.Current.CancellationToken)).Id);
    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken);
    Dictionary<Identity, Identity> messageIdBySheet = messages.ToDictionary(
      EntityIdOf,
      m => m.Id);
    Assert.Equal(SequentialIdGenerator.Expected(before + 2), messageIdBySheet[children[0].Id]);
    Assert.Equal(SequentialIdGenerator.Expected(before + 3), messageIdBySheet[children[1].Id]);
    Assert.Equal(SequentialIdGenerator.Expected(before + 4), messageIdBySheet[children[2].Id]);
    Assert.All(messages, m => Assert.Equal(PromotedAt.UtcDateTime, m.CreatedAt));
  }

  [Fact]
  public async Task PromoteAsync_Child_AllocatesANewNumberAndKeepsTheOldRootsNumber()
  {
    (Sheet root, List<Sheet> children) = await AddBundleAsync(2, "user_alice");

    await _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet promoted = await Db.Sheets.SingleAsync(s => s.Id == children[0].Id, TestContext.Current.CancellationToken);
    Sheet oldRoot = await Db.Sheets.SingleAsync(s => s.Id == root.Id, TestContext.Current.CancellationToken);
    Assert.Equal(500, promoted.DocumentNumber);
    Assert.Equal(root.DocumentNumber, oldRoot.DocumentNumber);
    Assert.Equal(1, _numbers.Allocated);
  }

  [Fact]
  public async Task PromoteAsync_Child_KeepsUploadFacts()
  {
    (_, List<Sheet> children) = await AddBundleAsync(1, "user_alice");

    await _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet promoted = await Db.Sheets.SingleAsync(s => s.Id == children[0].Id, TestContext.Current.CancellationToken);
    Assert.Equal((UploadedAt, Uploader), (promoted.UploadedAt, promoted.UploadedBy));
  }

  [Fact]
  public async Task PromoteAsync_MiddleChild_ClosesTheGapInTheOldBundle()
  {
    (Sheet root, List<Sheet> children) = await AddBundleAsync(3, "user_alice");

    await _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    IReadOnlyList<Sheet> remaining = await _sheetRepository.GetChildrenAsync(root.Id, TestContext.Current.CancellationToken);
    Assert.Equal([children[1].Id, children[2].Id], remaining.Select(s => s.Id));
    Assert.Equal([1, 2], remaining.Select(s => s.SequenceNumber));
  }

  [Fact]
  public async Task PromoteAsync_FirstOfManyChildren_ShiftsEverySiblingWithoutDuplicatePositions()
  {
    // The SQLite schema has the unique (ParentSheetId, SequenceNumber) index, so a renumbering
    // order that collides would throw DbUpdateException here.
    (Sheet root, List<Sheet> children) = await AddBundleAsync(5, "user_alice");

    await _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    IReadOnlyList<Sheet> remaining = await _sheetRepository.GetChildrenAsync(root.Id, TestContext.Current.CancellationToken);
    Assert.Equal(children.Skip(1).Select(s => s.Id), remaining.Select(s => s.Id));
    Assert.Equal([1, 2, 3, 4], remaining.Select(s => s.SequenceNumber));
  }

  [Fact]
  public async Task PromoteAsync_Child_ReindexesOnlyThePromotedAndMovedSheets()
  {
    (_, List<Sheet> children) = await AddBundleAsync(3, "user_alice");

    await _service.PromoteAsync(children[1].Id, AliceTokens, TestContext.Current.CancellationToken);

    Assert.Equal(
      new[] { children[1].Id, children[2].Id }.OrderBy(i => i.Value),
      (await IndexedSheetIdsAsync()).OrderBy(i => i.Value));
  }

  [Fact]
  public async Task PromoteAsync_Root_ThrowsInvalidOperationException()
  {
    (Sheet root, _) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<InvalidOperationException>(() => _service.PromoteAsync(root.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PromoteAsync_NoAccessToBundle_ThrowsAndChangesNothing()
  {
    (_, List<Sheet> children) = await AddBundleAsync(1, "user_bob");

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.PromoteAsync(children[0].Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.NotNull((await Db.Sheets.SingleAsync(s => s.Id == children[0].Id, TestContext.Current.CancellationToken)).ParentSheetId);
    Assert.Empty(await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, _numbers.Allocated);
  }

  [Fact]
  public async Task PromoteAsync_UnknownSheet_ThrowsKeyNotFoundException()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.PromoteAsync(Identity.FromGuid(Guid.NewGuid()), AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DemoteAsync_LoneRoot_BecomesLastChildAndLosesItsAcl()
  {
    (Sheet target, _) = await AddBundleAsync(2, "user_alice");
    (Sheet lone, _) = await AddBundleAsync(0, "user_alice", "role_finance");

    await _service.DemoteAsync(lone.Id, target.Id, AliceTokens, TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Sheet demoted = await Db.Sheets.SingleAsync(s => s.Id == lone.Id, TestContext.Current.CancellationToken);
    Assert.Equal(target.Id, demoted.ParentSheetId);
    Assert.Equal(3, demoted.SequenceNumber);
    Assert.Null(demoted.DocumentNumber);
    Assert.Equal((UploadedAt, Uploader), (demoted.UploadedAt, demoted.UploadedBy));
    Assert.Empty(await _aclRepository.GetTokensForResourceAsync(lone.Id, TestContext.Current.CancellationToken));
    Assert.Equal([lone.Id], await IndexedSheetIdsAsync());
  }

  [Fact]
  public async Task DemoteAsync_RootWithChildren_ThrowsInvalidOperationException()
  {
    (Sheet target, _) = await AddBundleAsync(0, "user_alice");
    (Sheet parent, _) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DemoteAsync(parent.Id, target.Id, AliceTokens, TestContext.Current.CancellationToken));

    Db.ChangeTracker.Clear();
    Assert.Null((await Db.Sheets.SingleAsync(s => s.Id == parent.Id, TestContext.Current.CancellationToken)).ParentSheetId);
  }

  [Fact]
  public async Task DemoteAsync_Child_ThrowsInvalidOperationException()
  {
    (Sheet target, _) = await AddBundleAsync(0, "user_alice");
    (_, List<Sheet> children) = await AddBundleAsync(1, "user_alice");

    await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DemoteAsync(children[0].Id, target.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DemoteAsync_NewRootIsAChild_ThrowsArgumentException()
  {
    (_, List<Sheet> children) = await AddBundleAsync(1, "user_alice");
    (Sheet lone, _) = await AddBundleAsync(0, "user_alice");

    await Assert.ThrowsAsync<ArgumentException>(() => _service.DemoteAsync(lone.Id, children[0].Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DemoteAsync_UnderItself_ThrowsArgumentException()
  {
    (Sheet lone, _) = await AddBundleAsync(0, "user_alice");

    await Assert.ThrowsAsync<ArgumentException>(() => _service.DemoteAsync(lone.Id, lone.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("user_bob", "user_alice")]
  [InlineData("user_alice", "user_bob")]
  public async Task DemoteAsync_NoAccessToEitherBundle_ThrowsUnauthorizedAccessException(string sheetToken, string targetToken)
  {
    (Sheet target, _) = await AddBundleAsync(0, targetToken);
    (Sheet lone, _) = await AddBundleAsync(0, sheetToken);

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.DemoteAsync(lone.Id, target.Id, AliceTokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DemoteAsync_UnknownNewRoot_ThrowsKeyNotFoundException()
  {
    (Sheet lone, _) = await AddBundleAsync(0, "user_alice");

    await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DemoteAsync(lone.Id, Identity.FromGuid(Guid.NewGuid()), AliceTokens, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<(Sheet Root, List<Sheet> Children)> AddBundleAsync(int childCount, params string[] tokens)
  {
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), ++_lastSetupNumber, _sourceFile.Id, 0, UploadedAt, Uploader);
    await _sheetRepository.AddAsync(root);
    await _aclRepository.AddAsync(root.Id, tokens);

    List<Sheet> children = [];
    for (int i = 1; i <= childCount; i++)
    {
      Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, i, _sourceFile.Id, i, UploadedAt, Uploader);
      await _sheetRepository.AddAsync(child);
      children.Add(child);
    }

    return (root, children);
  }

  private async Task<List<Identity>> IndexedSheetIdsAsync()
  {
    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync();
    Assert.All(messages, m => Assert.Equal(OutboxMessageTypes.SheetIndexed, m.Type));
    return messages
      .Select(m => OutboxPayload.TryReadEntityId(m.Payload, out Identity? id) ? id : null)
      .OfType<Identity>()
      .ToList();
  }

  private static Identity EntityIdOf(OutboxMessage message) =>
    OutboxPayload.TryReadEntityId(message.Payload, out Identity? id) && id is not null
      ? id
      : throw new InvalidOperationException("The outbox payload names no entity.");
}