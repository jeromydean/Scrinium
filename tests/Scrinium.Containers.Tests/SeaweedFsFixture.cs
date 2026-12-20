using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's SeaweedFS container (<see cref="ContainerImages.SeaweedFs"/>) with the dev stack's command
/// (master, volume and filer in one process), started by the first test that asks for the filer.
/// Tests keep apart by using their own blob keys.
/// </summary>
public sealed class SeaweedFsFixture : IAsyncLifetime
{
  private const int FilerPort = 8888;
  private const string ProbePath = "/filer/files/scrinium-tests-probe";

  private readonly SemaphoreSlim _gate = new(1, 1);
  private IContainer? _container;
  private Uri? _filerUrl;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns the filer's base address, starting the container on first call.</summary>
  public async Task<Uri> FilerUrlAsync(CancellationToken ct)
  {
    await _gate.WaitAsync(ct);
    try
    {
      if (_filerUrl is not null)
      {
        return _filerUrl;
      }

      ContainerStart.EnsureEnabled();
      IContainer container = new ContainerBuilder(ContainerImages.SeaweedFs)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .WithCommand("server", "-dir=/data", "-filer", "-master.volumeSizeLimitMB=1024")
        .WithPortBinding(FilerPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
          request => request.ForPort(FilerPort).ForPath("/"),
          wait => wait.WithTimeout(ContainerStart.Timeout)))
        .Build();
      try
      {
        using (CancellationTokenSource timeout = ContainerStart.TimeoutSource(ct))
        {
          await container.StartAsync(timeout.Token);
          UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(FilerPort));
          Uri filerUrl = BaseAddress.Create(url.Uri.ToString());
          await WaitUntilWritableAsync(filerUrl, timeout.Token);
          _filerUrl = filerUrl;
        }
      }
      catch
      {
        await container.DisposeAsync();
        throw;
      }

      _container = container;
      return _filerUrl;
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

  // The filer answers before the volume server has joined the master; writes fail until it has.
  private static async Task WaitUntilWritableAsync(Uri filerUrl, CancellationToken ct)
  {
    using (HttpClient client = new() { BaseAddress = filerUrl })
    {
      bool writable = await Poll.UntilAsync(
        async () =>
        {
          try
          {
            using (ByteArrayContent content = new([1]))
            using (HttpResponseMessage response = await client.PutAsync(ProbePath, content, ct))
            {
              return response.IsSuccessStatusCode;
            }
          }
          catch (HttpRequestException)
          {
            return false;
          }
        },
        ContainerStart.Timeout,
        ct);
      if (!writable)
      {
        throw new InvalidOperationException("The SeaweedFS filer did not accept a write in time.");
      }
    }
  }
}