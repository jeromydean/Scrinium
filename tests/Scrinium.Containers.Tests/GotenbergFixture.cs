using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's Gotenberg container (<see cref="ContainerImages.Gotenberg"/>) with the dev stack's flags,
/// started by the first test that asks for it. Conversions don't share state, so tests need no isolation.
/// </summary>
public sealed class GotenbergFixture : IAsyncLifetime
{
  private const int GotenbergPort = 3000;

  private readonly SemaphoreSlim _gate = new(1, 1);
  private IContainer? _container;
  private Uri? _baseUrl;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns Gotenberg's base address (ending with <c>/</c>), starting the container on first call.</summary>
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
      // The same flags as docker-compose.yml.
      IContainer container = new ContainerBuilder(ContainerImages.Gotenberg)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .WithCommand(
          "gotenberg",
          "--api-timeout=120s",
          "--webhook-disable=true",
          "--chromium-disable-routes=true",
          "--libreoffice-restart-after=10")
        .WithPortBinding(GotenbergPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
          request => request.ForPort(GotenbergPort).ForPath("/health"),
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

      UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(GotenbergPort));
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