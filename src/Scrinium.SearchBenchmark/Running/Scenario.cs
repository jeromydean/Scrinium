namespace Scrinium.SearchBenchmark.Running;

/// <summary>How the requests of one data point are spread over users.</summary>
public enum Scenario
{
  /// <summary>Each request from a different user, so every ACL filter is new to the cache (realistic).</summary>
  DistinctUsers,

  /// <summary>Repeated requests from one user, so the filter cache is warm (best case).</summary>
  SameUser,
}