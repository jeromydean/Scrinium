using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>Everything the report shows.</summary>
public sealed record RunResults
{
  /// <summary>The report's title, or <c>null</c> for the engine's default.</summary>
  public string? Title { get; init; }

  /// <summary>The engine measured, e.g. <c>OpenSearch</c>.</summary>
  public string Engine { get; init; } = "OpenSearch";

  /// <summary>The engine settings worth reporting (e.g. OpenSearch's concurrent segment search); empty when none.</summary>
  public string EngineSettings { get; init; } = string.Empty;

  /// <summary>How far a checked count was allowed to be off, as a share (0: exact).</summary>
  public double CountTolerance { get; init; }

  /// <summary>The furthest a checked count was off, as a share of the generator's count.</summary>
  public double MaxCountError { get; init; }

  /// <summary>What it ran on.</summary>
  public required MachineInfo Machine { get; init; }

  /// <summary>The generation facts.</summary>
  public required BenchMeta Generation { get; init; }

  /// <summary>Bundles generated.</summary>
  public required int Bundles { get; init; }

  /// <summary>Bundles with their own tokens.</summary>
  public required int OverriddenBundles { get; init; }

  /// <summary>The index after generation.</summary>
  public required Indexing.IndexStatus Index { get; init; }

  /// <summary>How much was measured.</summary>
  public required RunSettings Settings { get; init; }

  /// <summary>The profiles' users.</summary>
  public required IReadOnlyList<ProfileInfo> Profiles { get; init; }

  /// <summary>The words queried, with their expected sheet share: common, rare, second word of the AND query.</summary>
  public required IReadOnlyList<(string List, string Example, double MeanSheetShare)> Words { get; init; }

  /// <summary>The measured data points.</summary>
  public required IReadOnlyList<PointResult> Points { get; init; }

  /// <summary>The request shape comparison (SEARCH-17, SEARCH-22); empty when it didn't run.</summary>
  public IReadOnlyList<ShapePoint> ShapePoints { get; init; } = [];

  /// <summary>The load runs.</summary>
  public required IReadOnlyList<LoadResult> Loads { get; init; }

  /// <summary>The ACL-change costs.</summary>
  public required IReadOnlyList<AclChangeResult> AclChanges { get; init; }

  /// <summary>The engine's heap in use after each variant's queries.</summary>
  public required IReadOnlyList<(AclVariant Variant, long HeapUsedBytes)> Heap { get; init; }

  /// <summary>How many hit counts were checked against the generator.</summary>
  public required int CorrectnessChecks { get; init; }

  /// <summary>When the run finished.</summary>
  public required DateTimeOffset FinishedAt { get; init; }

  /// <summary>How long the run phase took.</summary>
  public required TimeSpan Duration { get; init; }

  /// <summary>The data shape.</summary>
  public DataShape Shape => Generation.Shape;
}