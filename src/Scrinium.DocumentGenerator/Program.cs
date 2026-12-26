using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.DocumentGenerator.Load;
using Scrinium.DocumentGenerator.Samples;
using Scrinium.Infrastructure.Audit;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Storage.S3;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator;

/// <summary>
/// Stress-test console: uploads synthetic documents against a running local stack. The processing
/// worker (src/Scrinium.Processing) turns them into sheets.
/// Requires the <c>ConnectionStrings__DefaultConnection</c>, <c>Storage__S3__AccessKey</c> and
/// <c>Storage__S3__SecretKey</c> environment variables (secrets are not stored in appsettings).
/// </summary>
internal static class Program
{
  private const string ConnectionStringVariable = "ConnectionStrings__DefaultConnection";
  private const string StorageAccessKeyVariable = "Storage__S3__AccessKey";
  private const string StorageSecretKeyVariable = "Storage__S3__SecretKey";
  private const string DevStorageUrl = "http://localhost:8333/";

  // The seed command's tokens come from the environment, never from arguments, so they don't show in process lists.
  private const string UserTokenVariable = "SCRINIUM_SEED_USER_TOKEN";
  private const string AdminTokenVariable = "SCRINIUM_SEED_ADMIN_TOKEN";
  private const string UserRefreshTokenVariable = "SCRINIUM_SEED_USER_REFRESH_TOKEN";
  private const string AdminRefreshTokenVariable = "SCRINIUM_SEED_ADMIN_REFRESH_TOKEN";

  // The local dev database, for spreading the sample set's upload dates.
  private const string SeedDatabaseVariable = "SCRINIUM_SEED_DATABASE";
  private const string ApiClient = "api";
  private const string TokenClient = "keycloak";

  // Where seed progress is kept, relative to the repository root (git ignores artifacts/).
  private static readonly string ProgressFolder = Path.Combine("artifacts", "seed");

  // The generator uploads as its own service principal (a Scrinium process, so no issuer), recorded as
  // UploadedBy on every sheet it makes.
  private const string GeneratorClientId = "scrinium-document-generator";

  // Generated documents are readable by the dev realm's scrinium-users group (docker/keycloak/import).
  private const string DevIssuer = "http://localhost:8180/realms/scrinium";
  private const string DevUsersGroupId = "0b1c4d2e-0000-4000-8000-000000000a02";

  private const string Usage =
    """
    Usage: Scrinium.DocumentGenerator [command]
      (no command)                            Upload synthetic multi-page PDFs into 5 bundles. Needs the dev stack and
                                              the environment variables ConnectionStrings__DefaultConnection,
                                              Storage__S3__AccessKey and Storage__S3__SecretKey.
      sample-pdf <path> <run-id>              Write a 3-page synthetic PDF that names the run id on every page.
      benchmark-renditions [samples-folder]   Render generated samples and the folder's files as at upload and print
                                              their page PDF sizes against the originals (ING-1, D19).
      seed [options]                          Load the sample document set through the API, or write it to a folder
                                              with --output (TEST-5). "seed --help" lists the options.
      search-load [options]                   Search the API as desktop users do, for demos (ADMIN-4; docker/search-load.ps1).
                                              "search-load --help" lists the options.
    """;

