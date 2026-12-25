using System.Text;
using System.Text.Json.Nodes;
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

      _container = await StartAsync(await File.ReadAllBytesAsync(RepositoryRoot.TikaConfigPath(), ct), ct);
      _baseUrl = UrlOf(_container);
      return _baseUrl;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>Starts a Tika container of its own with <paramref name="config"/>; the caller disposes it.</summary>
  public static async Task<IContainer> StartAsync(byte[] config, CancellationToken ct)
  {
    ContainerStart.EnsureEnabled();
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

      return container;
    }
    catch
    {
      await container.DisposeAsync();
      throw;
    }
  }

  /// <summary>The base address (ending with <c>/</c>) of a container from <see cref="StartAsync"/>.</summary>
  public static Uri UrlOf(IContainer container)
  {
    ArgumentNullException.ThrowIfNull(container);
    UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(TikaPort));
    return BaseAddress.Create(url.Uri.ToString());
  }

  /// <summary>The dev stack's settings with a single fork, so Tika is full while it reads one file, and <paramref name="wait"/> until it says so.</summary>
  public static byte[] ConfigWithOneFork(TimeSpan wait)
  {
    JsonNode config = JsonNode.Parse(File.ReadAllText(RepositoryRoot.TikaConfigPath())) ?? throw new InvalidOperationException("The Tika config is empty.");
    JsonNode pipes = config["pipes"] ?? throw new InvalidOperationException("The Tika config has no pipes section.");
    pipes["numClients"] = 1;
    pipes["maxWaitForClientMillis"] = (int)wait.TotalMilliseconds;
    return Encoding.UTF8.GetBytes(config.ToJsonString());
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