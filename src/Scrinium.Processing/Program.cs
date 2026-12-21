using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Ingestion;

namespace Scrinium.Processing;

/// <summary>
/// The processing worker (ARCH-3): its own deployable, scaled on queue depth (view <c>ingestion_queue</c>).
/// It turns accepted uploads into sheets: split and render, extract, attach. Rendering code runs here,
/// never in the API.
/// </summary>
public static class Program
{
  public static async Task Main(string[] args)
  {
    HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

    string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
      ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

    // 1. Persistence - PostgreSQL
    builder.Services.AddDbContext<ScriniumDbContext>(options => options.UseNpgsql(connectionString));

    // 2. Repositories
    builder.Services.AddScoped<IBundleRepository, BundleRepository>();
    builder.Services.AddScoped<ISheetRepository, SheetRepository>();
    builder.Services.AddScoped<ISourceFileRepository, SourceFileRepository>();
    builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();
    builder.Services.AddScoped<IIngestionJobRepository, IngestionJobRepository>();

    // 3. Storage - SeaweedFS
    builder.Services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Storage:SeaweedFS:BaseUrl")
        ?? throw new InvalidOperationException("Storage:SeaweedFS:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.StorageSection);

    // 4. Stages
    // TODO: MockDocumentSplitter fakes two pages per upload; replace with a real splitter (ING-1).
    builder.Services.AddScoped<IDocumentSplitter, MockDocumentSplitter>();
    // TODO: MockFileMetadataExtractor returns synthetic metadata; replace with the Tika extractor (ING-5).
    builder.Services.AddScoped<IFileMetadataExtractor, MockFileMetadataExtractor>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
    builder.Services.Configure<ProcessingOptions>(builder.Configuration.GetSection(ProcessingOptions.SectionName));
    builder.Services.AddScoped<SplitStage>();
    builder.Services.AddScoped<ExtractStage>();
    builder.Services.AddScoped<AttachStage>();
    builder.Services.AddScoped<IngestionPipeline>();

    // 5. Wake-ups on new jobs (LISTEN scrinium_ingestion), and the loop
    builder.Services.AddSingleton(PostgresNotifySignal.CreateDataSource(connectionString));
    builder.Services.AddSingleton<OutboxSignalLatch>();
    builder.Services.AddSingleton(NotifyChannel.Ingestion);
    builder.Services.AddSingleton<PostgresNotifySignal>();
    builder.Services.AddSingleton<IOutboxSignal>(sp => sp.GetRequiredService<PostgresNotifySignal>());
    builder.Services.AddHostedService<NotifySignalListener>();
    builder.Services.AddSingleton(OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid()));
    builder.Services.AddHostedService<ProcessingWorker>();

    using (IHost host = builder.Build())
    {
      await host.RunAsync();
    }
  }
}