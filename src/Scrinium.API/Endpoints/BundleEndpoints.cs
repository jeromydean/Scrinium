using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Endpoints;

public static class BundleEndpoints
{
  public static void MapBundleEndpoints(this IEndpointRouteBuilder app)
  {
    RouteGroupBuilder group = app.MapGroup("/api/bundles");

    group.MapPost("/", CreateBundle);
    group.MapGet("/", GetAllBundles);
    group.MapGet("/{id}", GetBundle);
    group.MapDelete("/{id}", DeleteBundle);
  }

  private static async Task<IResult> CreateBundle(
      IBundleRepository repository,
      ScriniumDbContext dbContext,
      IOutboxRepository outboxRepository,
      CreateBundleRequest request)
  {
    Bundle bundle = new Bundle(Identity.New(), request.Name);

    await repository.AddAsync(bundle);

    // Record in Outbox for Solr synchronization
    await outboxRepository.AddAsync(new OutboxMessage(
        Identity.New(),
        "BundleCreated",
        $"{{ \"id\": \"{bundle.Id}\", \"name\": \"{bundle.Name}\" }}"
    ));

    return Results.Created($"/api/bundles/{bundle.Id}", bundle);
  }

  private static async Task<IResult> GetAllBundles(IBundleRepository repository)
  {
    IEnumerable<Bundle> bundles = await repository.GetAllAsync();
    return Results.Ok(bundles);
  }

  private static async Task<IResult> GetBundle(
      IBundleRepository repository,
      Identity id)
  {
    Bundle? bundle = await repository.GetWithSheetsAsync(id);
    return bundle is not null ? Results.Ok(bundle) : Results.NotFound();
  }

  private static async Task<IResult> DeleteBundle(
      IBundleRepository repository,
      Identity id)
  {
    await repository.DeleteAsync(id);
    return Results.NoContent();
  }
}

public record CreateBundleRequest(string Name);