using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Indexing;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>Everything the bundles suite's report shows.</summary>
public sealed record BundleResults
{
  /// <summary>The report's title, or <c>null</c> for the default.</summary>
  public string? Title { get; init; }

  /// <summary>What it ran on.</summary>
  public required MachineInfo Machine { get; init; }

  /// <summary>The data shape.</summary>
  public required DataShape Shape { get; init; }

  /// <summary>How much was measured.</summary>
  public required RunSettings Settings { get; init; }

  /// <summary>How many bundles there are.</summary>
  public required int Bundles { get; init; }

  /// <summary>How many bundles have at least <see cref="DataShape.LongBundleMinimum"/> sheets.</summary>
  public required int LongBundles { get; init; }

  /// <summary>The largest bundle's number of sheets.</summary>
  public required int LargestBundle { get; init; }

  /// <summary>Today's index before the searches.</summary>
  public required IndexStatus TodayIndex { get; init; }

  /// <summary>The index with bundle entries before the searches.</summary>
  public required IndexStatus BundleIndex { get; init; }

  /// <summary>Today's index after the searches, merged into one segment.</summary>
  public required IndexStatus TodayMerged { get; init; }

  /// <summary>The index with bundle entries after the searches, merged into one segment.</summary>
  public required IndexStatus BundleMerged { get; init; }

  /// <summary>How long loading today's index took, in seconds.</summary>
  public required double TodayLoadSeconds { get; init; }

  /// <summary>How long loading the index with bundle entries took, in seconds.</summary>
  public required double BundleLoadSeconds { get; init; }

  /// <summary>The measured points.</summary>
  public required IReadOnlyList<BundlePoint> Points { get; init; }

  /// <summary>The cost of writing entries.</summary>
  public required IReadOnlyList<EntryRewrite> Rewrites { get; init; }

  /// <summary>How many answers from bundle entries were checked, every count exactly.</summary>
  public required int ExactChecks { get; init; }

  /// <summary>How many of today's counts were checked, within <see cref="BundleBenchmark.TodayTolerance"/>.</summary>
  public required int TodayChecks { get; init; }

  /// <summary>When the run finished.</summary>
  public required DateTimeOffset FinishedAt { get; init; }

  /// <summary>How long the run took.</summary>
  public required TimeSpan Duration { get; init; }
}