  private static async Task<int> Main(string[] args)
  {
    if (args.Length > 0)
    {
      return await RunCommandAsync(args);
    }

    string? connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
    if (string.IsNullOrWhiteSpace(connectionString))
    {
      await Console.Error.WriteLineAsync($"Set the {ConnectionStringVariable} environment variable.");
      return 1;
    }

    string? accessKey = Environment.GetEnvironmentVariable(StorageAccessKeyVariable);
    string? secretKey = Environment.GetEnvironmentVariable(StorageSecretKeyVariable);
    if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
    {
      await Console.Error.WriteLineAsync($"Set the {StorageAccessKeyVariable} and {StorageSecretKeyVariable} environment variables.");
      return 1;
    }

    ServiceCollection services = new();
    services.AddLogging();
    services.AddDbContext<ScriniumDbContext>(options => options.UseNpgsql(connectionString));

    services.AddScoped<IAclRepository, AclRepository>();
    services.AddScoped<IPrincipalRepository, PrincipalRepository>();
    services.AddScoped<IBundleRepository, BundleRepository>();
    services.AddScoped<IIngestionJobRepository, IngestionJobRepository>();
    services.AddScoped<ISheetRepository, SheetRepository>();
    services.AddScoped<ISourceFileRepository, SourceFileRepository>();
    services.AddScoped<IOutboxRepository, OutboxRepository>();
    services.AddScoped<ITagRepository, TagRepository>();
    services.AddScoped<IAccessTagRepository, AccessTagRepository>();
    services.AddScoped<IDocumentTypeRepository, DocumentTypeRepository>();
    services.AddScoped<IStatusRepository, StatusRepository>();
    services.AddScoped<IDocumentNumberAllocator, PostgresDocumentNumberAllocator>();
    services.AddSingleton(TimeProvider.System);
    services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
    services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();
    // The generator's own service principal is the actor of what it writes (AUDIT-0).
    services.AddSystemRequestOrigin(GeneratorClientId, GeneratorClientId);

    services.AddS3Storage(new S3StorageOptions { ServiceUrl = DevStorageUrl, AccessKey = accessKey, SecretKey = secretKey });

    using (ServiceProvider serviceProvider = services.BuildServiceProvider(validateScopes: true))
    using (IServiceScope scope = serviceProvider.CreateScope())
    {
      IDocumentIngestionService ingestionService = scope.ServiceProvider.GetRequiredService<IDocumentIngestionService>();
      IPrincipalRepository principals = scope.ServiceProvider.GetRequiredService<IPrincipalRepository>();
      Principal generator = await principals.ResolveServiceAsync(null, GeneratorClientId, GeneratorClientId);
      Principal users = await principals.ResolveGroupAsync(DevIssuer, DevUsersGroupId, "scrinium-users");
      // A dev tool writing to the database directly: it acts with the group's token and gives the group Write,
      // so it can append to the bundles it just created (the API never gives a service a token).
      string usersToken = PrincipalTokens.ForGroup(users.Id);
      return await RunAsync(ingestionService, new Uploader(generator.Id, [usersToken], [new AccessEntry(usersToken, AccessLevel.Write, AclSource.UploadDefault)]));
    }
  }

  private static async Task<int> RunAsync(IDocumentIngestionService ingestionService, Uploader uploader)
  {
    const int numBundles = 5;
    const int docsPerBundle = 3;
    int failures = 0;

    Console.WriteLine($"Stress Testing: Creating {numBundles} bundles with {docsPerBundle} documents each.");

    for (int b = 0; b < numBundles; b++)
    {
      Identity? bundleId = null;
      Console.WriteLine($"--- Processing Bundle {b + 1}/{numBundles} ---");

      for (int d = 0; d < docsPerBundle; d++)
      {
        try
        {
          // Unique content per document, so identical uploads are not stored once and reused.
          string fileName = $"test_document_{b}_{d}.pdf";
          using (MemoryStream stream = new(SamplePdf(fileName)))
          {
            // The first document creates the bundle; the rest are appended to it.
            bundleId = (await ingestionService.IngestDocumentAsync(stream, fileName, ContentTypes.Pdf, bundleId, uploader)).BundleId;
          }

          Console.WriteLine($"  Document {d + 1}/{docsPerBundle} ingested into {bundleId}");
        }
        catch (Exception ex)
        {
          failures++;
          await Console.Error.WriteLineAsync($"  Document {d + 1}/{docsPerBundle} FAILED: {ex.Message}");
        }
      }
    }

    Console.WriteLine($"Stress testing completed with {failures} failure(s).");
    return failures == 0 ? 0 : 1;
  }

