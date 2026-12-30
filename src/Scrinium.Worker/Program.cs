using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Audit;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Audit;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Services;
using Scrinium.Worker;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker
{
  public class Program
  {
    // The lease owner on deliveries and rebuilds, and the heartbeat's instance id.
    private static readonly OutboxWorkerId WorkerInstanceId = OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid());

    public static async Task<int> Main(string[] args)
    {
      WorkerCommand command = WorkerCommand.Parse(args);
      if (command.Kind == WorkerCommandKind.Invalid)
      {
        await Console.Error.WriteLineAsync(command.ErrorMessage);
        return 1;
      }

      HostApplicationBuilder builder = Host.CreateApplicationBuilder(command.HostArgs.ToArray());
      ConfigureServices(builder);

      if (command.Kind == WorkerCommandKind.RebuildSearchIndex)
      {
        using (IHost rebuildHost = builder.Build())
        {
          return await RebuildSearchIndexAsync(rebuildHost);
        }
      }

      AddOutboxSignal(builder);
      builder.Services.AddHostedService<Worker>();
      builder.Services.AddHostedService<SearchIndexRebuildService>();

      // Health (ADMIN-1): the Worker's heartbeat and checks; it also deletes old heartbeats.
      builder.Services.AddScriniumHealth(builder.Configuration, ServiceKind.Worker, WorkerInstanceId.Value, prunesHeartbeats: true)
        .AddPostgres()
        .AddOpenSearch(OpenSearchServiceCollectionExtensions.Read(builder.Configuration).BaseUrl ?? string.Empty)
        .AddNotifyListener()
        .AddIndexMapping();
      using (IHost host = builder.Build())
      {
        await host.RunAsync();
      }

      return 0;
    }

    private static async Task<int> RebuildSearchIndexAsync(IHost host)
    {
      Console.WriteLine("Rebuilding the search index into a new index behind the alias. Search keeps working; a running Worker may take over the rebuild.");

      using (IServiceScope scope = host.Services.CreateScope())
      {
        SearchIndexRebuilder rebuilder = scope.ServiceProvider.GetRequiredService<SearchIndexRebuilder>();
        try
        {
          SearchIndexRebuild result = await rebuilder.RebuildAsync(WorkerInstanceId.Value);
          if (result.State == SearchIndexRebuildState.Done)
          {
            Console.WriteLine($"Rebuild done: {result.Done} sheets in {result.TargetIndex}.");
            return 0;
          }

          await Console.Error.WriteLineAsync($"Rebuild ended as {result.State}: {result.LastError}");
          return 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or DbException or DbUpdateException or OperationCanceledException)
        {
          await Console.Error.WriteLineAsync("Rebuild failed: " + ex.Message);
          return 1;
        }
      }
    }

    // Only the running Worker listens; the rebuild command needs no signal.
    private static void AddOutboxSignal(HostApplicationBuilder builder)
    {
      string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

      builder.Services.AddSingleton(PostgresNotifySignal.CreateDataSource(connectionString));
      builder.Services.AddSingleton<OutboxSignalLatch>();
      builder.Services.AddSingleton(NotifyChannel.Outbox);
      builder.Services.AddSingleton<PostgresNotifySignal>();
      builder.Services.AddSingleton<IOutboxSignal>(sp => sp.GetRequiredService<PostgresNotifySignal>());
      builder.Services.AddHostedService<OutboxSignalListener>();
    }

    private static void ConfigureServices(HostApplicationBuilder builder)
    {
      // 1. Persistence - PostgreSQL
      string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

      builder.Services.AddDbContext<ScriniumDbContext>(options =>
        options.UseNpgsql(connectionString));

      // 2. Repositories
      builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();
      builder.Services.AddScoped<IBundleRepository, BundleRepository>();
      builder.Services.AddScoped<ISheetRepository, SheetRepository>();
      builder.Services.AddScoped<IAclRepository, AclRepository>();
      builder.Services.AddScoped<IAccessTagRepository, AccessTagRepository>();
      builder.Services.AddScoped<ISourceFileRepository, SourceFileRepository>();
      builder.Services.AddScoped<IPrincipalRepository, PrincipalRepository>();
      builder.Services.AddScoped<ISearchIndexRebuildRepository, SearchIndexRebuildRepository>();
      builder.Services.AddScoped<ISearchRebuildSource, SearchRebuildSource>();

      // The actor of what the Worker queues itself (AUDIT-0: the index rebuild).
      builder.Services.AddSystemRequestOrigin(SystemProcesses.Worker, "Scrinium Worker");

      // 3. Search Service
      builder.Services.AddOpenSearch(builder.Configuration, withIndexInitializer: true);

      // 4. Outbox consumers
      builder.Services.AddSingleton(TimeProvider.System);
      builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
      builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
      builder.Services.AddSingleton(WorkerInstanceId);
      // Several Workers may run: index writes are serialized per bundle in PostgreSQL (ARCH-2c).
      builder.Services.AddScoped<IIndexWriteLock, PostgresIndexWriteLock>();
      builder.Services.AddSingleton<SearchMappingState>();
      builder.Services.AddScoped<SheetIndexEntryBuilder>();
      builder.Services.AddScoped<IOutboxConsumer, SearchIndexConsumer>();
      builder.Services.AddScoped<IOutboxConsumerGate, SearchIndexerGate>();
      // One per process: the pause outlives the batch that found OpenSearch unavailable (ISSUE-21).
      builder.Services.AddSingleton<SearchOutagePause>();
      builder.Services.AddSingleton<IOutboxConsumerGate>(sp => sp.GetRequiredService<SearchOutagePause>());
      builder.Services.AddScoped<IAccessTagReapplyService, AccessTagReapplyService>();
      builder.Services.AddScoped<IOutboxConsumer, AccessTagReapplyConsumer>();
      builder.Services.AddScoped<OutboxDispatcher>();
      builder.Services.AddScoped<IOutboxRetention, OutboxRetention>();

      // 5. Index rebuilds (ADMIN-1): run by the Worker and by the rebuild-search-index command
      builder.Services.TryAddSingleton<CurrentWork>();
      builder.Services.AddScoped<SearchIndexRebuildRunner>();
      builder.Services.AddScoped<SearchIndexRebuildRequester>();
      builder.Services.AddScoped<SearchIndexRebuilder>();
    }
  }
}