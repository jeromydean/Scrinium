using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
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

  // NOTE: these endpoints are intentionally not mapped in Program.cs yet: they do not
  // enforce ACLs (see PLAN.md). Map them only after access checks are added.
  private static async Task<IResult> CreateBundle(
      IBundleRepository repository,
      ScriniumDbContext dbContext,
      IOutboxRepository outboxRepository,
      CreateBundleRequest request,
      CancellationToken ct)
  {
    Bundle bundle = new Bundle(Identity.New(), request.Name);

    // Bundle row and outbox message must commit together (transactional outbox).
    using (IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct))
    {
      await repository.AddAsync(bundle, ct);
      await outboxRepository.AddAsync(new OutboxMessage(
          Identity.New(),
          OutboxMessageTypes.BundleIndexed,
          OutboxPayload.ForEntity(bundle.Id)), ct);
      await transaction.CommitAsync(ct);
    }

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