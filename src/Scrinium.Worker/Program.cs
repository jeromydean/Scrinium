using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Worker;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker
{
  public class Program
  {
    public static void Main(string[] args)
    {
      HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

      // 1. Persistence - PostgreSQL
      string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

      builder.Services.AddDbContext<ScriniumDbContext>(options =>
        options.UseNpgsql(connectionString));

      // 2. Repositories
      builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();
      builder.Services.AddScoped<ISheetRepository, SheetRepository>();
      builder.Services.AddScoped<IAclRepository, AclRepository>();

      // 3. Search Service
      builder.Services.AddHttpClient<ISearchService, SolrSearchService>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
          ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      });

      builder.Services.AddHttpClient<ISearchSchemaInitializer, SolrSchemaInitializer>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
          ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      });

      // 4. Outbox Handlers
      builder.Services.AddScoped<IOutboxMessageHandler, SheetIndexingHandler>();
      builder.Services.AddScoped<IOutboxMessageHandler, SheetRemovalHandler>();
      builder.Services.AddScoped<OutboxDispatcher>();

      // 5. Hosted Services
      builder.Services.AddHostedService<Worker>();

      IHost host = builder.Build();
      host.Run();
    }
  }
}