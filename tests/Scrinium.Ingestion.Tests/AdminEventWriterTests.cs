using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Audit;

namespace Scrinium.Ingestion.Tests;

public sealed class AdminEventWriterTests : IDisposable
{
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly AdminEventWriter _writer;

  public AdminEventWriterTests()
  {
    _writer = new AdminEventWriter(_database.Context, new SequentialIdGenerator(), TestActors.PersonOrigin, new FakeTimeProvider(Now));
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task WriteAsync_Event_SavesItWithTheActorAndNoDeliveries()
  {
    await _writer.WriteAsync(OutboxMessageTypes.SearchIndexSettingsChanged, """{"replicas":1}""", TestContext.Current.CancellationToken);

    OutboxMessage message = Assert.Single(await _database.Context.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal((OutboxMessageTypes.SearchIndexSettingsChanged, """{"replicas":1}"""), (message.Type, message.Payload));
    TestActors.AssertRecorded(TestActors.Person, Now, message);
    Assert.Empty(await _database.Context.OutboxDeliveries.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task WriteAsync_BlankType_ThrowsArgumentException()
  {
    await Assert.ThrowsAsync<ArgumentException>(() => _writer.WriteAsync(" ", "{}", TestContext.Current.CancellationToken));
  }
}