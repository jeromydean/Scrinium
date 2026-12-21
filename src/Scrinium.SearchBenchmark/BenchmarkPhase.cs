namespace Scrinium.SearchBenchmark;

/// <summary>What the tool does.</summary>
public enum BenchmarkPhase
{
  /// <summary>Load the synthetic data into the core (slow; once per shape).</summary>
  Generate,

  /// <summary>Measure the variants against the loaded core and write the report.</summary>
  Run,

  /// <summary>Generate, then run.</summary>
  All,
}