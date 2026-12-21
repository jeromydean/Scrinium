using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator;

/// <summary>
/// Stress-test console: uploads synthetic documents against a running local stack. The processing
/// worker (src/Scrinium.Processing) turns them into sheets.
/// Requires the <c>ConnectionStrings__DefaultConnection</c> environment variable
/// (the connection string is a secret and is not stored in the repository).
/// </summary>
internal static class Program
{
  private const string ConnectionStringVariable = "ConnectionStrings__DefaultConnection";

  // Synthetic token so generated documents are visible to administrators in search.
  private static readonly string[] GeneratorTokens = ["role_admin"];

  // Recorded as UploadedBy on every sheet the generator makes.
  private const string GeneratorUploader = "scrinium-document-generator";

  private const string Usage =
    """
    Usage: Scrinium.DocumentGenerator [command]
      (no command)                            Upload synthetic multi-page PDFs into 5 bundles (needs the dev stack).
      sample-pdf <path> <run-id>              Write a 3-page synthetic PDF that names the run id on every page.
      benchmark-renditions [samples-folder]   Render generated samples and the folder's files as at upload and print
                                              their page PDF sizes against the originals (ING-1, D19).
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

    ServiceCollection services = new();
    services.AddLogging();
    services.AddDbContext<ScriniumDbContext>(options => options.UseNpgsql(connectionString));

    services.AddScoped<IAclRepository, AclRepository>();
    services.AddScoped<IBundleRepository, BundleRepository>();
    services.AddScoped<IIngestionJobRepository, IngestionJobRepository>();
    services.AddScoped<ISheetRepository, SheetRepository>();
    services.AddScoped<ISourceFileRepository, SourceFileRepository>();
    services.AddScoped<IOutboxRepository, OutboxRepository>();
    services.AddScoped<IDocumentNumberAllocator, PostgresDocumentNumberAllocator>();
    services.AddSingleton(TimeProvider.System);
    services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
    services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();

    services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
      client.BaseAddress = BaseAddress.Create("http://localhost:8888/"));
    services.AddHttpClient<ISearchService, SolrSearchService>(client =>
      client.BaseAddress = BaseAddress.Create("http://localhost:8983/solr/scrinium/"));

    using (ServiceProvider serviceProvider = services.BuildServiceProvider(validateScopes: true))
    using (IServiceScope scope = serviceProvider.CreateScope())
    {
      IDocumentIngestionService ingestionService = scope.ServiceProvider.GetRequiredService<IDocumentIngestionService>();
      return await RunAsync(ingestionService);
    }
  }

  private static async Task<int> RunAsync(IDocumentIngestionService ingestionService)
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
            bundleId = (await ingestionService.IngestDocumentAsync(stream, fileName, ContentTypes.Pdf, bundleId, GeneratorTokens, GeneratorUploader)).BundleId;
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

  // A valid 3-page synthetic PDF; the run id (or file name) on every page makes each one a new source file.
  private static byte[] SamplePdf(string runId) =>
    SyntheticPdf.CreateDocument(Enumerable.Range(1, 3)
      .Select(page => (IReadOnlyList<string>)["Scrinium synthetic sample " + runId, "Synthetic page " + page.ToString(System.Globalization.CultureInfo.InvariantCulture)])
      .ToList());
}