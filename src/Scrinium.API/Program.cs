using System;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Audit;
using Scrinium.API.Authentication;
using Scrinium.API.Endpoints;
using Scrinium.API.Health;
using Scrinium.API.Metadata;
using Scrinium.API.Network;
using Scrinium.Core.Audit;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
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

      // 0. Authentication - JWT bearer tokens from the configured OIDC providers (Keycloak in dev), resolved into principals (SEC-3)
      builder.Services.AddScriniumAuthentication(builder.Configuration);

      // Who did it and from where (AUDIT-0): the caller, or the API's own system actor outside a request;
      // X-Forwarded-For only from Network:KnownProxies.
      builder.Services.AddScriniumNetwork(builder.Configuration);
      builder.Services.AddHttpContextAccessor();
      builder.Services.AddSingleton(provider => new SystemRequestOrigin(provider.GetRequiredService<IServiceScopeFactory>(), SystemProcesses.Api, "Scrinium API"));
      builder.Services.AddScoped<IRequestOrigin, HttpRequestOrigin>();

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
      builder.Services.AddScoped<IPrincipalRepository, PrincipalRepository>();
      builder.Services.AddScoped<IRoleMappingRepository, RoleMappingRepository>();
      builder.Services.AddScoped<ITagRepository, TagRepository>();
      builder.Services.AddScoped<IAccessTagRepository, AccessTagRepository>();
      builder.Services.AddScoped<IDocumentTypeRepository, DocumentTypeRepository>();
      builder.Services.AddSingleton<ListNameCache>();
      builder.Services.AddScoped<IBundlePropertiesService, BundlePropertiesService>();
      builder.Services.AddScoped<ISearchIndexRebuildRepository, SearchIndexRebuildRepository>();
      builder.Services.AddScoped<ISearchRebuildSource, SearchRebuildSource>();
      builder.Services.AddScoped<SearchIndexRebuildRequester>();
      builder.Services.AddScoped<IAdminEventWriter, AdminEventWriter>();
      builder.Services.AddScoped<IBundleAccessService, BundleAccessService>();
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

      // 7. Health (ADMIN-1): the API's own checks, its heartbeat, the probes and the admin health page.
      ScriniumHealthChecks health = builder.Services.AddScriniumHealth(builder.Configuration, ServiceKind.Api, OutboxWorkerId.Create(Environment.MachineName, Guid.NewGuid()).Value)
        .AddPostgres(DependencyCheckNames.ReadyTag)
        .AddOpenSearch(OpenSearchServiceCollectionExtensions.Read(builder.Configuration).BaseUrl ?? string.Empty, DependencyCheckNames.ReadyTag)
        .AddBlobStorage(DependencyCheckNames.ReadyTag);
      foreach (IdentityProviderOptions provider in builder.Configuration.GetSection(ScriniumAuthenticationOptions.SectionName).Get<ScriniumAuthenticationOptions>()?.Providers ?? [])
      {
        health.AddIdentityProvider(provider.Name, provider.Issuer);
      }

      builder.Services.AddSingleton<DependencyCheckCache>();
      builder.Services.AddScoped<IOutboxAdminRepository, OutboxAdminRepository>();
      builder.Services.AddScoped<IProcessingQueueReader, ProcessingQueueRepository>();
      builder.Services.AddScoped<IDatabaseStatsReader, DatabaseStatsRepository>();
      builder.Services.AddScoped<IUploadStatsReader, UploadStatsRepository>();
      builder.Services.AddScoped<DeadLetterRetryService>();
      builder.Services.AddScoped<ISystemHealthService, SystemHealthService>();

      WebApplication app = builder.Build();

      // Configure the HTTP request pipeline. Forwarded headers first, so everything after sees the caller's address.
      app.UseForwardedHeaders();
      if (app.Environment.IsDevelopment())
      {
        app.UseSwagger();
        app.UseSwaggerUI();
      }

      app.UseHttpsRedirection();

      app.UseAuthentication();
      app.UseScriniumPrincipal();
      app.UseAuthorization();

      // Probes: anonymous, status only ("Healthy" or "Unhealthy"; slow counts as healthy). Live runs no check.
      app.MapHealthChecks("/health/live", HealthProbes.Options(_ => false)).AllowAnonymous();
      app.MapHealthChecks("/health/ready", HealthProbes.Options(check => check.Tags.Contains(DependencyCheckNames.ReadyTag))).AllowAnonymous();

      app.MapMeEndpoints();
      app.MapAdminHealthEndpoints();
      app.MapAdminSearchIndexEndpoints();
      app.MapAdminOutboxEndpoints();
      app.MapAdminProcessingEndpoints();
      app.MapAdminStatsEndpoints();
      app.MapDocumentEndpoints();
      app.MapUploadEndpoints();
      app.MapStatusEndpoints();
      app.MapSearchEndpoints();
      app.MapBundleEndpoints();
      app.MapSimilarEndpoints();
      app.MapRoleMappingEndpoints();
      app.MapAccessEndpoints();
      app.MapTagEndpoints();
      app.MapAccessTagEndpoints();
      app.MapDocumentTypeEndpoints();
      app.MapBundlePropertiesEndpoints();
      app.MapBundleBulkEndpoints();

      app.Run();
    }
  }
}