  private static async Task<int> RunCommandAsync(string[] args)
  {
    switch (args[0])
    {
      case "sample-pdf" when args.Length == 3:
        await File.WriteAllBytesAsync(args[1], SamplePdf(args[2]));
        return 0;
      case "seed":
        return await SeedAsync(args[1..]);
      case "search-load":
        return await SearchLoadAsync(args[1..]);
      case "benchmark-renditions" when args.Length is 1 or 2:
        Console.WriteLine(RenditionBenchmark.Header(TimeProvider.System.GetLocalNow()));
        Console.WriteLine();
        RenditionBenchmark.Run(args.Length == 2 ? args[1] : null, Console.Out);
        return 0;
      default:
        await Console.Error.WriteLineAsync(Usage);
        return 2;
    }
  }

  private static async Task<int> SeedAsync(string[] args)
  {
    if (!SeedOptions.TryParse(args, out SeedOptions? options, out string? error))
    {
      await Console.Error.WriteLineAsync(error);
      await Console.Error.WriteLineAsync(SeedOptions.Usage);
      return 2;
    }

    using (CancellationTokenSource cancellation = new())
    {
      ConsoleCancelEventHandler onCancel = (_, e) =>
      {
        e.Cancel = true;
        cancellation.Cancel();
      };
      Console.CancelKeyPress += onCancel;
      try
      {
        return options.IsExport
          ? await new SampleExporter(new FileSampleFileSink(options.OutputFolder), TimeProvider.System, Console.Out)
            .ExportAsync(options, "Scrinium.DocumentGenerator seed " + string.Join(' ', args), cancellation.Token)
          : await UploadSampleSetAsync(options, cancellation.Token);
      }
      catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
      {
        await Console.Error.WriteLineAsync("Interrupted. Run the same command again to resume.");
        return 1;
      }
      finally
      {
        Console.CancelKeyPress -= onCancel;
      }
    }
  }

  private static async Task<int> SearchLoadAsync(string[] args)
  {
    if (!SearchLoadOptions.TryParse(args, out SearchLoadOptions? options, out string? error))
    {
      await Console.Error.WriteLineAsync(error);
      await Console.Error.WriteLineAsync(SearchLoadOptions.Usage);
      return 2;
    }

    if (ReadCredentials(options.DevUsers) is not { } credentials)
    {
      await Console.Error.WriteLineAsync($"Set {string.Join(" and ", options.DevUsers.Select(u => VariablesOf(u).Token))} (docker/search-load.ps1 does this).");
      return 1;
    }

    ServiceCollection services = new();
    services.AddHttpClient(TokenClient);
    services.AddSingleton<ISeedTokenSource>(sp => new DevTokenProvider(
      sp.GetRequiredService<IHttpClientFactory>().CreateClient(TokenClient),
      options.TokenUrl,
      TimeProvider.System,
      credentials));
    foreach (SampleUploader user in options.DevUsers)
    {
      services.AddHttpClient(user.ToString(), client => client.BaseAddress = options.Api)
        .AddHttpMessageHandler(sp => new DevTokenHandler(sp.GetRequiredService<ISeedTokenSource>(), user));
    }

    using (ServiceProvider provider = services.BuildServiceProvider())
    using (CancellationTokenSource cancellation = new())
    {
      ConsoleCancelEventHandler onCancel = (_, e) =>
      {
        e.Cancel = true;
        cancellation.Cancel();
      };
      Console.CancelKeyPress += onCancel;
      try
      {
        IHttpClientFactory clients = provider.GetRequiredService<IHttpClientFactory>();
        SearchLoadRunner runner = new(
          [.. options.DevUsers.Select(user => new ScriniumApiClient(clients.CreateClient(user.ToString()), TimeProvider.System))],
          new SearchLoadPlan(options.Rate, options.Pattern, options.MaxInFlight),
          new SearchQueryMix(options.Seed),
          TimeProvider.System,
          Console.Out);
        return await runner.RunAsync(options.Duration, cancellation.Token);
      }
      finally
      {
        Console.CancelKeyPress -= onCancel;
      }
    }
  }

