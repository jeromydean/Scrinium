using System;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Authentication;
using Scrinium.API.Endpoints;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Storage.SeaweedFS;
using Scrinium.Ingestion;

namespace Scrinium.API
{
  public partial class Program
  {
    private static void Main(string[] args)
    {
      WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

      // Add services to the container.
      builder.Services.AddOpenApi();
      builder.Services.AddEndpointsApiExplorer();
      builder.Services.AddSwaggerGen();

      // 0. Authentication - JWT bearer tokens from the OIDC authority (Keycloak in dev)
      builder.Services.AddScriniumJwtAuthentication(builder.Configuration);

      // 1. Persistence - PostgreSQL
      string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

      builder.Services.AddDbContext<ScriniumDbContext>(options =>
        options.UseNpgsql(connectionString));

      // 2. Repositories
      builder.Services.AddScoped<IBundleRepository, BundleRepository>();
      builder.Services.AddScoped<ISheetRepository, SheetRepository>();
      builder.Services.AddScoped<ISourceFileRepository, SourceFileRepository>();
      builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();
      builder.Services.AddScoped<IAclRepository, AclRepository>();
      builder.Services.AddScoped<IDocumentNumberAllocator, PostgresDocumentNumberAllocator>();

      // 3. Storage - SeaweedFS
      builder.Services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Storage:SeaweedFS:BaseUrl")
          ?? throw new InvalidOperationException("Storage:SeaweedFS:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      });

      // 4. Search - Solr
      builder.Services.AddHttpClient<ISearchService, SolrSearchService>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
          ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      });

      // 5. Ingestion
      // TODO: MockDocumentSplitter fakes two pages per upload; replace with a real PDF splitter (see PLAN.md).
      builder.Services.AddScoped<IDocumentSplitter, MockDocumentSplitter>();
      // TODO: MockFileMetadataExtractor returns synthetic metadata; replace with the Tika extractor (ING-5).
      builder.Services.AddScoped<IFileMetadataExtractor, MockFileMetadataExtractor>();

      builder.Services.AddSingleton(TimeProvider.System);
      builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
      builder.Services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();
      builder.Services.AddScoped<ISheetHierarchyService, SheetHierarchyService>();

      // 6. Reading bundles and renditions (root-ACL checks)
      builder.Services.AddScoped<IBundleReader, BundleReader>();

      WebApplication app = builder.Build();

      // Configure the HTTP request pipeline.
      if (app.Environment.IsDevelopment())
      {
        app.UseSwagger();
        app.UseSwaggerUI();
      }

      app.UseHttpsRedirection();

      app.UseAuthentication();
      app.UseAuthorization();

      app.MapDocumentEndpoints();
      app.MapSearchEndpoints();
      app.MapBundleEndpoints();

      app.Run();
    }
  }
}