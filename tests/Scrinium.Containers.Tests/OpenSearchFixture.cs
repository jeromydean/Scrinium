using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's OpenSearch node (<see cref="ContainerImages.OpenSearch"/>, SEARCH-12 spike), run like the dev
/// stack's (single node, security plugin off), started by the first test that asks for an index. Each test
/// class gets its own index name.
/// </summary>
public sealed class OpenSearchFixture : IAsyncLifetime
{
  private const int HttpPort = 9200;

  private readonly SemaphoreSlim _gate = new(1, 1);
  private readonly Dictionary<Type, OpenSearchTestIndex> _indexes = new();
  private IContainer? _container;
  private Uri? _nodeUrl;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns <paramref name="testClass"/>'s index name on the node, starting the node on first call.</summary>
  public async Task<OpenSearchTestIndex> IndexForAsync(Type testClass, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(testClass);

    await _gate.WaitAsync(ct);
    try
    {
      if (_indexes.TryGetValue(testClass, out OpenSearchTestIndex? existing))
      {
        return existing;
      }

      Uri nodeUrl = await StartAsync(ct);
      OpenSearchTestIndex index = new(nodeUrl, TestNames.For(testClass));
      _indexes[testClass] = index;
      return index;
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
  private async Task<Uri> StartAsync(CancellationToken ct)
  {
    if (_nodeUrl is null)
    {
      ContainerStart.EnsureEnabled();
      IContainer container = new ContainerBuilder(ContainerImages.OpenSearch)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("DISABLE_SECURITY_PLUGIN", "true")
        .WithEnvironment("DISABLE_INSTALL_DEMO_CONFIG", "true")
        .WithEnvironment("OPENSEARCH_JAVA_OPTS", "-Xms512m -Xmx512m")
        .WithPortBinding(HttpPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
          request => request.ForPort(HttpPort).ForPath("/_cluster/health"),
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

      UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(HttpPort), "/");
      _nodeUrl = BaseAddress.Create(url.Uri.ToString());
      _container = container;
    }

    return _nodeUrl;
  }
}