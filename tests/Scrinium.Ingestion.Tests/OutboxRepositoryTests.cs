using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider (see PLAN.md).
public sealed class OutboxRepositoryTests : IDisposable
{
  private static readonly string[] HandledTypes = ["Known"];

  private readonly SqliteTestDatabase _database = new();
  private readonly OutboxRepository _repository;

  public OutboxRepositoryTests()
  {
    _repository = new OutboxRepository(_database.Context);
  }

  [Fact]
  public async Task GetUnprocessedAsync_MixedMessages_ReturnsOnlyHandledUnprocessedTypes()
  {
    OutboxMessage known = await AddAsync("Known");
    await AddAsync("Unknown");
    OutboxMessage processed = await AddAsync("Known");
    await _repository.MarkAsProcessedAsync(processed.Id, TestContext.Current.CancellationToken);

    IReadOnlyList<OutboxMessage> result = await _repository.GetUnprocessedAsync(10, HandledTypes, 5, TestContext.Current.CancellationToken);

    Assert.Equal([known.Id], result.Select(m => m.Id));
  }

  [Fact]
  public async Task GetUnprocessedAsync_MessageAtMaxAttempts_IsSkipped()
  {
    OutboxMessage poison = await AddAsync("Known");
    await _repository.RecordFailureAsync(poison.Id, "boom", TestContext.Current.CancellationToken);
    await _repository.RecordFailureAsync(poison.Id, "boom again", TestContext.Current.CancellationToken);

    IReadOnlyList<OutboxMessage> belowLimit = await _repository.GetUnprocessedAsync(10, HandledTypes, 3, TestContext.Current.CancellationToken);
    IReadOnlyList<OutboxMessage> atLimit = await _repository.GetUnprocessedAsync(10, HandledTypes, 2, TestContext.Current.CancellationToken);

    Assert.Single(belowLimit);
    Assert.Empty(atLimit);
  }

  [Fact]
  public async Task GetUnprocessedAsync_NoTypes_ReturnsEmpty()
  {
    await AddAsync("Known");

    IReadOnlyList<OutboxMessage> result = await _repository.GetUnprocessedAsync(10, [], 5, TestContext.Current.CancellationToken);

    Assert.Empty(result);
  }

  [Fact]
  public async Task RecordFailureAsync_ExistingMessage_IncrementsAttemptsAndStoresError()
  {
    OutboxMessage message = await AddAsync("Known");

    await _repository.RecordFailureAsync(message.Id, "boom", TestContext.Current.CancellationToken);

    Assert.Equal(1, message.Attempts);
    Assert.Equal("boom", message.LastError);
  }

  [Fact]
  public async Task AddSheetIndexMessagesForAllSheetsAsync_SheetsAcrossSeveralBatches_QueuesOneSheetIndexedMessagePerSheet()
  {
    List<Identity> sheetIds = AddSheets(5);

    int queued = await _repository.AddSheetIndexMessagesForAllSheetsAsync(2, TestContext.Current.CancellationToken);

    Assert.Equal(5, queued);
    List<OutboxMessage> messages = _database.Context.OutboxMessages.ToList();
    Assert.All(messages, m => Assert.Equal(OutboxMessageTypes.SheetIndexed, m.Type));
    List<Identity> queuedIds = messages
      .Select(m => OutboxPayload.TryReadEntityId(m.Payload, out Identity? id) ? id : null)
      .OfType<Identity>()
      .ToList();
    Assert.Equal(sheetIds.OrderBy(id => id.Value), queuedIds.OrderBy(id => id.Value));
  }

  [Fact]
  public async Task AddSheetIndexMessagesForAllSheetsAsync_NoSheets_QueuesNothing()
  {
    int queued = await _repository.AddSheetIndexMessagesForAllSheetsAsync(1000, TestContext.Current.CancellationToken);

    Assert.Equal(0, queued);
    Assert.Empty(_database.Context.OutboxMessages);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public async Task AddSheetIndexMessagesForAllSheetsAsync_BatchSizeNotPositive_ThrowsArgumentOutOfRangeException(int batchSize)
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => _repository.AddSheetIndexMessagesForAllSheetsAsync(batchSize, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<OutboxMessage> AddAsync(string type)
  {
    OutboxMessage message = new(Identity.New(), type, "{}");
    await _repository.AddAsync(message);
    return message;
  }

  private List<Identity> AddSheets(int count)
  {
    SourceFile sourceFile = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), count);
    _database.Context.SourceFiles.Add(sourceFile);
    DateTimeOffset uploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
    Sheet root = Sheet.CreateRoot(Identity.New(), 1, sourceFile.Id, 0, uploadedAt, "alice");
    _database.Context.Sheets.Add(root);
    for (int i = 1; i < count; i++)
    {
      _database.Context.Sheets.Add(Sheet.CreateChild(Identity.New(), root, i, sourceFile.Id, i, uploadedAt, "alice"));
    }

    _database.Context.SaveChanges();
    return _database.Context.Sheets.Select(s => s.Id).ToList();
  }
}