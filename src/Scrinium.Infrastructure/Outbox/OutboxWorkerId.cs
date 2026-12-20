namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Names this Worker process on the deliveries it claims, so a lease can be checked and a log line
/// shows which Worker held a delivery. Made once at Worker start and registered as a singleton.
/// </summary>
/// <param name="Value">Unique per process, e.g. the machine name plus a GUID; at most 200 characters.</param>
public sealed record OutboxWorkerId(string Value)
{
  /// <summary>Makes an id from the machine name and a fresh unique suffix.</summary>
  public static OutboxWorkerId Create(string machineName, Guid instance)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(machineName);
    return new OutboxWorkerId(string.Join('-', machineName, instance.ToString("N")));
  }
}