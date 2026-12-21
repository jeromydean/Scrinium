using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Conversion.Gotenberg;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Ingestion;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Processing;

/// <summary>
/// The processing worker (ARCH-3): its own deployable, scaled on queue depth (view <c>ingestion_queue</c>).
/// It turns accepted uploads into sheets: convert (Office and text files), split and render, extract, attach. Rendering code runs here,
/// never in the API.
/// </summary>
public static class Program
{
  /// <summary>Runs the processing worker, or the command its arguments name (<see cref="ProcessingCommand"/>).</summary>
  /// <param name="args">The command line.</param>
  /// <returns>The exit code: 0 when the service stopped normally; for <c>render</c>, a <see cref="RenderExitCodes"/> value.</returns>
  public static async Task<int> Main(string[] args)
  {
    ProcessingCommand command = ProcessingCommand.Parse(args);
    switch (command.Kind)
    {
      case ProcessingCommandKind.Invalid:
        await Console.Error.WriteLineAsync(command.ErrorMessage);
        return RenderExitCodes.BadArguments;
      case ProcessingCommandKind.Render:
        // The child process: no host, no database, no network. It reads only its two paths.
        return RenderCommand.Run(command.RequestPath ?? string.Empty, command.OutputDirectory ?? string.Empty, Console.Error);
    }

    HostApplicationBuilder builder = Host.CreateApplicationBuilder([.. command.HostArgs]);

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
    builder.Services.AddScoped<IRenditionRequestRepository, RenditionRequestRepository>();

    // 3. Storage - SeaweedFS
    builder.Services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Storage:SeaweedFS:BaseUrl")
        ?? throw new InvalidOperationException("Storage:SeaweedFS:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.StorageSection);

    // 3b. Document conversion - Gotenberg (CONV-1): Office and text files to PDF. Only this worker calls it.
    builder.Services.AddHttpClient<IDocumentConverter, GotenbergDocumentConverter>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Conversion:Gotenberg:BaseUrl")
        ?? throw new InvalidOperationException("Conversion:Gotenberg:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.ConversionSection);

    // 4. Stages
    // The splitter renders in a child process (this executable's render command), so a crash or hang
    // in PDFium on an untrusted file ends only that process (ING-1).
    builder.Services.Configure<RenderProcessOptions>(builder.Configuration.GetSection(RenderProcessOptions.SectionName));
    builder.Services.AddSingleton(RenderCommandLine.ForCurrentProcess());
    builder.Services.AddSingleton<IRenderProcessRunner, ProcessRenderRunner>();
    builder.Services.AddScoped<IDocumentSplitter, OutOfProcessDocumentSplitter>();
    // TODO: MockFileMetadataExtractor returns synthetic metadata; replace with the Tika extractor (ING-5).
    builder.Services.AddScoped<IFileMetadataExtractor, MockFileMetadataExtractor>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
    builder.Services.Configure<ProcessingOptions>(builder.Configuration.GetSection(ProcessingOptions.SectionName));
    // TODO: CONV-1c replaces the pass-through with the Office file inspector.
    builder.Services.AddSingleton<IConversionInputPreparer, PassThroughConversionInputPreparer>();
    builder.Services.AddScoped<ConvertStage>();
    builder.Services.AddScoped<SplitStage>();
    builder.Services.AddScoped<ExtractStage>();
    builder.Services.AddScoped<AttachStage>();
    builder.Services.AddScoped<IngestionPipeline>();
    builder.Services.AddScoped<RenditionRequestProcessor>();

    // 5. Wake-ups on new jobs and rendition requests (LISTEN scrinium_ingestion and scrinium_rendering), and the loop
    builder.Services.AddSingleton(PostgresNotifySignal.CreateDataSource(connectionString));
    builder.Services.AddSingleton<OutboxSignalLatch>();
    builder.Services.AddSingleton(NotifyChannel.Processing);
    builder.Services.AddSingleton<PostgresNotifySignal>();
    builder.Services.AddSingleton<IOutboxSignal>(sp => sp.GetRequiredService<PostgresNotifySignal>());
    builder.Services.AddHostedService<NotifySignalListener>();
    builder.Services.AddSingleton(OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid()));
    builder.Services.AddHostedService<ProcessingWorker>();

    using (IHost host = builder.Build())
    {
      await host.RunAsync();
    }

    return 0;
  }
}