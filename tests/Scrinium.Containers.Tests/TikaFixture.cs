using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's Tika container (<see cref="ContainerImages.Tika"/>) with the dev stack's settings
/// (<c>docker/tika/tika-config.json</c>, copied in), started by the first test that asks for it. Parses don't share
/// state, so tests need no isolation.
/// </summary>
public sealed class TikaFixture : IAsyncLifetime
{
  private const int TikaPort = 9998;
  private const string ConfigPath = "/tika-config.json";

  private readonly SemaphoreSlim _gate = new(1, 1);
  private IContainer? _container;
  private Uri? _baseUrl;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns Tika's base address (ending with <c>/</c>), starting the container on first call.</summary>
  public async Task<Uri> BaseUrlAsync(CancellationToken ct)
  {
    await _gate.WaitAsync(ct);
    try
    {
      if (_baseUrl is not null)
      {
        return _baseUrl;
      }

      ContainerStart.EnsureEnabled();
      byte[] config = await File.ReadAllBytesAsync(RepositoryRoot.TikaConfigPath(), ct);
      // The same command and settings as docker-compose.yml.
      IContainer container = new ContainerBuilder(ContainerImages.Tika)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .WithResourceMapping(config, FilePath.Of(ConfigPath))
        .WithCommand("-c", ConfigPath)
        .WithPortBinding(TikaPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
          request => request.ForPort(TikaPort).ForPath("/version"),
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

      UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(TikaPort));
      _baseUrl = BaseAddress.Create(url.Uri.ToString());
      _container = container;
      return _baseUrl;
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
}