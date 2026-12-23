using System;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Authentication;
using Scrinium.API.Endpoints;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Http;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Services.Uploads;
using Scrinium.Infrastructure.Storage.SeaweedFS;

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
      builder.Services.AddScoped<IIngestionJobRepository, IngestionJobRepository>();
      builder.Services.AddScoped<IUploadRetryService, UploadRetryService>();
      builder.Services.AddSingleton<IndexStatusCache>();
      builder.Services.AddScoped<IIndexStatusService, IndexStatusService>();

      // 3. Storage - SeaweedFS
      builder.Services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
      {
        string baseUrl = builder.Configuration.GetValue<string>("Storage:SeaweedFS:BaseUrl")
          ?? throw new InvalidOperationException("Storage:SeaweedFS:BaseUrl not configured.");
        client.BaseAddress = BaseAddress.Create(baseUrl);
      }).AddScriniumResilience(builder.Configuration, HttpResilience.StorageSection);

      // 4. Search - OpenSearch
      builder.Services.AddOpenSearch(builder.Configuration);

      // 5. Ingestion: the API only accepts uploads; the processing worker (src/Scrinium.Processing)
      // splits, renders and extracts them, so no rendering code runs in the API (ARCH-3).
      builder.Services.AddSingleton(TimeProvider.System);
      builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();
      builder.Services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();
      builder.Services.AddScoped<ISheetHierarchyService, SheetHierarchyService>();

      // 6. Reading bundles and renditions (root-ACL checks); a missing rendition is queued for the processing worker (RENDER-1)
      builder.Services.AddScoped<IRenditionRequestRepository, RenditionRequestRepository>();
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
      app.MapUploadEndpoints();
      app.MapStatusEndpoints();
      app.MapSearchEndpoints();
      app.MapBundleEndpoints();

      app.Run();
    }
  }
}