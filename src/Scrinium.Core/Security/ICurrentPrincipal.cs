using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// The caller of the current request, resolved from a validated access token into an internal principal
/// (SEC-3). Unauthenticated requests have no principal.
/// </summary>
public interface ICurrentPrincipal
{
  /// <summary><c>true</c> once a validated token was resolved into a principal.</summary>
  bool IsResolved { get; }

  /// <summary>The caller's principal id (a user or a service).</summary>
  /// <exception cref="InvalidOperationException">No principal was resolved.</exception>
  Identity PrincipalId { get; }

  /// <summary>Whether the caller is a person (<see cref="PrincipalKind.User"/>) or a machine (<see cref="PrincipalKind.Service"/>).</summary>
  /// <exception cref="InvalidOperationException">No principal was resolved.</exception>
  PrincipalKind Kind { get; }

  /// <summary>
  /// The caller's internal tokens: their own user token and each group's and role's. Empty for a service,
  /// which never appears on an ACL.
  /// </summary>
  IReadOnlyList<string> Tokens { get; }

  /// <summary>The permissions of the caller's roles (see <c>Permissions</c>).</summary>
  IReadOnlySet<string> Permissions { get; }

  /// <summary>
  /// When the caller's token was resolved into groups and roles (UTC). Every request with the same token has the
  /// same time; a renewed token gets a new one (UI-33).
  /// </summary>
  /// <exception cref="InvalidOperationException">No principal was resolved.</exception>
  DateTimeOffset ResolvedAt { get; }

  /// <summary>The OAuth client the token was issued to (<c>azp</c>), or <c>null</c> when the token has none.</summary>
  string? ClientId { get; }
}