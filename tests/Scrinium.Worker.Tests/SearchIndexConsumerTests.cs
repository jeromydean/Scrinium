using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SearchIndexConsumerTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTime CreatedAt = UploadedAt.UtcDateTime;
  private static readonly string Hash = new('a', 64);

  private readonly Dictionary<Identity, Sheet> _sheetRows = new();
  private readonly Dictionary<Identity, Bundle> _bundleRows = new();
  private readonly Dictionary<Identity, SourceFile> _fileRows = new();
  private readonly Dictionary<Identity, IReadOnlyList<SourceFileMetadata>> _metadataRows = new();
  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<IBundleRepository> _bundles = new();
  private readonly Mock<ISourceFileRepository> _files = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly Mock<IIndexWriteLock> _writeLock = new();
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly SearchMappingState _mapping = new();
  private readonly FakeTimeProvider _time = new(UploadedAt);
  private readonly SearchOutagePause _pause;
  private readonly List<SearchIndexBatch> _updates = [];
  private readonly List<IndexTargets> _targets = [];
  private readonly List<IReadOnlyCollection<Identity>> _lockedKeys = [];
  private readonly List<string> _steps = [];
  private readonly SearchIndexConsumer _consumer;
  private long _lastNumber;

  public SearchIndexConsumerTests()
  {
    _pause = new SearchOutagePause(_time);
    _sheets.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
      {
        _steps.Add("read");
        return Pick(_sheetRows, ids);
      });
    _sheets.Setup(r => r.GetKeysInBundlesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyList<SheetDocumentKey>)_sheetRows.Values.Where(s => ids.Contains(s.BundleId)).Select(s => new SheetDocumentKey(s.BundleId, s.Id)).ToList());
    _sheets.Setup(r => r.GetKeysAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyList<SheetDocumentKey>)Pick(_sheetRows, ids).Select(s => new SheetDocumentKey(s.BundleId, s.Id)).ToList());
    _sheets.Setup(r => r.CountInBundlesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyDictionary<Identity, int>)_sheetRows.Values.Where(s => ids.Contains(s.BundleId)).GroupBy(s => s.BundleId).ToDictionary(g => g.Key, g => g.Count()));
    _bundles.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => Pick(_bundleRows, ids));
    _files.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => Pick(_fileRows, ids));
    _files.Setup(r => r.GetMetadataForFilesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>>)ids.Where(_metadataRows.ContainsKey).ToDictionary(id => id, id => _metadataRows[id]));
    _search.Setup(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .Callback<SearchIndexBatch, IndexTargets, CancellationToken>((batch, targets, _) =>
      {
        _steps.Add("update");
        _updates.Add(batch);
        _targets.Add(targets);
      })
      .Returns(Task.CompletedTask);
    _rebuilds.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        _steps.Add("rebuild");
        return null;
      });
    _writeLock.Setup(l => l.AcquireAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> keys, CancellationToken _) =>
      {
        _steps.Add("acquire");
        _lockedKeys.Add(keys.ToList());
        return new RecordingRelease(_steps);
      });
    _mapping.SetUpToDate();
    _consumer = CreateConsumer();
  }

  [Fact]
  public void Name_Always_IsTheSearchIndexerSubscription()
  {
    Assert.Equal(OutboxSubscriptions.SearchIndexer, _consumer.Name);
  }

  [Fact]
  public async Task HandleBatchAsync_MixedBatch_SendsOneUpdateWithExistingSheetsAsUpsertsAndMissingOnesAsDeletes()
  {
    Bundle bundle = AddBundle();
    Sheet sheet = AddSheet(bundle, AddOriginal("a.pdf"));
    SheetDocumentKey gone = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()));
    SheetDocumentKey removed = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()));
    OutboxMessage indexSheet = Indexed(sheet);
    OutboxMessage indexGone = SheetEvent(OutboxMessageTypes.SheetIndexed, gone);
    OutboxMessage remove = SheetEvent(OutboxMessageTypes.SheetRemoved, removed);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(indexSheet, indexGone, remove);

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Same(sheet, Assert.Single(batch.Sheets).Sheet);
    Assert.Equal([gone, removed], batch.SheetDeletes);
    Assert.Empty(batch.BundleDeletes);
    Assert.Equal([DeliveryOutcome.Success(indexSheet.Id), DeliveryOutcome.Success(indexGone.Id), DeliveryOutcome.Success(remove.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleOfThreeSheets_WritesThePageCountOnEachSheet()
  {
    Bundle bundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet first = AddSheet(bundle, file);
    AddSheet(bundle, file);
    AddSheet(bundle, file);
    Sheet alone = AddSheet(AddBundle(), AddOriginal("b.pdf"));

    await HandleAsync(Indexed(first), Indexed(alone));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal(3, batch.Sheets.Single(e => e.Sheet.Id == first.Id).PageCount);
    Assert.Equal(1, batch.Sheets.Single(e => e.Sheet.Id == alone.Id).PageCount);
  }

  [Fact]
  public async Task HandleBatchAsync_RemovedMessageForASheetThatStillExists_IndexesIt()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetRemoved, new SheetDocumentKey(sheet.BundleId, sheet.Id)));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Same(sheet, Assert.Single(batch.Sheets).Sheet);
    Assert.Empty(batch.SheetDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_Sheet_IndexesItWithItsBundlesNumberFileAndMetadataAndDeletesNothing()
  {
    Bundle bundle = AddBundle(number: 10423);
    SourceFile file = AddOriginal("Invoice.pdf");
    Sheet sheet = AddSheet(bundle, file);
    _metadataRows[file.Id] = [SourceFileMetadata.Create(file.Id, 0, "author", "Doe"), SourceFileMetadata.Create(file.Id, 1, "keyword", "tax")];

    await HandleAsync(Indexed(sheet));

    SheetIndexEntry indexed = SingleUpsert();
    Assert.Same(sheet, indexed.Sheet);
    Assert.Equal(10423, indexed.DocumentNumber);
    Assert.Same(file, indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("author", "Doe"), new MetadataEntry("keyword", "tax")], indexed.Metadata);
    Assert.Empty(Assert.Single(_updates).SheetDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_Sheet_CarriesItsBundlesAccessTokens()
  {
    Bundle bundle = AddBundle();
    bundle.SetAccess(AccessEntry.ForTokens(["user:alice", "group:finance"], AccessLevel.Manage, AclSource.Person));
    Sheet sheet = AddSheet(bundle, AddOriginal("a.pdf"));

    await HandleAsync(Indexed(sheet));

    Assert.Equal(["user:alice", "group:finance"], SingleUpsert().AccessTokens);
  }

  [Fact]
  public async Task HandleBatchAsync_MovedSheet_CarriesItsNewBundlesTokensNotTheOldOnes()
  {
    Bundle oldBundle = AddBundle();
    oldBundle.SetAccess(AccessEntry.ForTokens(["user:alice"], AccessLevel.Manage, AclSource.Person));
    Bundle newBundle = AddBundle();
    newBundle.SetAccess(AccessEntry.ForTokens(["user:bob"], AccessLevel.Manage, AclSource.Person));
    Sheet sheet = AddSheet(newBundle, AddOriginal("a.pdf"));

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(oldBundle.Id, sheet.Id)));

    Assert.Equal(["user:bob"], SingleUpsert().AccessTokens);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetOfABundleWithoutTokens_CarriesNoTokens()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(Indexed(sheet));

    Assert.Empty(SingleUpsert().AccessTokens);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetsOfOneBundle_LoadTheBundleOnce()
  {
    Bundle bundle = AddBundle(number: 77);
    SourceFile file = AddOriginal("a.pdf");
    Sheet first = AddSheet(bundle, file, position: 1024);
    Sheet second = AddSheet(bundle, file, position: 2048);

    await HandleAsync(Indexed(first), Indexed(second));

    Assert.All(Assert.Single(_updates).Sheets, e => Assert.Equal(77, e.DocumentNumber));
    _bundles.Verify(r => r.GetByIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { bundle.Id })), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_MovedSheet_IsIndexedUnderItsNewBundleAndItsOldDocumentDeleted()
  {
    Bundle oldBundle = AddBundle();
    Bundle newBundle = AddBundle(number: 900);
    Sheet sheet = AddSheet(newBundle, AddOriginal("a.pdf"));

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(oldBundle.Id, sheet.Id)));

    SearchIndexBatch batch = Assert.Single(_updates);
    SheetIndexEntry indexed = Assert.Single(batch.Sheets);
    Assert.Equal((newBundle.Id, 900L), (indexed.Sheet.BundleId, indexed.DocumentNumber));
    Assert.Equal([new SheetDocumentKey(oldBundle.Id, sheet.Id)], batch.SheetDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_TwoMovesOfOneSheet_DeletesBothOldDocumentsAndIndexesItOnce()
  {
    Identity first = Identity.FromGuid(Guid.NewGuid());
    Identity second = Identity.FromGuid(Guid.NewGuid());
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(
      SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(first, sheet.Id)),
      SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(second, sheet.Id)));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Same(sheet, Assert.Single(batch.Sheets).Sheet);
    Assert.Equal([new SheetDocumentKey(first, sheet.Id), new SheetDocumentKey(second, sheet.Id)], batch.SheetDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetMovedAwayAndBack_DeletesOnlyTheDocumentOfTheBundleItLeft()
  {
    Identity visited = Identity.FromGuid(Guid.NewGuid());
    Bundle home = AddBundle();
    Sheet sheet = AddSheet(home, AddOriginal("a.pdf"));

    await HandleAsync(
      SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(home.Id, sheet.Id)),
      SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(visited, sheet.Id)));

    Assert.Equal([new SheetDocumentKey(visited, sheet.Id)], Assert.Single(_updates).SheetDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleIndexedForAnExistingBundle_ReindexesItsSheetsWithItsCurrentTokens()
  {
    Bundle bundle = AddBundle(number: 42);
    bundle.SetAccess(AccessEntry.ForTokens(["group:finance"], AccessLevel.Manage, AclSource.Person));
    SourceFile file = AddOriginal("a.pdf");
    Sheet first = AddSheet(bundle, file, position: 1024);
    Sheet second = AddSheet(bundle, file, position: 2048);
    AddSheet(AddBundle(), file);
    OutboxMessage message = BundleEvent(bundle.Id);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal(new HashSet<Identity> { first.Id, second.Id }, batch.Sheets.Select(e => e.Sheet.Id).ToHashSet());
    Assert.All(batch.Sheets, e => Assert.Equal(["group:finance"], e.AccessTokens));
    Assert.All(batch.Sheets, e => Assert.Equal(42, e.DocumentNumber));
    Assert.Empty(batch.SheetDeletes);
    Assert.Empty(batch.BundleDeletes);
    Assert.Equal([DeliveryOutcome.Success(message.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleIndexedForAnEmptyBundle_DeletesOnlyItsEntryAndSucceeds()
  {
    Bundle bundle = AddBundle();
    OutboxMessage message = BundleEvent(bundle.Id);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal([bundle.Id], batch.BundleEntryDeletes);
    Assert.Empty(batch.Sheets);
    Assert.Empty(batch.Bundles);
    Assert.Empty(batch.SheetDeletes);
    Assert.Empty(batch.BundleDeletes);
    Assert.Equal([DeliveryOutcome.Success(message.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleIndexedForADeletedBundle_DeletesItsSheets()
  {
    Identity deleted = Identity.FromGuid(Guid.NewGuid());

    await HandleAsync(BundleEvent(deleted));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Empty(batch.Sheets);
    Assert.Equal([deleted], batch.BundleDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetInTheBatchAndInItsBundle_IsWrittenOnce()
  {
    Bundle bundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet own = AddSheet(bundle, file, position: 1024);
    Sheet other = AddSheet(bundle, file, position: 2048);

    await HandleAsync(Indexed(own), BundleEvent(bundle.Id));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal(2, batch.Sheets.Count);
    Assert.Single(batch.Sheets, e => e.Sheet.Id == own.Id);
    Assert.Single(batch.Sheets, e => e.Sheet.Id == other.Id);
    _sheets.Verify(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()), Times.Once);
    _bundles.Verify(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleWithASheetMissingItsFile_FailsTheBundleMessage()
  {
    Bundle bundle = AddBundle();
    AddSheet(bundle, AddOriginal("a.pdf"), position: 1024);
    Sheet orphan = AddSheet(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 2048, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, TestPrincipals.Alice));
    OutboxMessage message = BundleEvent(bundle.Id);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Failure(message.Id, $"Source file {orphan.SourceFileId.Value} of sheet {orphan.Id.Value} was not found.")], outcomes);
    Assert.Empty(_updates);
  }

  [Fact]
  public async Task HandleBatchAsync_BundleIndexed_LocksTheBundleOnly()
  {
    Bundle bundle = AddBundle();
    AddSheet(bundle, AddOriginal("a.pdf"));

    await HandleAsync(BundleEvent(bundle.Id));

    Assert.Equal([bundle.Id], Assert.Single(_lockedKeys));
  }

  [Fact]
  public async Task HandleBatchAsync_Batch_LocksItsBundlesBeforeReadingAndReleasesAfterTheUpdate()
  {
    Bundle bundle = AddBundle();
    Sheet sheet = AddSheet(bundle, AddOriginal("a.pdf"));
    Identity otherBundle = Identity.FromGuid(Guid.NewGuid());

    await HandleAsync(Indexed(sheet), Indexed(sheet), BundleEvent(otherBundle));

    Assert.Equal(["acquire", "read", "rebuild", "update", "release"], _steps);
    Assert.Equal([bundle.Id, otherBundle], Assert.Single(_lockedKeys));
  }

  [Fact]
  public async Task HandleBatchAsync_UpdateIsCancelled_StillReleasesTheLock()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    using (CancellationTokenSource cts = new())
    {
      _search.Setup(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
        .Callback(cts.Cancel)
        .ThrowsAsync(new OperationCanceledException());

      await Assert.ThrowsAsync<OperationCanceledException>(() => _consumer.HandleBatchAsync([Indexed(sheet)], cts.Token));
    }

    Assert.Equal(["acquire", "read", "rebuild", "release"], _steps);
  }

  [Fact]
  public async Task HandleBatchAsync_ReadFails_StillReleasesTheLock()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    _files.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidOperationException("database gone"));

    await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(Indexed(sheet)));

    Assert.Equal(["acquire", "read", "release"], _steps);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetOnAConversion_FollowsConvertedFromIdToTheOriginalAndItsMetadata()
  {
    SourceFile original = AddFile(SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "Report.docx", ContentTypes.Docx, 1234, Hash, null));
    SourceFile conversion = AddFile(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob2", 900, new string('b', 64), 2));
    _metadataRows[original.Id] = [SourceFileMetadata.Create(original.Id, 0, "title", "Q1")];
    Sheet sheet = AddSheet(AddBundle(), conversion);

    await HandleAsync(Indexed(sheet));

    SheetIndexEntry indexed = SingleUpsert();
    Assert.Same(original, indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("title", "Q1")], indexed.Metadata);
  }

  [Fact]
  public async Task HandleBatchAsync_FileWithoutMetadata_IndexesWithNoPairs()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(Indexed(sheet));

    Assert.Empty(SingleUpsert().Metadata);
  }

  [Fact]
  public async Task HandleBatchAsync_SameSheetTwice_IndexesItOnceAndBothMessagesSucceed()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    OutboxMessage first = Indexed(sheet);
    OutboxMessage second = Indexed(sheet);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(first, second);

    Assert.Same(sheet, SingleUpsert().Sheet);
    Assert.Equal([DeliveryOutcome.Success(first.Id), DeliveryOutcome.Success(second.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_MissingSourceFile_FailsOnlyThatMessage()
  {
    Bundle bundle = AddBundle();
    Sheet good = AddSheet(bundle, AddOriginal("a.pdf"), position: 1024);
    Identity missingFileId = Identity.FromGuid(Guid.NewGuid());
    Sheet bad = AddSheet(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 2048, missingFileId, 0, UploadedAt, TestPrincipals.Alice));
    OutboxMessage badMessage = Indexed(bad);
    OutboxMessage goodMessage = Indexed(good);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(badMessage, goodMessage);

    Assert.False(outcomes[0].Succeeded);
    Assert.Contains(missingFileId.Value.ToString(), outcomes[0].Error, StringComparison.Ordinal);
    Assert.Equal(DeliveryOutcome.Success(goodMessage.Id), outcomes[1]);
    Assert.Same(good, SingleUpsert().Sheet);
  }

  [Fact]
  public async Task HandleBatchAsync_MissingOriginalOfAConversion_FailsOnlyThatMessage()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "Report.docx", "application/msword", 10, Hash, null);
    SourceFile conversion = AddFile(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob2", 900, new string('b', 64), 2));
    Sheet bad = AddSheet(AddBundle(), conversion);
    OutboxMessage badMessage = Indexed(bad);
    OutboxMessage removal = SheetEvent(OutboxMessageTypes.SheetRemoved, new SheetDocumentKey(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid())));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(badMessage, removal);

    Assert.False(outcomes[0].Succeeded);
    Assert.Contains(original.Id.Value.ToString(), outcomes[0].Error, StringComparison.Ordinal);
    Assert.Equal(DeliveryOutcome.Success(removal.Id), outcomes[1]);
    Assert.Empty(Assert.Single(_updates).Sheets);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetWhoseBundleIsMissing_FailsThatMessage()
  {
    Bundle unsaved = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, UploadedAt, TestPrincipals.Alice);
    Sheet sheet = AddSheet(unsaved, AddOriginal("a.pdf"));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(Indexed(sheet));

    DeliveryOutcome outcome = Assert.Single(outcomes);
    Assert.False(outcome.Succeeded);
    Assert.Contains(unsaved.Id.Value.ToString(), outcome.Error, StringComparison.Ordinal);
    Assert.Empty(_updates);
  }

  [Fact]
  public async Task HandleBatchAsync_OnlySheetHasAMissingFile_SendsNoUpdate()
  {
    Bundle bundle = AddBundle();
    Sheet bad = AddSheet(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, TestPrincipals.Alice));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(Indexed(bad));

    Assert.False(Assert.Single(outcomes).Succeeded);
    Assert.Empty(_updates);
  }

  [Theory]
  [InlineData(OutboxMessageTypes.SheetIndexed, "")]
  [InlineData(OutboxMessageTypes.SheetIndexed, "{}")]
  [InlineData(OutboxMessageTypes.SheetIndexed, "not json")]
  [InlineData(OutboxMessageTypes.SheetIndexed, "{\"id\":\"11111111-2222-3333-4444-555555555555\"}")]
  [InlineData(OutboxMessageTypes.SheetRemoved, "{}")]
  [InlineData(OutboxMessageTypes.BundleIndexed, "{}")]
  [InlineData(OutboxMessageTypes.BundleIndexed, "not json")]
  public async Task HandleBatchAsync_InvalidPayload_FailsOnlyThatMessage(string type, string payload)
  {
    OutboxMessage invalid = new(Identity.FromGuid(Guid.NewGuid()), type, payload, CreatedAt, TestActors.System, CreatedAt);
    OutboxMessage removal = SheetEvent(OutboxMessageTypes.SheetRemoved, new SheetDocumentKey(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid())));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(invalid, removal);

    Assert.Equal([DeliveryOutcome.Failure(invalid.Id, $"Invalid {type} payload."), DeliveryOutcome.Success(removal.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_IndexRejectsTheBatch_RetriesEachEntityAndFailsOnlyTheRejectedOnesMessages()
  {
    Bundle bundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet good = AddSheet(bundle, file, position: 1024);
    Sheet bad = AddSheet(bundle, file, position: 2048);
    Identity deletedBundle = Identity.FromGuid(Guid.NewGuid());
    _search.Setup(s => s.UpdateAsync(It.Is<SearchIndexBatch>(b => b.Sheets.Any(e => e.Sheet.Id == bad.Id)), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("The index said no."));
    OutboxMessage goodMessage = Indexed(good);
    OutboxMessage badMessage = Indexed(bad);
    OutboxMessage badAgain = Indexed(bad);
    OutboxMessage bundleMessage = BundleEvent(deletedBundle);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(goodMessage, badMessage, badAgain, bundleMessage);

    Assert.Equal(
      [
        DeliveryOutcome.Success(goodMessage.Id),
        DeliveryOutcome.Failure(badMessage.Id, "The index said no."),
        DeliveryOutcome.Failure(badAgain.Id, "The index said no."),
        DeliveryOutcome.Success(bundleMessage.Id),
      ],
      outcomes);

    // The batch, then the two sheets, the deleted bundle and the entry of the sheets' bundle.
    _search.Verify(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()), Times.Exactly(5));
    Assert.Contains(_updates, u => u.Sheets.Count == 1 && u.Sheets[0].Sheet.Id == good.Id && u.BundleDeletes.Count == 0);
    Assert.Contains(_updates, u => u.Sheets.Count == 0 && u.BundleDeletes.SequenceEqual(new[] { deletedBundle }));
  }

  [Fact]
  public async Task HandleBatchAsync_IndexRejectsASingleSheet_FailsItWithoutARetry()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    _search.Setup(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("The index is down."));
    OutboxMessage message = Indexed(sheet);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Failure(message.Id, "The index is down.")], outcomes);
    _search.Verify(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_UnknownType_FailsThatMessageWithoutLocking()
  {
    OutboxSubscriptions subscriptions = new(new Dictionary<string, IReadOnlyList<string>> { ["SomethingElse"] = [OutboxSubscriptions.SearchIndexer] });
    OutboxMessage other = new(Identity.FromGuid(Guid.NewGuid()), "SomethingElse", OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), CreatedAt, TestActors.System, CreatedAt, subscriptions);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(other);

    DeliveryOutcome outcome = Assert.Single(outcomes);
    Assert.False(outcome.Succeeded);
    Assert.Contains("SomethingElse", outcome.Error, StringComparison.Ordinal);
    Assert.Empty(_updates);
    Assert.Empty(_lockedKeys);
  }

  [Fact]
  public async Task HandleBatchAsync_EmptyBatch_ReturnsNoOutcomesAndTouchesNothing()
  {
    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync();

    Assert.Empty(outcomes);
    Assert.Empty(_steps);
  }

  [Fact]
  public void Constructor_NullDependency_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clauses.
    SheetIndexEntryBuilder builder = new(_files.Object, _sheets.Object);
    Assert.Throws<ArgumentNullException>(() => new SearchIndexConsumer(_sheets.Object, null!, builder, _search.Object, _writeLock.Object, _rebuilds.Object, _mapping, _pause, NullLogger<SearchIndexConsumer>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexConsumer(_sheets.Object, _bundles.Object, builder, _search.Object, null!, _rebuilds.Object, _mapping, _pause, NullLogger<SearchIndexConsumer>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexConsumer(_sheets.Object, _bundles.Object, builder, _search.Object, _writeLock.Object, null!, _mapping, _pause, NullLogger<SearchIndexConsumer>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexConsumer(_sheets.Object, _bundles.Object, builder, _search.Object, _writeLock.Object, _rebuilds.Object, null!, _pause, NullLogger<SearchIndexConsumer>.Instance));
    Assert.Throws<ArgumentNullException>(() => new SearchIndexConsumer(_sheets.Object, _bundles.Object, builder, _search.Object, _writeLock.Object, _rebuilds.Object, _mapping, null!, NullLogger<SearchIndexConsumer>.Instance));
  }

  [Fact]
  public async Task HandleBatchAsync_SheetAddedToAnExistingBundle_RewritesTheEntryWithEverySheetInPositionOrder()
  {
    Bundle bundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet last = AddSheet(bundle, file, position: 3072);
    Sheet first = AddSheet(bundle, file, position: 1024);
    Sheet added = AddSheet(bundle, AddOriginal("b.pdf"), position: 2048);

    await HandleAsync(Indexed(added));

    SearchIndexBatch batch = Assert.Single(_updates);
    BundleIndexEntry entry = Assert.Single(batch.Bundles);
    Assert.Equal(bundle.Id, entry.BundleId);
    Assert.Equal([first.Id, added.Id, last.Id], entry.Sheets.Select(e => e.Sheet.Id));
    Assert.Equal([added.Id], batch.Sheets.Select(e => e.Sheet.Id));
  }

  [Fact]
  public async Task HandleBatchAsync_MovedSheet_RewritesTheEntriesOfBothBundles()
  {
    Bundle oldBundle = AddBundle();
    Bundle newBundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet left = AddSheet(oldBundle, file);
    Sheet moved = AddSheet(newBundle, file);

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(oldBundle.Id, moved.Id)));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal([left.Id], batch.Bundles.Single(b => b.BundleId == oldBundle.Id).Sheets.Select(e => e.Sheet.Id));
    Assert.Equal([moved.Id], batch.Bundles.Single(b => b.BundleId == newBundle.Id).Sheets.Select(e => e.Sheet.Id));
    Assert.Superset(new HashSet<Identity> { oldBundle.Id, newBundle.Id }, Assert.Single(_lockedKeys).ToHashSet());
  }

  [Fact]
  public async Task HandleBatchAsync_LastSheetLeftItsBundle_DeletesTheEmptyBundlesEntry()
  {
    Bundle emptied = AddBundle();
    Sheet moved = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(emptied.Id, moved.Id)));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal([emptied.Id], batch.BundleEntryDeletes);
    Assert.Equal([moved.BundleId], batch.Bundles.Select(b => b.BundleId));
  }

  [Fact]
  public async Task HandleBatchAsync_BundleEvent_RewritesTheEntryWithItsCurrentTitleTagsAndTokens()
  {
    Bundle bundle = AddBundle();
    AddSheet(bundle, AddOriginal("a.pdf"));
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    bundle.SetTags([tag]);
    bundle.SetAccess(AccessEntry.ForTokens(["group:finance"], AccessLevel.Manage, AclSource.Person));
    bundle.ChangeProperties(new BundlePropertiesChange(true, "Lease", false, null), UploadedAt, TestPrincipals.Alice);

    await HandleAsync(BundleEvent(bundle.Id));

    SheetIndexEntry sheet = Assert.Single(Assert.Single(Assert.Single(_updates).Bundles).Sheets);
    Assert.Equal("Lease", sheet.Title);
    Assert.Equal([tag], sheet.TagIds);
    Assert.Equal(["group:finance"], sheet.AccessTokens);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetRemovedFromADeletedBundle_DeletesTheEntry()
  {
    SheetDocumentKey removed = new(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()));

    await HandleAsync(SheetEvent(OutboxMessageTypes.SheetRemoved, removed));

    Assert.Equal([removed.BundleId], Assert.Single(_updates).BundleEntryDeletes);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetJoinsTheBundleWhileWaitingForTheLock_IsIndexedAndInTheEntry()
  {
    Bundle bundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet known = AddSheet(bundle, file, position: 1024);
    Sheet? late = null;
    _writeLock.Setup(l => l.AcquireAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() =>
      {
        late = AddSheet(bundle, file, position: 2048);
        return new RecordingRelease(_steps);
      });

    await HandleAsync(BundleEvent(bundle.Id));

    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Equal([known.Id, late?.Id], Assert.Single(batch.Bundles).Sheets.Select(e => e.Sheet.Id));

    // The bundle's lock covers its document too.
    Assert.Equal([known.Id, late?.Id], batch.Sheets.Select(e => e.Sheet.Id));
  }

  [Fact]
  public async Task HandleBatchAsync_SheetMovesToAnotherBundleWhileWaitingForTheLock_IsOnlyRemovedFromTheOldBundle()
  {
    Bundle oldBundle = AddBundle();
    Bundle newBundle = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet stays = AddSheet(oldBundle, file, position: 1024);
    Sheet moves = AddSheet(oldBundle, file, position: 2048);
    _writeLock.Setup(l => l.AcquireAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> keys, CancellationToken _) =>
      {
        _lockedKeys.Add(keys.ToList());
        moves.MoveTo(newBundle.Id, 1024);
        return new RecordingRelease(_steps);
      });
    OutboxMessage message = Indexed(moves);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Success(message.Id)], outcomes);
    Assert.Equal([oldBundle.Id], Assert.Single(_lockedKeys));
    SearchIndexBatch batch = Assert.Single(_updates);
    Assert.Empty(batch.Sheets);
    Assert.Equal([new SheetDocumentKey(oldBundle.Id, moves.Id)], batch.SheetDeletes);
    BundleIndexEntry entry = Assert.Single(batch.Bundles);
    Assert.Equal((oldBundle.Id, stays.Id), (entry.BundleId, Assert.Single(entry.Sheets).Sheet.Id));
  }

  [Fact]
  public async Task HandleBatchAsync_BundlesOverTheSheetLimit_PostponesTheOnesThatDontFit()
  {
    Bundle first = AddBundle();
    Bundle tooMuch = AddBundle();
    Bundle small = AddBundle();
    AddSheet(first, AddOriginal("a.pdf"));
    AddSheet(small, AddOriginal("c.pdf"));
    SetSizes((first, SearchIndexConsumer.MaxSheetsPerBatch - 1), (tooMuch, 2), (small, 1));
    OutboxMessage[] messages = [BundleEvent(first.Id), BundleEvent(tooMuch.Id), BundleEvent(small.Id), BundleEvent(first.Id)];

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(messages);

    Assert.Equal(
      [DeliveryOutcome.Success(messages[0].Id), DeliveryOutcome.Postponed(messages[1].Id), DeliveryOutcome.Success(messages[2].Id), DeliveryOutcome.Success(messages[3].Id)],
      outcomes);
    Assert.Equal([first.Id, small.Id], Assert.Single(_lockedKeys));
    Assert.True(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task HandleBatchAsync_OldestMessagesBundleIsOverTheLimit_IsIndexedAlone()
  {
    Bundle huge = AddBundle();
    Bundle next = AddBundle();
    AddSheet(huge, AddOriginal("a.pdf"));
    SetSizes((huge, SearchIndexConsumer.MaxSheetsPerBatch * 3), (next, 1));
    OutboxMessage[] messages = [BundleEvent(huge.Id), BundleEvent(next.Id)];

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(messages);

    Assert.Equal([DeliveryOutcome.Success(messages[0].Id), DeliveryOutcome.Postponed(messages[1].Id)], outcomes);
    Assert.Equal([huge.Id], Assert.Single(_updates).Bundles.Select(b => b.BundleId));
  }

  [Theory]
  [InlineData(null, false)]
  [InlineData(HttpStatusCode.ServiceUnavailable, false)]
  [InlineData(HttpStatusCode.TooManyRequests, true)]
  public async Task HandleBatchAsync_IndexUnavailable_PostponesEveryMessageAndPausesWithoutSendingMore(HttpStatusCode? status, bool answers)
  {
    SetAvailable(answers);
    SetUpdateFails(_ => true, status);
    OutboxMessage[] messages = [Indexed(AddSheet(AddBundle(), AddOriginal("a.pdf"))), Indexed(AddSheet(AddBundle(), AddOriginal("b.pdf")))];

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(messages);

    Assert.Equal(messages.Select(m => DeliveryOutcome.Postponed(m.Id)), outcomes);
    _search.Verify(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.False(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task HandleBatchAsync_OneDocumentTimesOutWhileTheIndexAnswers_FailsItsMessageAndIndexesTheOthers()
  {
    Sheet good = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    Sheet slow = AddSheet(AddBundle(), AddOriginal("b.pdf"));
    SetAvailable(true);
    SetUpdateFails(b => b.Sheets.Any(e => e.Sheet.Id == slow.Id), null);
    OutboxMessage goodMessage = Indexed(good);
    OutboxMessage slowMessage = Indexed(slow);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(slowMessage, goodMessage);

    Assert.Equal([DeliveryOutcome.Failure(slowMessage.Id, "No answer."), DeliveryOutcome.Success(goodMessage.Id)], outcomes);
    Assert.Contains(_updates, u => u.Sheets.Any(e => e.Sheet.Id == good.Id));
    Assert.True(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task HandleBatchAsync_SingleDocumentTimesOutWhileTheIndexAnswers_Fails()
  {
    SetAvailable(true);
    SetUpdateFails(_ => true, null);
    OutboxMessage message = Indexed(AddSheet(AddBundle(), AddOriginal("a.pdf")));

    Assert.Equal([DeliveryOutcome.Failure(message.Id, "No answer.")], await HandleAsync(message));
  }

  [Fact]
  public async Task HandleBatchAsync_IndexGoesAwayWhileSendingParts_PostponesOnlyWhatWasNotWritten()
  {
    Sheet refused = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    Sheet waiting = AddSheet(AddBundle(), AddOriginal("b.pdf"));
    SetAvailable(false);
    _search.SetupSequence(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("The index said no."))
      .ThrowsAsync(new HttpRequestException("The index said no."))
      .ThrowsAsync(new SearchUnavailableException("No answer."));
    OutboxMessage refusedMessage = Indexed(refused);
    OutboxMessage waitingMessage = Indexed(waiting);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(refusedMessage, waitingMessage);

    Assert.Equal([DeliveryOutcome.Failure(refusedMessage.Id, "The index said no."), DeliveryOutcome.Postponed(waitingMessage.Id)], outcomes);
    _search.Verify(s => s.UpdateAsync(It.IsAny<SearchIndexBatch>(), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task HandleBatchAsync_UpdateSucceedsAfterOutages_TheNextOutageStartsWithTheFirstPause()
  {
    _pause.Start();
    _pause.Start();

    await HandleAsync(Indexed(AddSheet(AddBundle(), AddOriginal("a.pdf"))));

    Assert.Equal(SearchOutagePause.FirstPause, _pause.Start());
  }

  [Fact]
  public async Task HandleBatchAsync_IndexRejectsABundlesEntry_FailsEveryMessageThatTouchedThatBundleOnly()
  {
    Bundle bad = AddBundle();
    SourceFile file = AddOriginal("a.pdf");
    Sheet badFirst = AddSheet(bad, file, position: 1024);
    Sheet badSecond = AddSheet(bad, file, position: 2048);
    Sheet good = AddSheet(AddBundle(), file);
    _search.Setup(s => s.UpdateAsync(It.Is<SearchIndexBatch>(b => b.Bundles.Any(e => e.BundleId == bad.Id)), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("The entry is too big."));
    OutboxMessage first = Indexed(badFirst);
    OutboxMessage second = Indexed(badSecond);
    OutboxMessage goodMessage = Indexed(good);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(first, second, goodMessage);

    Assert.Equal(
      [
        DeliveryOutcome.Failure(first.Id, "The entry is too big."),
        DeliveryOutcome.Failure(second.Id, "The entry is too big."),
        DeliveryOutcome.Success(goodMessage.Id),
      ],
      outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_NoRebuild_WritesOnlyTheLiveIndex()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(Indexed(sheet));

    Assert.Equal(IndexTargets.LiveOnly, Assert.Single(_targets));
  }

  [Theory]
  [InlineData(SearchIndexRebuildState.Building)]
  [InlineData(SearchIndexRebuildState.Finishing)]
  public async Task HandleBatchAsync_RebuildBuildingOrFinishing_WritesTheLiveIndexAndTheTarget(SearchIndexRebuildState state)
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    SetActiveRebuild(state, "scrinium-20261223100000");

    await HandleAsync(Indexed(sheet));

    Assert.Equal(new IndexTargets(true, "scrinium-20261223100000"), Assert.Single(_targets));
  }

  [Fact]
  public async Task HandleBatchAsync_RebuildOnlyRequested_WritesOnlyTheLiveIndex()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    SetActiveRebuild(SearchIndexRebuildState.Requested, null);

    await HandleAsync(Indexed(sheet));

    Assert.Equal(IndexTargets.LiveOnly, Assert.Single(_targets));
  }

  [Fact]
  public async Task HandleBatchAsync_MappingOutOfDateAndRebuildBuilding_WritesOnlyTheTarget()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    _mapping.SetOutOfDate("Field 'x' changed.");
    SetActiveRebuild(SearchIndexRebuildState.Building, "scrinium-20261223100000");

    await HandleAsync(Indexed(sheet));

    Assert.Equal(new IndexTargets(false, "scrinium-20261223100000"), Assert.Single(_targets));
  }

  [Fact]
  public async Task HandleBatchAsync_MappingOutOfDateAndNoRebuild_FailsTheMessagesWithoutWriting()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));
    _mapping.SetOutOfDate("Field 'x' changed.");
    OutboxMessage message = Indexed(sheet);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.False(Assert.Single(outcomes).Succeeded);
    Assert.Empty(_updates);
  }

  [Fact]
  public async Task HandleBatchAsync_AnySheet_ReadsTheActiveRebuildWhileHoldingTheLock()
  {
    Sheet sheet = AddSheet(AddBundle(), AddOriginal("a.pdf"));

    await HandleAsync(Indexed(sheet));

    Assert.Equal(["acquire", "read", "rebuild", "update", "release"], _steps);
  }

  private SearchIndexConsumer CreateConsumer() =>
    new(_sheets.Object, _bundles.Object, new SheetIndexEntryBuilder(_files.Object, _sheets.Object), _search.Object, _writeLock.Object, _rebuilds.Object, _mapping, _pause, NullLogger<SearchIndexConsumer>.Instance);

  private void SetSizes(params (Bundle Bundle, int Sheets)[] sizes) =>
    _sheets.Setup(r => r.CountInBundlesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(sizes.ToDictionary(s => s.Bundle.Id, s => s.Sheets));

  private void SetAvailable(bool available) =>
    _search.Setup(s => s.IsAvailableAsync(It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>())).ReturnsAsync(available);

  private void SetUpdateFails(Func<SearchIndexBatch, bool> which, HttpStatusCode? status) =>
    _search.Setup(s => s.UpdateAsync(It.Is<SearchIndexBatch>(b => which(b)), It.IsAny<IndexTargets>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(status is { } code ? new SearchUnavailableException("No answer.", null, code) : new SearchUnavailableException("No answer."));

  private void SetActiveRebuild(SearchIndexRebuildState state, string? target) =>
    _rebuilds.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestRebuilds.InState(state, target));

  private Task<IReadOnlyList<DeliveryOutcome>> HandleAsync(params OutboxMessage[] messages) =>
    _consumer.HandleBatchAsync(messages, TestContext.Current.CancellationToken);

  private SheetIndexEntry SingleUpsert() => Assert.Single(Assert.Single(_updates).Sheets);

  // A sheet event written while the sheet was where it is now.
  private static OutboxMessage Indexed(Sheet sheet) => SheetEvent(OutboxMessageTypes.SheetIndexed, new SheetDocumentKey(sheet.BundleId, sheet.Id));

  private static OutboxMessage SheetEvent(string type, SheetDocumentKey key) =>
    new(Identity.FromGuid(Guid.NewGuid()), type, OutboxPayload.ForSheet(key.SheetId, key.BundleId), CreatedAt, TestActors.System, CreatedAt);

  private static OutboxMessage BundleEvent(Identity bundleId) =>
    new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), CreatedAt, TestActors.System, CreatedAt);

  private static List<T> Pick<T>(Dictionary<Identity, T> rows, IReadOnlyCollection<Identity> ids) =>
    ids.Distinct().Where(rows.ContainsKey).Select(id => rows[id]).ToList();

  private Bundle AddBundle(long? number = null)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number ?? ++_lastNumber, UploadedAt, TestPrincipals.Alice);
    _bundleRows[bundle.Id] = bundle;
    return bundle;
  }

  private Sheet AddSheet(Bundle bundle, SourceFile file, long position = 1024) =>
    AddSheet(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, file.Id, 0, UploadedAt, TestPrincipals.Alice));

  private Sheet AddSheet(Sheet sheet)
  {
    _sheetRows[sheet.Id] = sheet;
    return sheet;
  }

  private SourceFile AddFile(SourceFile file)
  {
    _fileRows[file.Id] = file;
    return file;
  }

  private SourceFile AddOriginal(string fileName) =>
    AddFile(SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", fileName, "application/pdf", 1234, Hash, 2));

  /// <summary>The lock handle: records when the consumer releases it.</summary>
  private sealed class RecordingRelease : IAsyncDisposable
  {
    private readonly List<string> _steps;

    public RecordingRelease(List<string> steps)
    {
      _steps = steps;
    }

    public ValueTask DisposeAsync()
    {
      _steps.Add("release");
      return ValueTask.CompletedTask;
    }
  }
}