using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SearchIndexConsumerTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTime CreatedAt = UploadedAt.UtcDateTime;
  private static readonly string Hash = new('a', 64);

  private readonly Dictionary<Identity, Sheet> _sheetRows = new();
  private readonly Dictionary<Identity, SourceFile> _fileRows = new();
  private readonly Dictionary<Identity, IReadOnlyList<SourceFileMetadata>> _metadataRows = new();
  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<ISourceFileRepository> _files = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly List<(IReadOnlyList<SheetIndexEntry> Upserts, IReadOnlyList<Identity> Deletes)> _updates = [];
  private readonly SearchIndexConsumer _consumer;

  public SearchIndexConsumerTests()
  {
    _sheets.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => Pick(_sheetRows, ids));
    _files.Setup(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => Pick(_fileRows, ids));
    _files.Setup(r => r.GetMetadataForFilesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) =>
        (IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>>)ids.Where(_metadataRows.ContainsKey).ToDictionary(id => id, id => _metadataRows[id]));
    _search.Setup(s => s.UpdateSheetsAsync(It.IsAny<IReadOnlyList<SheetIndexEntry>>(), It.IsAny<IReadOnlyList<Identity>>(), It.IsAny<CancellationToken>()))
      .Callback<IReadOnlyList<SheetIndexEntry>, IReadOnlyList<Identity>, CancellationToken>((upserts, deletes, _) => _updates.Add((upserts.ToList(), deletes.ToList())))
      .Returns(Task.CompletedTask);
    _consumer = new SearchIndexConsumer(_sheets.Object, _files.Object, _search.Object, NullLogger<SearchIndexConsumer>.Instance);
  }

  [Fact]
  public void Name_Always_IsTheSearchIndexerSubscription()
  {
    Assert.Equal(OutboxSubscriptions.SearchIndexer, _consumer.Name);
  }

  [Fact]
  public async Task HandleBatchAsync_MixedBatch_SendsOneUpdateWithExistingSheetsAsUpsertsAndMissingOnesAsDeletes()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 5, file.Id, 0, UploadedAt, "alice"));
    Identity gone = Identity.FromGuid(Guid.NewGuid());
    Identity removed = Identity.FromGuid(Guid.NewGuid());
    OutboxMessage indexRoot = Indexed(root.Id);
    OutboxMessage indexGone = Indexed(gone);
    OutboxMessage remove = Removed(removed);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(indexRoot, indexGone, remove);

    (IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes) = Assert.Single(_updates);
    Assert.Same(root, Assert.Single(upserts).Sheet);
    Assert.Equal([gone, removed], deletes);
    Assert.Equal([DeliveryOutcome.Success(indexRoot.Id), DeliveryOutcome.Success(indexGone.Id), DeliveryOutcome.Success(remove.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_RemovedMessageForASheetThatStillExists_IndexesIt()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 5, file.Id, 0, UploadedAt, "alice"));

    await HandleAsync(Removed(root.Id));

    (IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes) = Assert.Single(_updates);
    Assert.Same(root, Assert.Single(upserts).Sheet);
    Assert.Empty(deletes);
  }

  [Fact]
  public async Task HandleBatchAsync_Root_IndexesItWithItsOwnNumberFileAndMetadata()
  {
    SourceFile file = AddOriginal("Invoice.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 10423, file.Id, 0, UploadedAt, "alice"));
    _metadataRows[file.Id] = [SourceFileMetadata.Create(file.Id, 0, "author", "Doe"), SourceFileMetadata.Create(file.Id, 1, "keyword", "tax")];

    await HandleAsync(Indexed(root.Id));

    SheetIndexEntry indexed = SingleUpsert();
    Assert.Same(root, indexed.Sheet);
    Assert.Equal(10423, indexed.DocumentNumber);
    Assert.Same(file, indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("author", "Doe"), new MetadataEntry("keyword", "tax")], indexed.Metadata);
  }

  [Fact]
  public async Task HandleBatchAsync_ChildAndItsRootInOneBatch_TakesTheNumberFromTheRootWithoutAnotherLoad()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 77, file.Id, 0, UploadedAt, "alice"));
    Sheet child = AddSheet(Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, file.Id, 1, UploadedAt, "alice"));

    await HandleAsync(Indexed(child.Id), Indexed(root.Id));

    SheetIndexEntry indexedChild = Assert.Single(_updates).Upserts.Single(e => e.Sheet.Id == child.Id);
    Assert.Equal(77, indexedChild.DocumentNumber);
    _sheets.Verify(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_ChildWithoutItsRoot_LoadsTheRootForTheDocumentNumber()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 77, file.Id, 0, UploadedAt, "alice"));
    Sheet child = AddSheet(Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, file.Id, 1, UploadedAt, "alice"));

    await HandleAsync(Indexed(child.Id));

    SheetIndexEntry indexed = SingleUpsert();
    Assert.Same(child, indexed.Sheet);
    Assert.Equal(77, indexed.DocumentNumber);
    _sheets.Verify(r => r.GetByIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.SequenceEqual(new[] { root.Id })), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_ChildWhoseRootIsGone_IndexesWithoutANumber()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 77, file.Id, 0, UploadedAt, "alice");
    Sheet child = AddSheet(Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, file.Id, 1, UploadedAt, "alice"));

    await HandleAsync(Indexed(child.Id));

    Assert.Null(SingleUpsert().DocumentNumber);
  }

  [Fact]
  public async Task HandleBatchAsync_SheetOnAConversion_FollowsConvertedFromIdToTheOriginalAndItsMetadata()
  {
    SourceFile original = AddOriginal("Report.docx");
    SourceFile conversion = AddFile(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob2", 900, new string('b', 64), 2));
    _metadataRows[original.Id] = [SourceFileMetadata.Create(original.Id, 0, "title", "Q1")];
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, conversion.Id, 0, UploadedAt, "alice"));

    await HandleAsync(Indexed(root.Id));

    SheetIndexEntry indexed = SingleUpsert();
    Assert.Same(original, indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("title", "Q1")], indexed.Metadata);
  }

  [Fact]
  public async Task HandleBatchAsync_FileWithoutMetadata_IndexesWithNoPairs()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));

    await HandleAsync(Indexed(root.Id));

    Assert.Empty(SingleUpsert().Metadata);
  }

  [Fact]
  public async Task HandleBatchAsync_SameSheetTwice_IndexesItOnceAndBothMessagesSucceed()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));
    OutboxMessage first = Indexed(root.Id);
    OutboxMessage second = Indexed(root.Id);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(first, second);

    Assert.Same(root, SingleUpsert().Sheet);
    Assert.Equal([DeliveryOutcome.Success(first.Id), DeliveryOutcome.Success(second.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_MissingSourceFile_FailsOnlyThatMessage()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet good = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));
    Identity missingFileId = Identity.FromGuid(Guid.NewGuid());
    Sheet bad = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 2, missingFileId, 0, UploadedAt, "alice"));
    OutboxMessage badMessage = Indexed(bad.Id);
    OutboxMessage goodMessage = Indexed(good.Id);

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
    Sheet bad = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, conversion.Id, 0, UploadedAt, "alice"));
    OutboxMessage badMessage = Indexed(bad.Id);
    OutboxMessage removal = Removed(Identity.FromGuid(Guid.NewGuid()));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(badMessage, removal);

    Assert.False(outcomes[0].Succeeded);
    Assert.Contains(original.Id.Value.ToString(), outcomes[0].Error, StringComparison.Ordinal);
    Assert.Equal(DeliveryOutcome.Success(removal.Id), outcomes[1]);
    Assert.Empty(Assert.Single(_updates).Upserts);
  }

  [Fact]
  public async Task HandleBatchAsync_OnlySheetHasAMissingFile_SendsNoUpdate()
  {
    Sheet bad = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice"));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(Indexed(bad.Id));

    Assert.False(Assert.Single(outcomes).Succeeded);
    Assert.Empty(_updates);
  }

  [Theory]
  [InlineData("")]
  [InlineData("{}")]
  [InlineData("not json")]
  public async Task HandleBatchAsync_InvalidPayload_FailsOnlyThatMessage(string payload)
  {
    OutboxMessage invalid = new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, payload, CreatedAt);
    OutboxMessage removal = Removed(Identity.FromGuid(Guid.NewGuid()));

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(invalid, removal);

    Assert.Equal([DeliveryOutcome.Failure(invalid.Id, "Invalid SheetIndexed payload."), DeliveryOutcome.Success(removal.Id)], outcomes);
  }

  [Fact]
  public async Task HandleBatchAsync_SolrRejectsTheBatch_RetriesEachSheetAndFailsOnlyTheRejectedOnesMessages()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet good = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));
    Sheet bad = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 2, file.Id, 1, UploadedAt, "alice"));
    Identity removed = Identity.FromGuid(Guid.NewGuid());
    _search.Setup(s => s.UpdateSheetsAsync(
        It.Is<IReadOnlyList<SheetIndexEntry>>(u => u.Any(e => e.Sheet.Id == bad.Id)),
        It.IsAny<IReadOnlyList<Identity>>(),
        It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Solr said no."));
    OutboxMessage goodMessage = Indexed(good.Id);
    OutboxMessage badMessage = Indexed(bad.Id);
    OutboxMessage badAgain = Indexed(bad.Id);
    OutboxMessage removal = Removed(removed);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(goodMessage, badMessage, badAgain, removal);

    Assert.Equal(
      [
        DeliveryOutcome.Success(goodMessage.Id),
        DeliveryOutcome.Failure(badMessage.Id, "Solr said no."),
        DeliveryOutcome.Failure(badAgain.Id, "Solr said no."),
        DeliveryOutcome.Success(removal.Id),
      ],
      outcomes);
    _search.Verify(s => s.UpdateSheetsAsync(It.IsAny<IReadOnlyList<SheetIndexEntry>>(), It.IsAny<IReadOnlyList<Identity>>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    Assert.Contains(_updates, u => u.Upserts.Count == 1 && u.Upserts[0].Sheet.Id == good.Id && u.Deletes.Count == 0);
    Assert.Contains(_updates, u => u.Upserts.Count == 0 && u.Deletes.SequenceEqual(new[] { removed }));
  }

  [Fact]
  public async Task HandleBatchAsync_SolrRejectsASingleSheet_FailsItWithoutARetry()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));
    _search.Setup(s => s.UpdateSheetsAsync(It.IsAny<IReadOnlyList<SheetIndexEntry>>(), It.IsAny<IReadOnlyList<Identity>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new HttpRequestException("Solr is down."));
    OutboxMessage message = Indexed(root.Id);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(message);

    Assert.Equal([DeliveryOutcome.Failure(message.Id, "Solr is down.")], outcomes);
    _search.Verify(s => s.UpdateSheetsAsync(It.IsAny<IReadOnlyList<SheetIndexEntry>>(), It.IsAny<IReadOnlyList<Identity>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleBatchAsync_UnknownType_FailsThatMessage()
  {
    OutboxSubscriptions subscriptions = new(new Dictionary<string, IReadOnlyList<string>> { ["SomethingElse"] = [OutboxSubscriptions.SearchIndexer] });
    OutboxMessage other = new(Identity.FromGuid(Guid.NewGuid()), "SomethingElse", OutboxPayload.ForEntity(Identity.FromGuid(Guid.NewGuid())), CreatedAt, subscriptions);

    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync(other);

    DeliveryOutcome outcome = Assert.Single(outcomes);
    Assert.False(outcome.Succeeded);
    Assert.Contains("SomethingElse", outcome.Error, StringComparison.Ordinal);
    Assert.Empty(_updates);
  }

  [Fact]
  public async Task HandleBatchAsync_EmptyBatch_ReturnsNoOutcomesAndLoadsNothing()
  {
    IReadOnlyList<DeliveryOutcome> outcomes = await HandleAsync();

    Assert.Empty(outcomes);
    _sheets.Verify(r => r.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.Empty(_updates);
  }

  [Fact]
  public async Task HandleBatchAsync_Cancelled_Propagates()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, file.Id, 0, UploadedAt, "alice"));
    using (CancellationTokenSource cts = new())
    {
      _search.Setup(s => s.UpdateSheetsAsync(It.IsAny<IReadOnlyList<SheetIndexEntry>>(), It.IsAny<IReadOnlyList<Identity>>(), It.IsAny<CancellationToken>()))
        .Callback(cts.Cancel)
        .ThrowsAsync(new OperationCanceledException());

      await Assert.ThrowsAsync<OperationCanceledException>(() => _consumer.HandleBatchAsync([Indexed(root.Id), Removed(Identity.FromGuid(Guid.NewGuid()))], cts.Token));
    }
  }

  private Task<IReadOnlyList<DeliveryOutcome>> HandleAsync(params OutboxMessage[] messages) =>
    _consumer.HandleBatchAsync(messages, TestContext.Current.CancellationToken);

  private SheetIndexEntry SingleUpsert() => Assert.Single(Assert.Single(_updates).Upserts);

  private static OutboxMessage Indexed(Identity sheetId) => new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForEntity(sheetId), CreatedAt);

  private static OutboxMessage Removed(Identity sheetId) => new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.SheetRemoved, OutboxPayload.ForEntity(sheetId), CreatedAt);

  private static List<T> Pick<T>(Dictionary<Identity, T> rows, IReadOnlyCollection<Identity> ids) =>
    ids.Distinct().Where(rows.ContainsKey).Select(id => rows[id]).ToList();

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
}