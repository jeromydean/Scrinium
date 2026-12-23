namespace Scrinium.Core.Audit;

/// <summary>Who did something an outbox event records (AUDIT-0).</summary>
public enum ActorKind
{
  /// <summary>A person, through a client.</summary>
  User = 1,

  /// <summary>A machine client of an identity provider (e.g. the Import service).</summary>
  Service = 2,

  /// <summary>A Scrinium process doing its own work (the Worker, the processing worker, startup tasks).</summary>
  System = 3,
}