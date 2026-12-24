using Microsoft.Extensions.Options;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps <c>GET /api/me</c> (POC-4, UI-33): who the caller is, their groups, their roles with the groups that give
/// them, and their permissions, so the client shows only what the caller may use and can explain why. Any signed-in
/// caller; the answer is about the caller only.
/// </summary>
public static class MeEndpoints
{
  /// <summary>Maps the endpoint.</summary>
  public static void MapMeEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/me", GetAsync).RequireAuthorization();
  }

  private static async Task<IResult> GetAsync(
    HttpContext context,
    ICurrentPrincipal caller,
    IPrincipalRepository principals,
    IRoleMappingRepository mappings,
    AccessDirectory access,
    IOptions<ScriniumAuthenticationOptions> authentication)
  {
    if (!caller.IsResolved)
    {
      return Results.Unauthorized();
    }

    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<Principal> known = await principals.GetByIdsAsync([caller.PrincipalId, .. MeResponse.GroupIdsOf(caller.Tokens)], ct);
    IReadOnlyList<RoleMapping> current = await mappings.ListAsync(ct);
    string? issuer = known.FirstOrDefault(p => p.Id == caller.PrincipalId)?.Issuer;
    string? provider = ProviderSchemes.FindByIssuer(issuer, authentication.Value.Providers)?.Name;
    return Results.Ok(MeResponse.From(caller, known, current, access.RoleKeyOf, provider));
  }
}