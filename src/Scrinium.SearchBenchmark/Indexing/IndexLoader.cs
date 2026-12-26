using System.Globalization;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;

namespace Scrinium.SearchBenchmark.Indexing;

/// <summary>
/// Streams the world's documents to the engine's index: container documents first, then batches of consecutive
/// bundles (their sheets and bundle documents) over several parallel requests. Only the bundle list is
/// in memory; each batch's sheets are built just before they're sent.
/// </summary>
public sealed class IndexLoader
{
  private readonly IBenchIndexWriter _client;
  private readonly BenchDocuments _documents;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly IndexLayout _layout;

  /// <summary>Creates the loader.</summary>
  public IndexLoader(IBenchIndexWriter client, BenchDocuments documents, TimeProvider time, TextWriter output, IndexLayout layout = IndexLayout.Acl)
  {
    ArgumentNullException.ThrowIfNull(client);
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _client = client;
    _documents = documents;
    _time = time;
    _output = output;
    _layout = layout;
  }

  /// <summary>Splits the bundles into ranges of about <paramref name="batchSheets"/> sheets each (a bundle is never split).</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSheets"/> is less than 1.</exception>
  public static IReadOnlyList<BundleRange> Batches(IReadOnlyList<BenchBundle> bundles, int batchSheets)
  {
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentOutOfRangeException.ThrowIfLessThan(batchSheets, 1);

    List<BundleRange> ranges = [];
    int start = 0;
    long sheets = 0;
    for (int i = 0; i < bundles.Count; i++)
    {
      sheets += bundles[i].SheetCount;
      if (sheets >= batchSheets || i == bundles.Count - 1)
      {
        ranges.Add(new BundleRange(start, i - start + 1, sheets));
        start = i + 1;
        sheets = 0;
      }
    }

    return ranges;
  }

  /// <summary>Indexes every document of <paramref name="world"/> and commits once at the end.</summary>
  /// <returns>How many documents were sent.</returns>
  public async Task<long> LoadAsync(BenchWorld world, int parallelism, int batchSheets, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(world);
    ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);

    if (_layout == IndexLayout.Acl)
    {
      await _client.IndexAsync(world.Containers.Select(BenchDocuments.ContainerDocument).ToList(), ct);
    }

    IReadOnlyList<BundleRange> ranges = Batches(world.Bundles, batchSheets);
    long started = _time.GetTimestamp();
    long sheetsDone = 0;
    long nextReport = 0;
    long reportStep = Math.Max(1, world.TotalSheets / 50);
    object gate = new();

    ParallelOptions options = new() { MaxDegreeOfParallelism = parallelism, CancellationToken = ct };
    await Parallel.ForEachAsync(ranges, options, async (range, token) =>
    {
      List<Dictionary<string, object>> batch = new((int)range.Sheets + range.Count);
      for (int i = range.Start; i < range.Start + range.Count; i++)
      {
        batch.AddRange(_documents.DocumentsOf(world.Bundles[i], _layout));
      }

      await _client.IndexAsync(batch, token);
      long done = Interlocked.Add(ref sheetsDone, range.Sheets);
      lock (gate)
      {
        if (done >= nextReport)
        {
          nextReport = done + reportStep;
          _output.WriteLine(Progress(done, world.TotalSheets, _time.GetElapsedTime(started)));
        }
      }
    });

    _output.WriteLine("Committing…");
    await _client.CommitAsync(ct);
    return DocumentCount(world, _layout);
  }

  /// <summary>How many documents an index of <paramref name="world"/> with <paramref name="layout"/> holds, without the meta document.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
  public static long DocumentCount(BenchWorld world, IndexLayout layout)
  {
    ArgumentNullException.ThrowIfNull(world);
    return world.TotalSheets + layout switch
    {
      IndexLayout.Acl => world.Containers.Count + world.Bundles.Count,
      IndexLayout.SheetsOnly => 0,
      IndexLayout.BundleEntries => world.Bundles.Count,
      _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unknown index layout."),
    };
  }

  /// <summary>Re-indexes documents in parallel batches of <paramref name="batchSize"/>, then commits.</summary>
  /// <returns>How many documents were sent.</returns>
  public async Task<long> ReindexAsync(IEnumerable<Dictionary<string, object>> documents, int parallelism, int batchSize, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(documents);
    ArgumentOutOfRangeException.ThrowIfLessThan(parallelism, 1);
    ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

    long count = 0;
    ParallelOptions options = new() { MaxDegreeOfParallelism = parallelism, CancellationToken = ct };
    await Parallel.ForEachAsync(documents.Chunk(batchSize), options, async (chunk, token) =>
    {
      await _client.IndexAsync(chunk, token);
      Interlocked.Add(ref count, chunk.Length);
    });
    await _client.CommitAsync(ct);
    return count;
  }

  /// <summary>A progress line: done, total, percent, rate and time left.</summary>
  public static string Progress(long done, long total, TimeSpan elapsed)
  {
    double rate = elapsed.TotalSeconds > 0 ? done / elapsed.TotalSeconds : 0;
    string left = rate > 0 ? TimeSpan.FromSeconds((total - done) / rate).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) : "?";
    return string.Format(
      CultureInfo.InvariantCulture,
      "Indexed {0:N0} of {1:N0} sheets ({2:P0}), {3:N0} sheets/s, about {4} left",
      done,
      total,
      total == 0 ? 1 : (double)done / total,
      rate,
      left);
  }
}