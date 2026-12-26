using System.Text.Json;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Indexing;
using Scrinium.SearchBenchmark.Reporting;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark;

/// <summary>
/// The bundles suite (SEARCH-24): loads the same world into two indexes on one node, <c>&lt;index&gt;-sheets</c> (today)
/// and <c>&lt;index&gt;-bundles</c> (with bundle entries), and compares them.
/// </summary>
internal sealed class BundleSuite
{
  private readonly HttpClient _httpClient;
  private readonly BenchWorld _world;
  private readonly BenchmarkOptions _options;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;
  private readonly BenchDocuments _documents;

  public BundleSuite(HttpClient httpClient, BenchWorld world, BenchmarkOptions options, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _httpClient = httpClient;
    _world = world;
    _options = options;
    _time = time;
    _output = output;
    _documents = new BenchDocuments(world);
  }

  public async Task RunAsync(CancellationToken ct)
  {
    OpenSearchBenchEngine today = Engine("-sheets", IndexLayout.SheetsOnly);
    OpenSearchBenchEngine bundles = Engine("-bundles", IndexLayout.BundleEntries);
    if (_options.Phase is BenchmarkPhase.Generate or BenchmarkPhase.All)
    {
      await LoadAsync(today, IndexLayout.SheetsOnly, ct);
      await LoadAsync(bundles, IndexLayout.BundleEntries, ct);
    }

    if (_options.Phase is BenchmarkPhase.Run or BenchmarkPhase.All)
    {
      BenchMeta todayLoad = await ReadMetaAsync(today, IndexLayout.SheetsOnly, ct);
      BenchMeta bundleLoad = await ReadMetaAsync(bundles, IndexLayout.BundleEntries, ct);
      BundleBenchmark benchmark = new(today, bundles, _world, _documents, _options.Settings, _time, _output);
      BundleResults results = (await benchmark.RunAsync(todayLoad, bundleLoad, ct)) with { Title = _options.Title };
      string? existing = File.Exists(_options.ReportPath) ? await File.ReadAllTextAsync(_options.ReportPath, ct) : null;
      string path = Path.GetFullPath(_options.ReportPath);
      Directory.CreateDirectory(Path.GetDirectoryName(path)!); // A file path always has a directory.
      await File.WriteAllTextAsync(path, BundleReportWriter.Merge(existing, results), ct);
      await _output.WriteLineAsync($"Report written to {path}");
    }
  }

  private OpenSearchBenchEngine Engine(string suffix, IndexLayout layout) =>
    new(_httpClient, _options.Index + suffix, _time, new BenchProperties(_world.Shape), layout);

  private async Task LoadAsync(OpenSearchBenchEngine engine, IndexLayout layout, CancellationToken ct)
  {
    await _output.WriteLineAsync($"Loading '{engine.IndexName}'");
    await engine.PrepareAsync(ct);
    long started = _time.GetTimestamp();
    long documents = await new IndexLoader(engine, _documents, _time, _output, layout).LoadAsync(_world, _options.LoadParallelism, _options.BatchSheets, ct);
    BenchMeta meta = new(_world.Shape, documents, _time.GetElapsedTime(started).TotalSeconds, _time.GetUtcNow());
    await engine.FinishLoadAsync(ct);
    await engine.WriteMetaAsync(JsonSerializer.Serialize(meta), ct);
    await engine.SettleAsync(ct);
  }

  private async Task<BenchMeta> ReadMetaAsync(OpenSearchBenchEngine engine, IndexLayout layout, CancellationToken ct)
  {
    if (!await engine.ExistsAsync(ct))
    {
      throw new InvalidOperationException($"There is no index '{engine.IndexName}'. Run the generate phase first.");
    }

    string json = await engine.ReadMetaAsync(ct) ?? throw new InvalidOperationException($"'{engine.IndexName}' holds no generated data. Generate again.");
    BenchMeta? meta = JsonSerializer.Deserialize<BenchMeta>(json);
    if (meta?.Shape != _world.Shape)
    {
      throw new InvalidOperationException($"'{engine.IndexName}' was generated with another shape. Pass the same values, or generate again.");
    }

    long expected = IndexLoader.DocumentCount(_world, layout) + 1;
    long actual = (await engine.StatusAsync(ct))?.NumDocs ?? 0;
    return actual == expected ? meta : throw new InvalidOperationException($"'{engine.IndexName}' holds {actual:N0} documents, expected {expected:N0}. Generate again.");
  }
}