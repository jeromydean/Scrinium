namespace Scrinium.Core.Audit;

/// <summary>
/// The client ids of Scrinium's own service principals, one per process (AUDIT-0): the actor of the work a
/// process does on its own. They have no issuer, so they can't clash with a provider's clients.
/// </summary>
public static class SystemProcesses
{
  /// <summary>The API outside a request (startup tasks).</summary>
  public const string Api = "scrinium-system-api";

  /// <summary>The Worker (outbox consumers, index rebuilds).</summary>
  public const string Worker = "scrinium-system-worker";

  /// <summary>The processing worker (splitting, text, attaching sheets).</summary>
  public const string Processing = "scrinium-system-processing";
}