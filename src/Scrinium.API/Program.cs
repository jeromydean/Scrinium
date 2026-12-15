using System;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search.Solr;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Storage.SeaweedFS;

public partial class Program
{
  private static void Main(string[] args)
  {
    WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

    // Add services to the container.
    builder.Services.AddOpenApi();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();

    // 1. Persistence - PostgreSQL
    string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
      ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

    builder.Services.AddDbContext<ScriniumDbContext>(options =>
      options.UseNpgsql(connectionString));

    // 2. Repositories
    builder.Services.AddScoped<IBundleRepository, BundleRepository>();
    builder.Services.AddScoped<ISheetRepository, SheetRepository>();

    // 3. Storage - SeaweedFS
    builder.Services.AddHttpClient<IStorageService, SeaweedFSStorageService>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Storage:SeaweedFS:BaseUrl")
        ?? throw new InvalidOperationException("Storage:SeaweedFS:BaseUrl not configured.");
      client.BaseAddress = new Uri(baseUrl);
    });

    // 4. Search - Solr
    builder.Services.AddHttpClient<ISearchService, SolrSearchService>(client =>
    {
      string baseUrl = builder.Configuration.GetValue<string>("Search:Solr:BaseUrl")
        ?? throw new InvalidOperationException("Search:Solr:BaseUrl not configured.");
      client.BaseAddress = new Uri(baseUrl);
    });

    // 5. Ingestion
    builder.Services.AddScoped<IDocumentIngestionService, DocumentIngestionService>();

    WebApplication app = builder.Build();

    // Configure the HTTP request pipeline.
    if (app.Environment.IsDevelopment())
    {
      app.UseSwagger();
      app.UseSwaggerUI();
    }

    app.UseHttpsRedirection();

    app.MapGet("/weatherforecast", () =>
    {
      IEnumerable<WeatherForecast> forecast = Enumerable.Range(1, 5).Select(index =>
          new WeatherForecast
          (
              DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
              Random.Shared.Next(-20, 55)
          ));
      return forecast;
    })
    .WithName("GetWeatherForecast");

    app.MapDocumentEndpoints();

    app.Run();
  }
}

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary = "Sunny")
{
  public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
