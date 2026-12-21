using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>How much the run phase measures.</summary>
public sealed record RunSettings
{
  /// <summary>Measured requests per distinct-users data point.</summary>
  public int Requests { get; init; } = 40;

  /// <summary>Measured repeats per same-user data point (after one warm-up request).</summary>
  public int SameUserRepeats { get; init; } = 50;

  /// <summary>Uncounted warm-up requests before each query kind.</summary>
  public int Warmup { get; init; } = 10;

  /// <summary>How long each load run lasts.</summary>
  public int LoadSeconds { get; init; } = 60;

  /// <summary>Parallel clients in a load run.</summary>
  public int LoadClients { get; init; } = 8;

  /// <summary>Parallel requests when re-indexing for the ACL-change costs.</summary>
  public int Parallelism { get; init; } = 8;

  /// <summary>Documents per request when re-indexing.</summary>
  public int BatchSize { get; init; } = 5000;

  /// <summary>The variants to measure.</summary>
  public IReadOnlyList<AclVariant> Variants { get; init; } = AclVariants.All;
}