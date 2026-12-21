using System.Text.Json;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Reporting;
using Scrinium.SearchBenchmark.Running;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark;

/// <summary>
/// Entry point and composition root of the search ACL benchmark (SEARCH-7). Run it with
/// <c>docker/search-benchmark.ps1</c>, which starts the benchmark's own Solr container.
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
    {
      try
      {
        await output.WriteLineAsync($"Generating the world in memory: {options.Shape.Sheets:N0} sheets, seed {options.Shape.Seed}");
        BenchWorld world = WorldGenerator.Generate(options.Shape);
        await output.WriteLineAsync($"{world.Bundles.Count:N0} bundles, {world.OverriddenBundleCount:N0} with their own tokens, {world.Containers.Count} containers, {world.Users.Count:N0} users");

        SolrBenchClient client = new(solr, options.Core, time);
        BenchDocuments documents = new(world);
        IndexLoader loader = new(client, documents, time, output);
        if (await client.StatusAsync(CancellationToken.None) is null)
        {
          await output.WriteLineAsync($"Solr at {options.SolrUrl} has no core '{options.Core}'.");
          return BenchmarkExitCodes.Failed;
        }

        if (options.Phase is BenchmarkPhase.Generate or BenchmarkPhase.All)
        {
          await GenerateAsync(client, core, loader, world, options, time, output);
        }

        if (options.Phase is BenchmarkPhase.Run or BenchmarkPhase.All)
        {
          BenchMeta meta = await ReadMetaAsync(client, world, options.Shape);
          RunSettings run = options.Settings;
          await output.WriteLineAsync($"Run: {run.Requests} requests per point, {run.SameUserRepeats} repeats, {run.Warmup} warm-up, load {run.LoadClients} clients x {run.LoadSeconds} s, variants {string.Concat(run.Variants.Select(v => v.Letter()))}");
          BenchmarkRunner runner = new(client, world, loader, documents, options.Settings, time, output);
          RunResults results = await runner.RunAsync(meta, CancellationToken.None);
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
      catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
      {
        await output.WriteLineAsync("FAILED: " + ex.Message);
        return BenchmarkExitCodes.Failed;
      }
    }
  }

  private static async Task GenerateAsync(SolrBenchClient client, HttpClient core, IndexLoader loader, BenchWorld world, BenchmarkOptions options, TimeProvider time, TextWriter output)
  {
    await output.WriteLineAsync("Applying the production schema and the benchmark fields");
    await new SolrSchemaInitializer(core).EnsureSchemaAsync(CancellationToken.None);
    await new SolrSchemaInitializer(core, BenchSchema.Model).EnsureSchemaAsync(CancellationToken.None);

    await output.WriteLineAsync("Deleting the core's documents");
    await client.DeleteAllAsync(CancellationToken.None);

    long started = time.GetTimestamp();
    long documents = await loader.LoadAsync(world, options.LoadParallelism, options.BatchSheets, CancellationToken.None);
    BenchMeta meta = new(options.Shape, documents, time.GetElapsedTime(started).TotalSeconds, time.GetUtcNow());
    await client.WriteMetaAsync(JsonSerializer.Serialize(meta), CancellationToken.None);
    await output.WriteLineAsync($"Generated {documents:N0} documents in {TimeSpan.FromSeconds(meta.Seconds):hh\\:mm\\:ss}");
  }

  private static async Task<BenchMeta> ReadMetaAsync(SolrBenchClient client, BenchWorld world, DataShape shape)
  {
    string json = await client.ReadMetaAsync(CancellationToken.None)
      ?? throw new InvalidOperationException("The core holds no generated data. Run the generate phase first.");
    BenchMeta meta = JsonSerializer.Deserialize<BenchMeta>(json) ?? throw new InvalidOperationException("The core's meta document is empty.");
    if (meta.Shape != shape)
    {
      throw new InvalidOperationException($"The core was generated with another shape ({meta.Shape}). Pass the same values, or generate again.");
    }

    CoreStatus status = await client.StatusAsync(CancellationToken.None) ?? throw new InvalidOperationException("The core vanished.");
    long expected = world.TotalSheets + world.Bundles.Count + world.Containers.Count + 1;
    if (status.NumDocs != expected)
    {
      throw new InvalidOperationException($"The core holds {status.NumDocs:N0} documents, expected {expected:N0}. Generate again.");
    }

    return meta;
  }
}