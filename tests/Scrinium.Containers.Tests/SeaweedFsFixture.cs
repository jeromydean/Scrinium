using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Storage.S3;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's SeaweedFS container (<see cref="ContainerImages.SeaweedFs"/>) with the dev stack's command (master,
/// volume, filer and S3 gateway in one process), started by the first test that asks for it. The gateway has two
/// identities: an administrator, which makes the bucket, and the app, limited to the actions the dev stack gives it.
/// Tests keep apart by using their own blob keys.
/// </summary>
public sealed class SeaweedFsFixture : IAsyncLifetime
{
  /// <summary>The bucket the fixture makes.</summary>
  public const string Bucket = "scrinium-tests";

  /// <summary>The administrator's keys, for setup and for looking inside the bucket.</summary>
  public const string AdminAccessKey = "scrinium-tests-admin";

  /// <summary>The secret of <see cref="AdminAccessKey"/>.</summary>
  public const string AdminSecretKey = "scrinium-tests-admin-secret";

  /// <summary>The app's keys: Read, Write and List on <see cref="Bucket"/> only.</summary>
  public const string AppAccessKey = "scrinium-tests-app";

  /// <summary>The secret of <see cref="AppAccessKey"/>.</summary>
  public const string AppSecretKey = "scrinium-tests-app-secret";

  private const int S3Port = 8333;
  private const string ConfigPath = "/etc/seaweedfs/s3.json";
  private const string S3Config =
    """
    {
      "identities": [
        {
          "name": "admin",
          "credentials": [ { "accessKey": "scrinium-tests-admin", "secretKey": "scrinium-tests-admin-secret" } ],
          "actions": [ "Admin" ]
        },
        {
          "name": "app",
          "credentials": [ { "accessKey": "scrinium-tests-app", "secretKey": "scrinium-tests-app-secret" } ],
          "actions": [ "Read:scrinium-tests", "Write:scrinium-tests", "List:scrinium-tests" ]
        }
      ]
    }
    """;

  private readonly SemaphoreSlim _gate = new(1, 1);
  private readonly List<AmazonS3Client> _clients = [];
  private IContainer? _container;
  private Uri? _s3Url;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>Returns blob storage on <see cref="Bucket"/> with the app's keys, starting the container on first call.</summary>
  public async Task<S3StorageService> StorageAsync(CancellationToken ct) =>
    new(await ClientAsync(AppAccessKey, AppSecretKey, ct), Bucket);

  /// <summary>Returns a client with the given keys, set up as the apps set theirs up. The fixture disposes it.</summary>
  public async Task<IAmazonS3> ClientAsync(string accessKey, string secretKey, CancellationToken ct)
  {
    await _gate.WaitAsync(ct);
    try
    {
      return Client(await S3UrlAsync(ct), accessKey, secretKey);
    }
    finally
    {
      _gate.Release();
    }
  }

  public async ValueTask DisposeAsync()
  {
    foreach (AmazonS3Client client in _clients)
    {
      client.Dispose();
    }

    if (_container is not null)
    {
      await _container.DisposeAsync();
    }

    _gate.Dispose();
  }

  // Called with the gate held.
  private async Task<Uri> S3UrlAsync(CancellationToken ct)
  {
    if (_s3Url is not null)
    {
      return _s3Url;
    }

    ContainerStart.EnsureEnabled();
    IContainer container = new ContainerBuilder(ContainerImages.SeaweedFs)
      .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
      .WithResourceMapping(Encoding.UTF8.GetBytes(S3Config), FilePath.Of(ConfigPath))
      .WithCommand("server", "-dir=/data", "-filer", "-s3", "-s3.port=8333", "-s3.config=" + ConfigPath, "-master.volumeSizeLimitMB=1024")
      .WithPortBinding(S3Port, true)
      .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(S3Port, wait => wait.WithTimeout(ContainerStart.Timeout)))
      .Build();
    try
    {
      using (CancellationTokenSource timeout = ContainerStart.TimeoutSource(ct))
      {
        await container.StartAsync(timeout.Token);
        UriBuilder url = new(Uri.UriSchemeHttp, container.Hostname, container.GetMappedPublicPort(S3Port));
        Uri s3Url = BaseAddress.Create(url.Uri.ToString());
        await CreateBucketAsync(Client(s3Url, AdminAccessKey, AdminSecretKey), timeout.Token);
        await WaitUntilWritableAsync(Client(s3Url, AppAccessKey, AppSecretKey), timeout.Token);
        _s3Url = s3Url;
      }
    }
    catch
    {
      await container.DisposeAsync();
      throw;
    }

    _container = container;
    return _s3Url;
  }

  private AmazonS3Client Client(Uri s3Url, string accessKey, string secretKey)
  {
    AmazonS3Config config = S3StorageServiceCollectionExtensions.CreateConfig(new S3StorageOptions { ServiceUrl = s3Url.ToString() });
    AmazonS3Client client = new(new BasicAWSCredentials(accessKey, secretKey), config);
    _clients.Add(client);
    return client;
  }

  private static async Task CreateBucketAsync(AmazonS3Client admin, CancellationToken ct)
  {
    bool created = await Poll.UntilAsync(() => SucceedsAsync(() => admin.PutBucketAsync(Bucket, ct)), ContainerStart.Timeout, ct);
    if (!created)
    {
      throw new InvalidOperationException("SeaweedFS did not create the test bucket in time.");
    }
  }

  // The gateway answers before the volume server has joined the master; writes fail until it has.
  private static async Task WaitUntilWritableAsync(AmazonS3Client app, CancellationToken ct)
  {
    S3StorageService storage = new(app, Bucket);
    bool writable = await Poll.UntilAsync(
      () => SucceedsAsync(async () =>
      {
        using (MemoryStream content = new([1]))
        {
          await storage.PutBlobAsync("probe", content, "application/octet-stream", ct);
        }
      }),
      ContainerStart.Timeout,
      ct);
    if (!writable)
    {
      throw new InvalidOperationException("SeaweedFS did not accept a write in time.");
    }
  }

  private static async Task<bool> SucceedsAsync(Func<Task> call)
  {
    try
    {
      await call();
      return true;
    }
    catch (Exception ex) when (ex is HttpRequestException or AmazonServiceException or AmazonClientException)
    {
      return false;
    }
  }
}