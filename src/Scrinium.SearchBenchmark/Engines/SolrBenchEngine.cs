using Scrinium.Infrastructure.Search.Solr;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Solr;

namespace Scrinium.SearchBenchmark.Engines;

/// <summary>
/// Solr under the benchmark (SEARCH-7): the production schema plus <see cref="BenchSchema"/>, every ACL
/// variant (<see cref="AclFilters"/>), requests from <see cref="BenchRequests"/>. Counts are exact.
/// </summary>
public sealed class SolrBenchEngine : IBenchEngine
{
  private const int ReadyAttempts = 120;
  private static readonly TimeSpan ReadyDelay = TimeSpan.FromSeconds(1);

  private readonly SolrBenchClient _client;
  private readonly HttpClient _core;
  private readonly BenchWorld _world;
  private readonly TimeProvider _time;

  /// <summary>Creates the engine.</summary>
  /// <param name="client">The Solr client (root address).</param>
  /// <param name="core">A client whose base address is the core, for the Schema API.</param>
  /// <param name="world">The generated world, for the variants that list containers.</param>
  /// <param name="time">The clock for the wait after a reload.</param>
  public SolrBenchEngine(SolrBenchClient client, HttpClient core, BenchWorld world, TimeProvider time)
  {
    ArgumentNullException.ThrowIfNull(client);
    ArgumentNullException.ThrowIfNull(core);
    ArgumentNullException.ThrowIfNull(world);
    ArgumentNullException.ThrowIfNull(time);
    _client = client;
    _core = core;
    _world = world;
    _time = time;
  }

  public string Name => "Solr";

  public string IndexName => _client.Core;

  public double CountTolerance => 0;

  public IReadOnlyList<AclVariant> SupportedVariants => AclVariants.All;

  public Task IndexAsync(IReadOnlyCollection<Dictionary<string, object>> documents, CancellationToken ct) => _client.IndexAsync(documents, ct);

  public Task CommitAsync(CancellationToken ct) => _client.CommitAsync(ct);

  public async Task<bool> ExistsAsync(CancellationToken ct) => await _client.StatusAsync(ct) is not null;

  public async Task PrepareAsync(CancellationToken ct)
  {
    await new SolrSchemaInitializer(_core).EnsureSchemaAsync(ct);
    await new SolrSchemaInitializer(_core, BenchSchema.Model).EnsureSchemaAsync(ct);
    await _client.DeleteAllAsync(ct);
  }

  public Task FinishLoadAsync(CancellationToken ct) => Task.CompletedTask;

  public Task<SelectResult> SearchAsync(AclVariant variant, QueryKind kind, string? userQuery, IReadOnlyList<string> tokens, int rows, bool readBundleIds, CancellationToken ct)
  {
    AclFilter filter = AclFilters.Build(variant, _world, tokens)
      ?? throw new InvalidOperationException("A generated user has no tokens.");
    return _client.SelectAsync(BenchRequests.SelectUrl(kind, userQuery, filter, rows), readBundleIds, ct);
  }

  public async Task ClearCachesAsync(CancellationToken ct)
  {
    await _client.ReloadAsync(ct);
    for (int attempt = 0; attempt < ReadyAttempts; attempt++)
    {
      try
      {
        await _client.SelectAsync(BenchUrls.Build("select", BenchUrls.Param("q", "*:*"), BenchUrls.Param("rows", "0"), BenchUrls.Param("wt", "json")), false, ct);
        return;
      }
      catch (HttpRequestException)
      {
        await Task.Delay(ReadyDelay, _time, ct);
      }
    }

    throw new InvalidOperationException($"Core {_client.Core} did not answer after the reload.");
  }

  public Task<CoreStatus?> StatusAsync(CancellationToken ct) => _client.StatusAsync(ct);

  public Task<SolrSystemInfo> SystemInfoAsync(CancellationToken ct) => _client.SystemInfoAsync(ct);

  public Task<string> SettingsNoteAsync(CancellationToken ct) => Task.FromResult(string.Empty);

  public Task<string?> ReadMetaAsync(CancellationToken ct) => _client.ReadMetaAsync(ct);

  public Task WriteMetaAsync(string json, CancellationToken ct) => _client.WriteMetaAsync(json, ct);
}