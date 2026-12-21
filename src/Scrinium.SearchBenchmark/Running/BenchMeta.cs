using Scrinium.SearchBenchmark.Data;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>What the generate phase stores in the core, so a later run phase can check it and report it.</summary>
/// <param name="Shape">The data shape the index was generated from.</param>
/// <param name="Documents">Documents indexed (sheets, bundles and containers).</param>
/// <param name="Seconds">How long generating and committing took.</param>
/// <param name="FinishedAt">When generating finished.</param>
public sealed record BenchMeta(DataShape Shape, long Documents, double Seconds, DateTimeOffset FinishedAt);