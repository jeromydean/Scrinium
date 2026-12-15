using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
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

    // Test Ingestion
    byte[] dummyFileContent = Encoding.UTF8.GetBytes("%PDF-1.4 simulated content");
    string fileName = "test_document.pdf";
    Identity newBundleId = Identity.New();

    Console.WriteLine($"Ingesting document into bundle {newBundleId}...");

    try
    {
      using (MemoryStream stream = new MemoryStream(dummyFileContent))
      {
        await ingestionService.IngestDocumentAsync(stream, fileName, newBundleId);
      }
      Console.WriteLine("Ingestion successful!");
    }
    catch (Exception ex)
    {
      Console.WriteLine($"Ingestion failed: {ex.Message}");
      Console.WriteLine(ex.StackTrace);
    }

    Console.WriteLine("Press any key to exit...");
    Console.ReadKey();
  }
}
