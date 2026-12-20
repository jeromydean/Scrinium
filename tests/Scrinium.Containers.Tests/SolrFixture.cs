using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's Solr container (<see cref="ContainerImages.Solr"/>), run like the dev stack's
/// (<c>solr-precreate scrinium</c>, standalone), started by the first test that asks for a core.
/// Each test class gets its own core.
/// </summary>
public sealed class SolrFixture : IAsyncLifetime
{
  private const int SolrPort = 8983;
  private const string PrecreatedCore = "scrinium";
  private const string DefaultConfigSet = "/opt/solr/server/solr/configsets/_default";
  private const string SolrHome = "/var/solr/data/";

  private readonly SemaphoreSlim _gate = new(1, 1);
  private readonly Dictionary<Type, SolrTestCore> _cores = new();
  private IContainer? _container;
  private Uri? _solrBaseUrl;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns <paramref name="testClass"/>'s core, creating it on first call.</summary>
  public async Task<SolrTestCore> CoreForAsync(Type testClass, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(testClass);

    await _gate.WaitAsync(ct);
    try
    {
      if (_cores.TryGetValue(testClass, out SolrTestCore? existing))
      {
        return existing;
      }

      (IContainer container, Uri solrBaseUrl) = await StartAsync(ct);
      string name = TestNames.For(testClass);

      // Each core gets its own copy of the configset: a shared configset would share the managed
      // schema file the Schema API writes. In standalone mode CoreAdmin can't copy it, so copy here.
      ExecResult copy = await container.ExecAsync(["cp", "-r", DefaultConfigSet, SolrHome + name], ct);
      if (copy.ExitCode != 0)
      {
        throw new InvalidOperationException("Copying the Solr configset failed: " + copy.Stderr);
      }

      using (HttpClient admin = new() { BaseAddress = solrBaseUrl })
      using (HttpResponseMessage response = await admin.GetAsync(
        QueryString.Build("admin/cores", new("action", "CREATE"), new("name", name), new("instanceDir", name)),
        ct))
      {
        if (!response.IsSuccessStatusCode)
        {
          throw new InvalidOperationException("Creating Solr core failed: " + await response.Content.ReadAsStringAsync(ct));
        }
      }

      SolrTestCore core = new(solrBaseUrl, name);
      _cores[testClass] = core;
      return core;
    }
    finally
    {
      _gate.Release();
    }
  }

  public async ValueTask DisposeAsync()
  {
    if (_container is not null)
    {
      await _container.DisposeAsync();
    }

    _gate.Dispose();
  }

  // Call with the gate held.
  private async Task<(IContainer Container, Uri SolrBaseUrl)> StartAsync(CancellationToken ct)
  {
    if (_container is null || _solrBaseUrl is null)
    {
      ContainerStart.EnsureEnabled();
      IContainer container = new ContainerBuilder(ContainerImages.Solr)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .WithCommand("solr-precreate", PrecreatedCore)
        .WithEnvironment("SOLR_HEAP", "384m")
        .WithPortBinding(SolrPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
          request => request.ForPort(SolrPort).ForPath("/solr/admin/cores"),
          wait => wait.WithTimeout(ContainerStart.Timeout)))
        .Build();
      try
      {
        using (CancellationTokenSource timeout = ContainerStart.TimeoutSource(ct))
        {
          await container.StartAsync(timeout.Token);
        }
      }
      catch
      {
        await container.DisposeAsync();
        throw;
      }

      UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(SolrPort), "/solr/");
      _solrBaseUrl = BaseAddress.Create(url.Uri.ToString());
      _container = container;
    }

    return (_container, _solrBaseUrl);
  }
}