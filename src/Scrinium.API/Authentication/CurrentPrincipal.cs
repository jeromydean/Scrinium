using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>The request's <see cref="ICurrentPrincipal"/>, filled once by <see cref="CurrentPrincipalMiddleware"/>. Scoped.</summary>
public sealed class CurrentPrincipal : ICurrentPrincipal
{
  private static readonly IReadOnlySet<string> NoPermissions = new HashSet<string>();

  private ResolvedPrincipal? _resolved;

  /// <inheritdoc />
  public bool IsResolved => _resolved is not null;

  /// <inheritdoc />
  public Identity PrincipalId => Resolved.PrincipalId;

  /// <inheritdoc />
  public PrincipalKind Kind => Resolved.Kind;

  /// <inheritdoc />
  public IReadOnlyList<string> Tokens => _resolved?.Tokens ?? [];

  /// <inheritdoc />
  public IReadOnlySet<string> Permissions => _resolved?.Permissions ?? NoPermissions;

  /// <inheritdoc />
  public DateTimeOffset ResolvedAt => Resolved.ResolvedAt;

  /// <inheritdoc />
  public string? ClientId { get; private set; }

  private ResolvedPrincipal Resolved => _resolved ?? throw new InvalidOperationException("No principal was resolved for this request.");

  /// <summary>Sets the caller; once per request.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="resolved"/> is null.</exception>
  /// <exception cref="InvalidOperationException">The caller was already set.</exception>
  public void Set(ResolvedPrincipal resolved, string? clientId)
  {
    ArgumentNullException.ThrowIfNull(resolved);
    if (_resolved is not null)
    {
      throw new InvalidOperationException("The principal was already resolved for this request.");
    }

    _resolved = resolved;
    ClientId = clientId;
  }
}