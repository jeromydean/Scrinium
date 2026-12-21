using System.Text;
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

  private static async Task<int> Main()
  {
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
          using (MemoryStream stream = new(Encoding.UTF8.GetBytes("%PDF-1.4 simulated content " + fileName)))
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
}