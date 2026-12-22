using System.Text.Json;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Engines;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Reporting;
using Scrinium.SearchBenchmark.Running;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark;

/// <summary>
/// Entry point and composition root of the search ACL benchmark (SEARCH-7 on Solr, SEARCH-12b on
/// OpenSearch). Run it with <c>docker/search-benchmark.ps1</c>, which starts the benchmark's own container.
/// </summary>
internal static class Program
{
  private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(10);

  public static async Task<int> Main(string[] args)
  {
    BenchmarkOptions options;
    try
    {
      options = BenchmarkOptions.Parse(args, Path.Combine("docs", "benchmarks", "SEARCH-7.md"));
    }
    catch (ArgumentException ex)
    {
      await Console.Error.WriteLineAsync(ex.Message);
      await Console.Error.WriteLineAsync(BenchmarkOptions.Usage);
      return BenchmarkExitCodes.UsageError;
    }

    TextWriter output = Console.Out;
    TimeProvider time = TimeProvider.System;
    using (SocketsHttpHandler handler = new() { MaxConnectionsPerServer = Math.Max(options.LoadParallelism, options.Settings.LoadClients) + 4 })
    using (HttpClient solr = new(handler, disposeHandler: false) { BaseAddress = options.SolrUrl, Timeout = RequestTimeout })
    using (HttpClient core = new(handler, disposeHandler: false) { BaseAddress = new Uri(options.SolrUrl, Uri.EscapeDataString(options.Core) + "/"), Timeout = RequestTimeout })
    using (HttpClient openSearch = new(handler, disposeHandler: false) { BaseAddress = options.OpenSearchUrl, Timeout = RequestTimeout })
    {
      try
      {
        await output.WriteLineAsync($"Generating the world in memory: {options.Shape.Sheets:N0} sheets, seed {options.Shape.Seed}");
        BenchWorld world = WorldGenerator.Generate(options.Shape);
        await output.WriteLineAsync($"{world.Bundles.Count:N0} bundles, {world.OverriddenBundleCount:N0} with their own tokens, {world.Containers.Count} containers, {world.Users.Count:N0} users");

        IBenchEngine engine = options.Engine == BenchEngineKind.OpenSearch
          ? new OpenSearchBenchEngine(openSearch, options.Core, time)
          : new SolrBenchEngine(new SolrBenchClient(solr, options.Core, time), core, world, time);
        BenchDocuments documents = new(world);
        IndexLoader loader = new(engine, documents, time, output);
        bool generating = options.Phase is BenchmarkPhase.Generate or BenchmarkPhase.All;

        // OpenSearch creates the index while generating; Solr's core must exist already (the script precreates it).
        if (!(generating && options.Engine == BenchEngineKind.OpenSearch) && !await engine.ExistsAsync(CancellationToken.None))
        {
          await output.WriteLineAsync($"{engine.Name} has no core or index '{options.Core}'.");
          return BenchmarkExitCodes.Failed;
        }

        if (generating)
        {
          await GenerateAsync(engine, loader, world, options, time, output);
        }

        if (options.Phase is BenchmarkPhase.Run or BenchmarkPhase.All)
        {
          BenchMeta meta = await ReadMetaAsync(engine, world, options.Shape);
          RunSettings run = options.Settings;
          await output.WriteLineAsync($"Run on {engine.Name}: {run.Requests} requests per point, {run.SameUserRepeats} repeats, {run.Warmup} warm-up, load {run.LoadClients} clients x {run.LoadSeconds} s, variants {string.Concat(run.Variants.Select(v => v.Letter()))}");
          BenchmarkRunner runner = new(engine, world, loader, documents, options.Settings, time, output);
          RunResults results = (await runner.RunAsync(meta, CancellationToken.None)) with { Title = options.Title };
          string? existing = File.Exists(options.ReportPath) ? await File.ReadAllTextAsync(options.ReportPath) : null;
          Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.ReportPath))!);
          await File.WriteAllTextAsync(options.ReportPath, ReportWriter.Merge(existing, results));
          await output.WriteLineAsync($"Report written to {Path.GetFullPath(options.ReportPath)}");
        }

        return BenchmarkExitCodes.Done;
      }
      catch (BenchmarkMismatchException ex)
      {
        await output.WriteLineAsync("MISMATCH: " + ex.Message);
        return BenchmarkExitCodes.Failed;
      }
      catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException or KeyNotFoundException)
      {
        await output.WriteLineAsync("FAILED: " + ex.Message);
        return BenchmarkExitCodes.Failed;
      }
    }
  }

  private static async Task GenerateAsync(IBenchEngine engine, IndexLoader loader, BenchWorld world, BenchmarkOptions options, TimeProvider time, TextWriter output)
  {
    await output.WriteLineAsync($"Preparing {engine.Name} '{engine.IndexName}': the production schema and the benchmark fields, no documents");
    await engine.PrepareAsync(CancellationToken.None);

    long started = time.GetTimestamp();
    long documents = await loader.LoadAsync(world, options.LoadParallelism, options.BatchSheets, CancellationToken.None);
    BenchMeta meta = new(options.Shape, documents, time.GetElapsedTime(started).TotalSeconds, time.GetUtcNow());
    await engine.FinishLoadAsync(CancellationToken.None);
    await engine.WriteMetaAsync(JsonSerializer.Serialize(meta), CancellationToken.None);
    await output.WriteLineAsync($"Generated {documents:N0} documents in {TimeSpan.FromSeconds(meta.Seconds):hh\\:mm\\:ss}");
  }

  private static async Task<BenchMeta> ReadMetaAsync(IBenchEngine client, BenchWorld world, DataShape shape)
  {
    string json = await client.ReadMetaAsync(CancellationToken.None)
      ?? throw new InvalidOperationException("The core holds no generated data. Run the generate phase first.");
    BenchMeta meta = JsonSerializer.Deserialize<BenchMeta>(json) ?? throw new InvalidOperationException("The core's meta document is empty.");
    if (meta.Shape != shape)
    {
      throw new InvalidOperationException($"The core was generated with another shape ({meta.Shape}). Pass the same values, or generate again.");
    }

    CoreStatus status = await client.StatusAsync(CancellationToken.None) ?? throw new InvalidOperationException("The core or index vanished.");
    long expected = world.TotalSheets + world.Bundles.Count + world.Containers.Count + 1;
    if (status.NumDocs != expected)
    {
      throw new InvalidOperationException($"The core holds {status.NumDocs:N0} documents, expected {expected:N0}. Generate again.");
    }

    return meta;
  }
}