using Scrinium.Core.Audit;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Audit;

namespace Scrinium.API.Audit;

/// <summary>
/// The origin of the API's work (AUDIT-0): the caller of the current request, with its OAuth client and its
/// address (after the trusted proxies, see <c>ForwardedHeadersSetup</c>); outside a request, or before a
/// principal is resolved, the API's own system actor.
/// </summary>
public sealed class HttpRequestOrigin : IRequestOrigin
{
  private readonly IHttpContextAccessor _httpContext;
  private readonly ICurrentPrincipal _principal;
  private readonly SystemRequestOrigin _system;

  /// <summary>Creates the origin.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public HttpRequestOrigin(IHttpContextAccessor httpContext, ICurrentPrincipal principal, SystemRequestOrigin system)
  {
    ArgumentNullException.ThrowIfNull(httpContext);
    ArgumentNullException.ThrowIfNull(principal);
    ArgumentNullException.ThrowIfNull(system);
    _httpContext = httpContext;
    _principal = principal;
    _system = system;
  }

  /// <inheritdoc />
  /// <exception cref="InvalidOperationException">The caller is neither a person nor a machine.</exception>
  public Task<Actor> GetActorAsync(CancellationToken ct = default)
  {
    if (!_principal.IsResolved)
    {
      return _system.GetActorAsync(ct);
    }

    ActorKind kind = _principal.Kind switch
    {
      PrincipalKind.User => ActorKind.User,
      PrincipalKind.Service => ActorKind.Service,
      _ => throw new InvalidOperationException($"A {_principal.Kind} principal can't make a request."),
    };
    string? address = _httpContext.HttpContext?.Connection.RemoteIpAddress?.ToString();
    return Task.FromResult(new Actor(_principal.PrincipalId, kind, _principal.ClientId, address));
  }
}