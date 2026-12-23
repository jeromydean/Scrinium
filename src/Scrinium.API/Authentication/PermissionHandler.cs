using Microsoft.AspNetCore.Authorization;
using Scrinium.Core.Security;

namespace Scrinium.API.Authentication;

/// <summary>Checks a <see cref="PermissionRequirement"/> against <see cref="ICurrentPrincipal.Permissions"/>; never role names.</summary>
public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
  private readonly ICurrentPrincipal _caller;

  /// <summary>Creates the handler.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="caller"/> is null.</exception>
  public PermissionHandler(ICurrentPrincipal caller)
  {
    ArgumentNullException.ThrowIfNull(caller);
    _caller = caller;
  }

  /// <inheritdoc />
  protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(requirement);
    if (_caller.IsResolved && requirement.AnyOf.Any(_caller.Permissions.Contains))
    {
      context.Succeed(requirement);
    }

    return Task.CompletedTask;
  }
}