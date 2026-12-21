using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Worker;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker
{
  public class Program
  {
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
      using (IHost host = builder.Build())
      {
        await host.RunAsync();
      }

      return 0;
    }

    private static async Task<int> RebuildSearchIndexAsync(IHost host)
    {
      Console.WriteLine("Rebuilding the search index. Stop the normal Worker first: this command doesn't coordinate with it.");

      using (IServiceScope scope = host.Services.CreateScope())
      {
        SearchIndexRebuilder rebuilder = scope.ServiceProvider.GetRequiredService<SearchIndexRebuilder>();
        try
        {
          int queued = await rebuilder.RebuildAsync();
          Console.WriteLine($"Rebuild queued {queued} bundles and sheets. Start the Worker to index them.");
          return 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or DbException or DbUpdateException or OperationCanceledException)
        {
          await Console.Error.WriteLineAsync("Rebuild failed: " + ex.Message);
          return 1;
        }
      }
    }

    // Only the running Worker listens; the rebuild command exits after queueing.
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
      builder.Services.AddScoped<ISourceFileRepository, SourceFileRepository>();

      // 3. Search Service
      builder.Services.AddHttpClient<ISearchService, SolrSearchService>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
          ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      }).AddScriniumResilience(builder.Configuration, HttpResilience.SearchSection);

      builder.Services.AddHttpClient<ISearchSchemaInitializer, SolrSchemaInitializer>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
          ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      }).AddScriniumResilience(builder.Configuration, HttpResilience.SearchSection);

      // 4. Outbox consumers
      builder.Services.AddSingleton(TimeProvider.System);
      builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
      builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
      builder.Services.AddSingleton(OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid()));
      // Several Workers may run: index writes are serialized per sheet and bundle in PostgreSQL (ARCH-2c).
      builder.Services.AddScoped<IIndexWriteLock, PostgresIndexWriteLock>();
      builder.Services.AddScoped<IOutboxConsumer, SearchIndexConsumer>();
      builder.Services.AddScoped<OutboxDispatcher>();
      builder.Services.AddScoped<IOutboxRetention, OutboxRetention>();

      // 5. Index rebuild (the rebuild-search-index command)
      builder.Services.AddScoped<SearchIndexRebuilder>();
    }
  }
}