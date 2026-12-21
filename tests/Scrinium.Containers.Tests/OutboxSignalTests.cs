using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Worker;

namespace Scrinium.Containers.Tests;

// PostgresNotifySignal run the way the Worker runs it (OutboxSignalListener), against the real
// NOTIFY trigger. Fake time drives only the timeouts and the reconnect delay: a wait that returns
// early can only have been woken by a notification.
public sealed class OutboxSignalTests
{
  private const string ListeningPrefix = "Listening for notifications on scrinium_outbox";
  private const string ReconnectedPrefix = "Reconnected;";
  private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
  private static readonly TimeSpan WakeLimit = TimeSpan.FromSeconds(5);
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private const string BackendSql = """
    SELECT pid FROM pg_stat_activity WHERE application_name = @app AND datname = current_database()
    """;

  private const string TerminateSql = """
    SELECT pg_terminate_backend(@pid)
    """;

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly RecordingLogger<PostgresNotifySignal> _logger = new();
  private readonly string _applicationName = "listener-" + Guid.NewGuid().ToString("N")[..12];

  public OutboxSignalTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task WaitAsync_AnotherContextAddsAnOutboxMessage_ReturnsWellBeforeTheTimeout()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(ListenerConnectionString(database)))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Outbox, dataSource, new OutboxSignalLatch(_time), _time, _logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await StartListeningAsync(listener, signal, ListeningPrefix, ct);

        Task<bool> wait = signal.WaitAsync(WaitTimeout, ct);
        Stopwatch elapsed = Stopwatch.StartNew();
        await OutboxTestData.AddAsync(database, OutboxTestData.NewConsumer(), [Now.UtcDateTime], ct);

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(WakeLimit, ct)));
        Assert.True(await wait);
        Assert.True(elapsed.Elapsed < WakeLimit);
        await listener.StopAsync(ct);
      }
    }
  }

  [ContainerFact]
  public async Task WaitAsync_NothingAdded_ReturnsFalseAtTheTimeout()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(ListenerConnectionString(database)))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Outbox, dataSource, new OutboxSignalLatch(_time), _time, _logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await StartListeningAsync(listener, signal, ListeningPrefix, ct);

        Task<bool> wait = signal.WaitAsync(WaitTimeout, ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        Assert.False(wait.IsCompleted);
        _time.Advance(WaitTimeout);

        Assert.False(await wait);
        await listener.StopAsync(ct);
      }
    }
  }

  [ContainerFact]
  public async Task ListenAsync_ListeningBackendKilled_ReconnectsAndALaterInsertStillWakesTheWait()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (NpgsqlDataSource dataSource = PostgresNotifySignal.CreateDataSource(ListenerConnectionString(database)))
    {
      PostgresNotifySignal signal = new(NotifyChannel.Outbox, dataSource, new OutboxSignalLatch(_time), _time, _logger);
      using (OutboxSignalListener listener = new(signal))
      {
        await StartListeningAsync(listener, signal, ListeningPrefix, ct);
        object? pid = await PostgresScalar.QueryAsync(database, BackendSql, ct, new NpgsqlParameter("app", _applicationName));
        Assert.NotNull(pid);

        await PostgresScalar.QueryAsync(database, TerminateSql, ct, new NpgsqlParameter("pid", pid));

        // The listener waits ReconnectDelay on the fake clock; keep advancing it until it is back.
        bool reconnected = await Poll.UntilAsync(
          () =>
          {
            _time.Advance(PostgresNotifySignal.ReconnectDelay);
            return Task.FromResult(_logger.HasLogged(ReconnectedPrefix));
          },
          TimeSpan.FromSeconds(30),
          ct);
        Assert.True(reconnected, string.Join(Environment.NewLine, _logger.Messages));
        await DrainAsync(signal, ct);

        Task<bool> wait = signal.WaitAsync(WaitTimeout, ct);
        await OutboxTestData.AddAsync(database, OutboxTestData.NewConsumer(), [Now.UtcDateTime], ct);

        Assert.Same(wait, await Task.WhenAny(wait, Task.Delay(WakeLimit, ct)));
        Assert.True(await wait);
        await listener.StopAsync(ct);
      }
    }
  }

  // Starts the listener, waits for it to log that it listens, then takes the "look now" signal it
  // sets after connecting, so the next wait starts clean.
  private async Task StartListeningAsync(OutboxSignalListener listener, PostgresNotifySignal signal, string logPrefix, CancellationToken ct)
  {
    await listener.StartAsync(ct);
    bool listening = await Poll.UntilAsync(() => Task.FromResult(_logger.HasLogged(logPrefix)), TimeSpan.FromSeconds(30), ct);
    Assert.True(listening, string.Join(Environment.NewLine, _logger.Messages));
    await DrainAsync(signal, ct);
  }

  private static async Task DrainAsync(PostgresNotifySignal signal, CancellationToken ct)
  {
    bool drained = await Poll.UntilAsync(() => signal.WaitAsync(TimeSpan.Zero, ct), WakeLimit, ct);
    Assert.True(drained, "The listener did not signal after connecting.");
  }

  private string ListenerConnectionString(PostgresTestDatabase database) =>
    new NpgsqlConnectionStringBuilder(database.ConnectionString) { ApplicationName = _applicationName }.ConnectionString;
}