using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// The outbox_dead_letters view from the OutboxNotifyAndDeadLetters migration.
public sealed class DeadLetterViewTests
{
  private const string WorkerA = "host-a";
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private const string ViewSql = """
    SELECT message_id, type, payload, consumer, attempts, last_error, created_at
    FROM outbox_dead_letters
    WHERE consumer = @consumer
    """;

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly string _consumer = OutboxTestData.NewConsumer();

  public DeadLetterViewTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task View_DeliveryFailedMaxAttemptsTimes_ShowsItWithTheEventsFields()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    DateTime createdAt = Now.UtcDateTime.AddMinutes(-30);
    OutboxMessage message = (await OutboxTestData.AddAsync(database, _consumer, [createdAt], ct))[0];
    await using (ScriniumDbContext context = database.CreateContext())
    {
      OutboxRepository repository = new(context, new UuidV7IdGenerator(_time), _time);
      for (int attempt = 1; attempt <= OutboxDispatcher.MaxAttempts; attempt++)
      {
        Assert.Single(await repository.ClaimAsync(_consumer, WorkerA, 10, OutboxDispatcher.MaxAttempts, Lease, ct));
        await repository.FailAsync(_consumer, WorkerA, message.Id, "failure " + attempt, ct);
        _time.Advance(IngestionRetry.MaxDelay);
      }
    }

    List<DeadLetterRow> rows = await ReadViewAsync(database, ct);

    DeadLetterRow row = Assert.Single(rows);
    Assert.Equal(message.Id.Value, row.MessageId);
    Assert.Equal(OutboxMessageTypes.SheetIndexed, row.Type);
    Assert.Equal(message.Payload, row.Payload);
    Assert.Equal(_consumer, row.Consumer);
    Assert.Equal(OutboxDispatcher.MaxAttempts, row.Attempts);
    Assert.Equal("failure " + OutboxDispatcher.MaxAttempts, row.LastError);
    Assert.Equal(createdAt, row.CreatedAt);
  }

  [ContainerFact]
  public async Task View_FewerAttemptsOrAlreadyProcessed_DoesNotShowIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    List<OutboxMessage> messages = await OutboxTestData.AddAsync(database, _consumer, [Now.UtcDateTime.AddMinutes(-2), Now.UtcDateTime.AddMinutes(-1)], ct);
    DateTime? processedAt = Now.UtcDateTime;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      Identity fewer = messages[0].Id;
      Identity processed = messages[1].Id;
      await context.OutboxDeliveries
        .Where(d => d.MessageId == fewer)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts - 1), ct);
      await context.OutboxDeliveries
        .Where(d => d.MessageId == processed)
        .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, OutboxDispatcher.MaxAttempts).SetProperty(d => d.ProcessedAt, processedAt), ct);
    }

    Assert.Empty(await ReadViewAsync(database, ct));
  }

  private async Task<List<DeadLetterRow>> ReadViewAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    List<DeadLetterRow> rows = new();
    await using (NpgsqlConnection connection = await database.OpenConnectionAsync(ct))
    await using (NpgsqlCommand command = new(ViewSql, connection))
    {
      command.Parameters.Add(new NpgsqlParameter("consumer", _consumer));
      await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct))
      {
        while (await reader.ReadAsync(ct))
        {
          rows.Add(new DeadLetterRow(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetInt32(4),
            await reader.IsDBNullAsync(5, ct) ? null : reader.GetString(5),
            reader.GetDateTime(6)));
        }
      }
    }

    return rows;
  }

  private sealed record DeadLetterRow(Guid MessageId, string Type, string Payload, string Consumer, int Attempts, string? LastError, DateTime CreatedAt);
}