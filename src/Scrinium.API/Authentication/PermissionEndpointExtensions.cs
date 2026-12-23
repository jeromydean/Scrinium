using Microsoft.AspNetCore.Authorization;

namespace Scrinium.API.Authentication;

/// <summary>Requires permissions on endpoints (POC-3 slice 2).</summary>
public static class PermissionEndpointExtensions
{
  /// <summary>Requires a signed-in caller holding any of <paramref name="anyOf"/>: 401 without a token, 403 without the permission.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, params string[] anyOf)
    where TBuilder : IEndpointConventionBuilder
  {
    ArgumentNullException.ThrowIfNull(builder);
    ArgumentNullException.ThrowIfNull(anyOf);
    AuthorizationPolicy policy = new AuthorizationPolicyBuilder()
      .RequireAuthenticatedUser()
      .AddRequirements(new PermissionRequirement(anyOf))
      .Build();
    return builder.RequireAuthorization(policy);
  }
}