  private static async Task<int> UploadSampleSetAsync(SeedOptions options, CancellationToken cancellationToken)
  {
    if (ReadCredentials([SampleUploader.User, SampleUploader.Admin]) is not { } credentials)
    {
      await Console.Error.WriteLineAsync($"Set {UserTokenVariable} and {AdminTokenVariable} (docker/seed-sample-data.ps1 does this).");
      return 1;
    }

    IUploadDateStore? dates = null;
    if (options.SpreadDays > 0)
    {
      if (NullIfEmpty(Environment.GetEnvironmentVariable(SeedDatabaseVariable)) is not { } database)
      {
        await Console.Error.WriteLineAsync($"Set {SeedDatabaseVariable} to the dev database (docker/seed-sample-data.ps1 does this), or pass --spread-days 0.");
        return 1;
      }

      try
      {
        dates = new DatabaseUploadDateStore(database);
      }
      catch (ArgumentException exception)
      {
        await Console.Error.WriteLineAsync($"{SeedDatabaseVariable} can't be used: {exception.Message}");
        return 1;
      }
    }

    ServiceCollection services = new();
    services.AddHttpClient(TokenClient);
    services.AddHttpClient(ApiClient, client =>
    {
      client.BaseAddress = options.Api;
      client.Timeout = TimeSpan.FromMinutes(5);
    });

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      IHttpClientFactory clients = provider.GetRequiredService<IHttpClientFactory>();
      using (DevTokenProvider tokens = new(clients.CreateClient(TokenClient), options.TokenUrl, TimeProvider.System, credentials))
      {
        SampleSeeder seeder = new(clients.CreateClient(ApiClient), tokens, new FileSeedProgressStore(ProgressFolder), dates, TimeProvider.System, Console.Out);
        try
        {
          return await seeder.RunAsync(options, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
          await Console.Error.WriteLineAsync($"The API at {options.Api} did not answer as expected: {exception.Message}");
          return 1;
        }
        catch (DbException exception)
        {
          await Console.Error.WriteLineAsync($"The upload dates could not be written to the database: {exception.Message} Run the same command again to finish.");
          return 1;
        }
        catch (InvalidOperationException exception)
        {
          await Console.Error.WriteLineAsync(exception.Message);
          return 1;
        }
      }
    }
  }

  // The dev users' tokens from the environment, or null when an access token is missing.
  private static Dictionary<SampleUploader, DevCredential>? ReadCredentials(IReadOnlyList<SampleUploader> users)
  {
    Dictionary<SampleUploader, DevCredential> credentials = [];
    foreach (SampleUploader user in users)
    {
      (string tokenVariable, string refreshTokenVariable) = VariablesOf(user);
      if (NullIfEmpty(Environment.GetEnvironmentVariable(tokenVariable)) is not { } token)
      {
        return null;
      }

      credentials[user] = new DevCredential(token, NullIfEmpty(Environment.GetEnvironmentVariable(refreshTokenVariable)));
    }

    return credentials;
  }

  private static (string Token, string RefreshToken) VariablesOf(SampleUploader user) => user == SampleUploader.Admin
    ? (AdminTokenVariable, AdminRefreshTokenVariable)
    : (UserTokenVariable, UserRefreshTokenVariable);

  private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

  // A valid 3-page synthetic PDF; the run id (or file name) on every page makes each one a new source file.
  private static byte[] SamplePdf(string runId) =>
    SyntheticPdf.CreateDocument(Enumerable.Range(1, 3)
      .Select(page => (IReadOnlyList<string>)["Scrinium synthetic sample " + runId, "Synthetic page " + page.ToString(System.Globalization.CultureInfo.InvariantCulture)])
      .ToList());
}