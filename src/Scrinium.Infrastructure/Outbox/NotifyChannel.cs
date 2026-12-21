namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// A PostgreSQL notification channel a trigger notifies and <see cref="PostgresNotifySignal"/> listens on.
/// Only the channels below exist: <c>LISTEN</c> takes no parameters, so each carries its fixed statement.
/// </summary>
public sealed class NotifyChannel
{
  private NotifyChannel(string name, string listenSql)
  {
    Name = name;
    ListenSql = listenSql;
  }

  /// <summary>New outbox deliveries (trigger <c>OutboxDeliveries_Notify</c>); the Worker listens.</summary>
  public static NotifyChannel Outbox { get; } = new("scrinium_outbox", """
    LISTEN scrinium_outbox
    """);

  /// <summary>New or rescheduled ingestion jobs (trigger <c>IngestionJobs_Notify</c>); processing workers listen.</summary>
  public static NotifyChannel Ingestion { get; } = new("scrinium_ingestion", """
    LISTEN scrinium_ingestion
    """);

  /// <summary>The channel name the trigger passes to <c>pg_notify</c>.</summary>
  public string Name { get; }

  /// <summary>The statement that listens on the channel.</summary>
  public string ListenSql { get; }

  /// <inheritdoc />
  public override string ToString() => Name;
}