using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/bundles/{id}/assignees</c> (WORK-1): the users and groups a document can be assigned to, each with whether
/// they may be able to open it. It needs Write on the document; the access list itself stays with Manage.
/// </summary>
public static class BundleAssigneeEndpoints
{
  /// <summary>The largest allowed <c>limit</c>.</summary>
  public const int MaxLimit = 50;

  /// <summary>How many are listed when <c>limit</c> isn't given.</summary>
  public const int DefaultLimit = 20;

  /// <summary>The 400 detail for a bad <c>limit</c>.</summary>
  public const string BadLimitDetail = "limit must be 1 to 50.";

  /// <summary>Maps the endpoint.</summary>
  public static void MapBundleAssigneeEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/bundles/{bundleId:guid}/assignees", ListAsync).RequireAuthorization();
  }

  private static async Task<IResult> ListAsync(HttpContext context, ICurrentPrincipal caller, IBundleRepository bundles, IPrincipalRepository principals, Guid bundleId, string? query, int? limit)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    int take = limit ?? DefaultLimit;
    if (take is < 1 or > MaxLimit)
    {
      return Results.Problem(BadLimitDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    Bundle? bundle = (await bundles.GetByIdsAsync([Identity.FromGuid(bundleId)], ct)).SingleOrDefault();
    AccessLevel? level = bundle is null ? null : AccessDecision.LevelFor(bundle.AccessEntries, caller.Tokens);
    if (bundle is null || level is null)
    {
      return Results.Problem(BundleEndpoints.BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    if (!AccessDecision.Allows(level, AccessLevel.Write))
    {
      return Results.Problem(TagChangePolicy.ReadOnlyReason, statusCode: StatusCodes.Status403Forbidden);
    }

    IReadOnlyList<Principal> found = await principals.SearchAsync(query, [PrincipalKind.User, PrincipalKind.Group], take, ct);
    if (string.IsNullOrWhiteSpace(query) && caller.PrincipalId is Identity callerId && found.All(p => p.Id != callerId))
    {
      // The first names by the alphabet may not have the caller, whom the picker lists first ("Assign to me").
      IReadOnlyList<Principal> self = await principals.GetByIdsAsync([callerId], ct);
      found = [.. self.Where(p => p.Kind == PrincipalKind.User), .. found.Take(take - 1)];
    }

    IReadOnlyDictionary<Identity, IReadOnlyList<Identity>> groups =
      await principals.GetGroupIdsForAsync(found.Where(p => p.Kind == PrincipalKind.User).Select(p => p.Id).ToList(), ct);
    return Results.Ok(found
      .Select(p => new AssigneeChoiceResponse(
        p.Id.Value,
        AccessLevelNames.Of(p.Kind),
        BundleWorkResponses.NameOf(p),
        p.Id == caller.PrincipalId,
        AssigneeAccess.MayOpen(bundle.AllowedAccessTokens, p, groups.GetValueOrDefault(p.Id) ?? [])))
      .ToList());
  }
}