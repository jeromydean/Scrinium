using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A user, group, role or service known to Scrinium, with an internal id (SEC-3). Users and services map
/// from (issuer, subject or client id), groups from (issuer, group id), roles from their key. ACLs and the
/// search index hold only <see cref="PrincipalTokens"/> built from <see cref="Id"/>, never a provider value.
/// </summary>
public sealed class Principal
{
  /// <summary>The maximum stored length of <see cref="Issuer"/>.</summary>
  public const int MaxIssuerLength = 500;

  /// <summary>The maximum stored length of <see cref="ExternalId"/>.</summary>
  public const int MaxExternalIdLength = 255;

  /// <summary>The maximum stored length of <see cref="DisplayName"/>.</summary>
  public const int MaxDisplayNameLength = 200;

  /// <summary>The maximum stored length of <see cref="Email"/>.</summary>
  public const int MaxEmailLength = 320;

  private Principal() { }

  /// <summary>The internal id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>What the principal stands for.</summary>
  public PrincipalKind Kind { get; private set; }

  /// <summary>The provider's issuer; <c>null</c> for roles and for Scrinium's own system services.</summary>
  public string? Issuer { get; private set; }

  /// <summary>The subject, group id or client id at the provider; the role's key for roles.</summary>
  public string ExternalId { get; private set; } = string.Empty;

  /// <summary>A name to show; never used to decide access.</summary>
  public string DisplayName { get; private set; } = string.Empty;

  /// <summary>The user's email, for display only (never an identity); <c>null</c> for other kinds.</summary>
  public string? Email { get; private set; }

  /// <summary>When the principal was first seen.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>When the principal last signed in (users and services) or was last reported (groups).</summary>
  public DateTimeOffset LastSeenAt { get; private set; }

  /// <summary>Creates a principal.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  /// <exception cref="ArgumentException">
  /// <paramref name="externalId"/> is blank or too long, <paramref name="issuer"/> is missing for a provider
  /// kind or present for a role, or a value is too long.
  /// </exception>
  public static Principal Create(Identity id, PrincipalKind kind, string? issuer, string externalId, string? displayName, string? email, DateTimeOffset at)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
    if (externalId.Length > MaxExternalIdLength)
    {
      throw new ArgumentException($"The external id cannot be longer than {MaxExternalIdLength} characters.", nameof(externalId));
    }

    if (kind is PrincipalKind.User or PrincipalKind.Group && string.IsNullOrWhiteSpace(issuer))
    {
      throw new ArgumentException("Users and groups come from a provider: the issuer is required.", nameof(issuer));
    }

    if (kind == PrincipalKind.Role && issuer is not null)
    {
      throw new ArgumentException("Roles are Scrinium's own: they have no issuer.", nameof(issuer));
    }

    if (issuer is not null && issuer.Length > MaxIssuerLength)
    {
      throw new ArgumentException($"The issuer cannot be longer than {MaxIssuerLength} characters.", nameof(issuer));
    }

    Principal principal = new()
    {
      Id = id,
      Kind = kind,
      Issuer = issuer,
      ExternalId = externalId,
      CreatedAt = at,
      LastSeenAt = at,
    };
    principal.Update(displayName, email, at);
    return principal;
  }

  /// <summary>
  /// Records a visit: the display name and email as the provider now reports them (blank keeps the stored
  /// name; too long is cut), and <see cref="LastSeenAt"/>.
  /// </summary>
  public void Update(string? displayName, string? email, DateTimeOffset at)
  {
    string? name = Clip(displayName, MaxDisplayNameLength);
    DisplayName = name ?? (DisplayName.Length > 0 ? DisplayName : Clip(ExternalId, MaxDisplayNameLength)!);
    Email = Kind == PrincipalKind.User ? Clip(email, MaxEmailLength) : null;
    if (at > LastSeenAt)
    {
      LastSeenAt = at;
    }
  }

  private static string? Clip(string? value, int maxLength)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    string trimmed = value.Trim();
    return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
  }
}