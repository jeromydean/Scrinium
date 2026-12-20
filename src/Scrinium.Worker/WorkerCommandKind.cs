namespace Scrinium.Worker;

/// <summary>What the Worker process does, chosen by <see cref="WorkerCommand.Parse"/>.</summary>
public enum WorkerCommandKind
{
  /// <summary>Run as a service and process the outbox (no command given).</summary>
  Run,

  /// <summary>Rebuild the search index, then exit.</summary>
  RebuildSearchIndex,

  /// <summary>The arguments name no known command; print the usage and exit with code 1.</summary>
  Invalid,
}