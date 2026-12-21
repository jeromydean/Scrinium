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

  /// <summary>New rendition requests (trigger <c>RenditionRequests_Notify</c>, RENDER-1).</summary>
  public static NotifyChannel Rendering { get; } = new("scrinium_rendering", """
    LISTEN scrinium_rendering
    """);

  /// <summary>
  /// Both channels of the processing worker on one connection: <see cref="Ingestion"/> and
  /// <see cref="Rendering"/>. A notification on either wakes it.
  /// </summary>
  public static NotifyChannel Processing { get; } = new("scrinium_ingestion+scrinium_rendering", """
    LISTEN scrinium_ingestion; LISTEN scrinium_rendering
    """);

  /// <summary>The channel's name, or for <see cref="Processing"/> both names; used in logs.</summary>
  public string Name { get; }

  /// <summary>The statement that listens on the channel.</summary>
  public string ListenSql { get; }

  /// <inheritdoc />
  public override string ToString() => Name;
}