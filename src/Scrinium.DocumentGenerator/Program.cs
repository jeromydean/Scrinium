using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Infrastructure.Services;

namespace Scrinium.DocumentGenerator;

class Program
{
  static async Task Main(string[] args)
  {
    Console.WriteLine("Starting Document Generator...");

    ServiceCollection services = new ServiceCollection();

    // Setup DI (mirroring Program.cs of API)
    // In a real scenario, we'd load configuration from appsettings.json
    // For now, we'll use hardcoded values or assume environment is set up.

    services.AddDbContext<ScriniumDbContext>(options =>
      options.UseNpgsql("Host=localhost;Database=scrinium;Username=postgres;Password=postgres")); // Assuming default for dev

    services.AddScoped<IBundleRepository, BundleRepository>();
    services.AddScoped<ISheetRepository, SheetRepository>();
    services.AddScoped<IOutboxRepository, OutboxRepository>();
    services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();

    // Mocking or using actual implementations for storage and search
    // Since we are running this, let's assume the infrastructure is up (Docker)
    services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
    {
      client.BaseAddress = new Uri("http://localhost:8888"); // Typical SeaweedFS port
    });

    services.AddHttpClient<ISearchService, SolrSearchService>(client =>
    {
      client.BaseAddress = new Uri("http://localhost:8983/solr"); // Typical Solr port
    });

    ServiceProvider serviceProvider = services.BuildServiceProvider();

    IDocumentIngestionService ingestionService = serviceProvider.GetRequiredService<IDocumentIngestionService>();

    // Configuration for stress testing
    int numBundles = 5;
    int docsPerBundle = 3;

    Console.WriteLine($"Stress Testing: Creating {numBundles} bundles with {docsPerBundle} documents each.");

    byte[] dummyFileContent = Encoding.UTF8.GetBytes("%PDF-1.4 simulated content");
    string fileName = "test_document.pdf";

    for (int b = 0; b < numBundles; b++)
    {
      Identity newBundleId = Identity.New();
      Console.WriteLine($"\n--- Processing Bundle {b + 1}/{numBundles} (ID: {newBundleId}) ---");

      for (int d = 0; d < docsPerBundle; d++)
      {
        Console.WriteLine($"  Ingesting document {d + 1}/{docsPerBundle}...");

        try
        {
          using (MemoryStream stream = new MemoryStream(dummyFileContent))
          {
            await ingestionService.IngestDocumentAsync(stream, $"{fileName}_{b}_{d}", newBundleId, Array.Empty<string>());
          }
          Console.WriteLine("    [SUCCESS]");
        }
        catch (Exception ex)
        {
          Console.WriteLine($"    [FAILED] {ex.Message}");
        }
      }
    }

    Console.WriteLine("\nStress testing completed.");
    Console.WriteLine("Press any key to exit...");
    Console.ReadKey();
  }
}
