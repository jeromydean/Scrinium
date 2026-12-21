namespace Scrinium.SearchBenchmark;

/// <summary>The tool's exit codes, as the other scripts use them.</summary>
public static class BenchmarkExitCodes
{
  /// <summary>Done.</summary>
  public const int Done = 0;

  /// <summary>Failed, including a hit-count mismatch.</summary>
  public const int Failed = 1;

  /// <summary>Bad arguments.</summary>
  public const int UsageError = 2;
}