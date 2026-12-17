using Scrinium.Core.Models;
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

  public void Dispose() => _database.Dispose();

  private async Task<OutboxMessage> AddAsync(string type)
  {
    OutboxMessage message = new(Identity.New(), type, "{}");
    await _repository.AddAsync(message);
    return message;
  }
}