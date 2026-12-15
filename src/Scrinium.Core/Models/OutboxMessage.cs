using System;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

public class OutboxMessage
{
  public Identity Id { get; private set; } = default!;
  public string Type { get; private set; } = string.Empty;
  public string Payload { get; private set; } = string.Empty;
  public DateTime CreatedAt { get; private set; }
  public DateTime? ProcessedAt { get; private set; }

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
}