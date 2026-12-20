using Microsoft.Extensions.Logging;
using Npgsql;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Signals new outbox deliveries through PostgreSQL <c>LISTEN/NOTIFY</c>: a trigger on
/// <c>OutboxDeliveries</c> notifies <see cref="Channel"/>, and <see cref="ListenAsync"/> holds one
/// dedicated connection listening on it. When that connection drops it logs a warning and reconnects;
/// until it is back, waits simply run to their timeout, so the Worker falls back to polling.
/// </summary>
public sealed partial class PostgresOutboxSignal : IOutboxSignal
{
  /// <summary>The notification channel the <c>OutboxDeliveries</c> insert trigger notifies.</summary>
  public const string Channel = "scrinium_outbox";

  /// <summary>How long to wait before connecting again after the connection failed.</summary>
  public static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

  // Seconds of silence before Npgsql sends a keepalive, so a connection that died quietly is noticed
  // while it is only waiting for notifications.
  private const int KeepAliveSeconds = 30;

  private const string ListenSql = """
    LISTEN scrinium_outbox
    """;

  private readonly NpgsqlDataSource _dataSource;
  private readonly OutboxSignalLatch _latch;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<PostgresOutboxSignal> _logger;

  public PostgresOutboxSignal(
    NpgsqlDataSource dataSource,
    OutboxSignalLatch latch,
    TimeProvider timeProvider,
    ILogger<PostgresOutboxSignal> logger)
  {
    ArgumentNullException.ThrowIfNull(dataSource);
    ArgumentNullException.ThrowIfNull(latch);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _dataSource = dataSource;
    _latch = latch;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <summary>
  /// Makes the data source for the listening connection: unpooled (it is one long-lived connection)
  /// and with keepalives, so a dead connection is noticed.
  /// </summary>
  public static NpgsqlDataSource CreateDataSource(string connectionString)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    NpgsqlDataSourceBuilder builder = new(connectionString);
    builder.ConnectionStringBuilder.Pooling = false;
    builder.ConnectionStringBuilder.KeepAlive = KeepAliveSeconds;
    return builder.Build();
  }

  /// <inheritdoc />
  public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _latch.WaitAsync(timeout, ct);

  /// <summary>Listens for notifications until <paramref name="ct"/> is cancelled, reconnecting after a failure.</summary>
  public async Task ListenAsync(CancellationToken ct)
  {
    bool connectedBefore = false;
    bool lost = false;
    while (!ct.IsCancellationRequested)
    {
      try
      {
        await using (NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct))
        {
          connection.Notification += OnNotification;
          await using (NpgsqlCommand listen = new(ListenSql, connection))
          {
            await listen.ExecuteNonQueryAsync(ct);
          }

          if (connectedBefore)
          {
            LogReconnected(_logger, Channel);
          }
          else
          {
            LogListening(_logger, Channel);
          }

          connectedBefore = true;
          lost = false;

          // Deliveries written while nobody was listening sent no notification we saw: look now.
          _latch.Set();

          while (true)
          {
            await connection.WaitAsync(ct);
          }
        }
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
        return;
      }
      catch (Exception ex)
      {
        if (!lost)
        {
          LogConnectionLost(_logger, ex, Channel, ReconnectDelay);
        }
        else
        {
          LogReconnectFailed(_logger, ex.Message);
        }

        lost = true;
      }

      try
      {
        await Task.Delay(ReconnectDelay, _timeProvider, ct);
      }
      catch (OperationCanceledException)
      {
        return;
      }
    }
  }

  private void OnNotification(object sender, NpgsqlNotificationEventArgs e) => _latch.Set();

  [LoggerMessage(Level = LogLevel.Information, Message = "Listening for outbox notifications on {Channel}")]
  private static partial void LogListening(ILogger logger, string channel);

  [LoggerMessage(Level = LogLevel.Information, Message = "Reconnected; listening for outbox notifications on {Channel} again")]
  private static partial void LogReconnected(ILogger logger, string channel);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Lost the outbox notification connection ({Channel}); polling until it is back, retrying every {Delay}")]
  private static partial void LogConnectionLost(ILogger logger, Exception exception, string channel, TimeSpan delay);

  [LoggerMessage(Level = LogLevel.Debug, Message = "Outbox notification connection still down: {Error}")]
  private static partial void LogReconnectFailed(ILogger logger, string error);
}