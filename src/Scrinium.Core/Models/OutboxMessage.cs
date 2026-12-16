using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A pending synchronization task written in the same transaction as the data it describes.</summary>
public class OutboxMessage
{
  /// <summary>The maximum stored length of <see cref="LastError"/>.</summary>
  public const int MaxErrorLength = 2000;

  public Identity Id { get; private set; } = default!;
  public string Type { get; private set; } = string.Empty;
  public string Payload { get; private set; } = string.Empty;
  public DateTime CreatedAt { get; private set; }
  public DateTime? ProcessedAt { get; private set; }

  /// <summary>The number of failed processing attempts.</summary>
  public int Attempts { get; private set; }

  /// <summary>The error from the most recent failed attempt.</summary>
  public string? LastError { get; private set; }

  protected OutboxMessage() { }

  public OutboxMessage(Identity id, string type, string payload)
  {
    Id = id;
    Type = type;
    Payload = payload;
    CreatedAt = DateTime.UtcNow;
  }

  public void MarkAsProcessed()
  {
    ProcessedAt = DateTime.UtcNow;
  }

  /// <summary>Records a failed processing attempt.</summary>
  /// <param name="error">The failure description.</param>
  public void RecordFailure(string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    Attempts++;
    LastError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
  }
}