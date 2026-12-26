using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Audit;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Audit;
using Scrinium.Infrastructure.Conversion.Gotenberg;
using Scrinium.Infrastructure.Extraction.Tika;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Infrastructure.Storage.S3;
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
    builder.Services.AddScoped<IPrincipalRepository, PrincipalRepository>();

    // The actor of everything the processing worker writes (AUDIT-0).
    builder.Services.AddSystemRequestOrigin(SystemProcesses.Processing, "Scrinium processing worker");

    // 3. Storage - S3 (D10)
    builder.Services.AddS3Storage(builder.Configuration);

    // 3b. Document conversion - Gotenberg (CONV-1): Office and text files to PDF. Only this worker calls it.
    builder.Services.AddHttpClient<IDocumentConverter, GotenbergDocumentConverter>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Conversion:Gotenberg:BaseUrl")
        ?? throw new InvalidOperationException("Conversion:Gotenberg:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.ConversionSection);

    // 3c. Metadata and page-text extraction - Apache Tika (ING-5). One typed client serves both roles.
    builder.Services.AddHttpClient<TikaExtractor>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Extraction:Tika:BaseUrl")
        ?? throw new InvalidOperationException("Extraction:Tika:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.ExtractionSection);
    builder.Services.AddTransient<IFileMetadataExtractor>(sp => sp.GetRequiredService<TikaExtractor>());
    builder.Services.AddTransient<IPageTextExtractor>(sp => sp.GetRequiredService<TikaExtractor>());

    // 3d. OCR - Tesseract through Tika's "ocr" preset (ING-3), on the same Tika server, with its own timeouts.
    builder.Services.AddHttpClient<IPageOcr, TikaOcr>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Extraction:Tika:BaseUrl")
        ?? throw new InvalidOperationException("Extraction:Tika:BaseUrl not configured.");
      client.BaseAddress = BaseAddress.Create(baseUrl);
    }).AddScriniumResilience(builder.Configuration, HttpResilience.OcrSection);

    // 4. Stages
    // The splitter renders in a child process (this executable's render command), so a crash or hang
    // in PDFium on an untrusted file ends only that process (ING-1).
    builder.Services.Configure<RenderProcessOptions>(builder.Configuration.GetSection(RenderProcessOptions.SectionName));
    builder.Services.AddSingleton(RenderCommandLine.ForCurrentProcess());
    builder.Services.AddSingleton<IRenderProcessRunner, ProcessRenderRunner>();
    builder.Services.AddScoped<OutOfProcessDocumentSplitter>();
    builder.Services.AddScoped<IDocumentSplitter>(sp => sp.GetRequiredService<OutOfProcessDocumentSplitter>());
    // Straightened copies of pages OCR reads poorly (ING-10): PDFium on an uploaded page, so in the child process too.
    builder.Services.AddScoped<IPageStraightener>(sp => sp.GetRequiredService<OutOfProcessDocumentSplitter>());
    // Barcodes (ING-8): PDFium and ZXingCpp on uploaded pages, so in the child process too.
    builder.Services.AddScoped<IPageBarcodeReader>(sp => sp.GetRequiredService<OutOfProcessDocumentSplitter>());
    // The invisible OCR text layer in page PDFs (VIEW-2): PDFsharp on the worker's own page PDFs, not untrusted files.
    builder.Services.AddSingleton<IOcrTextLayerWriter, OcrTextLayerWriter>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
    // Validated at startup; also the OCR and upload limits all jobs share (ING-12, STOR-6).
    builder.Services.AddProcessingOptions(builder.Configuration);
    builder.Services.AddSingleton<IConversionInputPreparer, OfficeFileInspector>();
    builder.Services.AddScoped<ConvertStage>();
    builder.Services.AddScoped<SplitStage>();
    builder.Services.AddScoped<ExtractStage>();
    builder.Services.AddScoped<BarcodeStage>();
    builder.Services.AddScoped<OcrStage>();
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
    OutboxWorkerId workerId = OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid());
    builder.Services.AddSingleton(workerId);
    builder.Services.AddHostedService<ProcessingWorker>();

    // 6. Health (ADMIN-1): the processing worker's heartbeat and checks.
    builder.Services.AddScriniumHealth(builder.Configuration, ServiceKind.Processing, workerId.Value)
      .AddPostgres()
      .AddBlobStorage()
      .AddTika(builder.Configuration.GetValue<string>("Extraction:Tika:BaseUrl") ?? string.Empty)
      .AddGotenberg(builder.Configuration.GetValue<string>("Conversion:Gotenberg:BaseUrl") ?? string.Empty);

    using (IHost host = builder.Build())
    {
      await host.RunAsync();
    }

    return 0;
  }
}