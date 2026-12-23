using Scrinium.Core.Security;

namespace Scrinium.API.Authentication;

/// <summary>
/// One OIDC identity provider the API trusts (SEC-3), an entry of <see cref="ScriniumAuthenticationOptions.Providers"/>.
/// These are public values, except <see cref="Keycloak"/>'s secret, which comes from user-secrets or the environment.
/// </summary>
public sealed class IdentityProviderOptions
{
  /// <summary>The claim a subject is read from when <see cref="SubjectClaims"/> is empty.</summary>
  public const string DefaultSubjectClaim = "sub";

  /// <summary>The groups claim when <see cref="GroupsClaim"/> is empty.</summary>
  public const string DefaultGroupsClaim = "groups";

  /// <summary>A short unique name (the authentication scheme is derived from it), e.g. <c>keycloak</c>.</summary>
  public string Name { get; set; } = string.Empty;

  /// <summary>The issuer (<c>iss</c>) exactly as tokens carry it; its discovery document supplies the signing keys.</summary>
  public string Issuer { get; set; } = string.Empty;

  /// <summary>The audience (<c>aud</c>) a token must carry: the API's own.</summary>
  public string Audience { get; set; } = string.Empty;

  /// <summary>
  /// The claims that together identify a person, joined in this order; empty means <c>["sub"]</c>. Entra ID:
  /// <c>["tid", "oid"]</c>, because its <c>sub</c> differs per application. Never email.
  /// </summary>
  public List<string> SubjectClaims { get; set; } = [];

  /// <summary>The claim shown as the person's name (display only), e.g. <c>preferred_username</c> or <c>name</c>.</summary>
  public string DisplayNameClaim { get; set; } = "name";

  /// <summary>The claim holding the email (display only, never an identity).</summary>
  public string EmailClaim { get; set; } = "email";

  /// <summary>The claim holding group ids when <see cref="MembershipSource"/> is <see cref="Core.Security.MembershipSource.Claims"/>; empty means <c>groups</c>.</summary>
  public string GroupsClaim { get; set; } = string.Empty;

  /// <summary>Where group memberships come from: <c>Claims</c> or <c>Keycloak</c>.</summary>
  public MembershipSource MembershipSource { get; set; } = MembershipSource.Claims;

  /// <summary>Entra ID multi-tenant apps: the tenants (<c>tid</c>) allowed in; empty allows any tenant the provider admits.</summary>
  public List<string> AllowedTenants { get; set; } = [];

  /// <summary>The client ids (<c>azp</c>) that are machines (the Import service, workers), never people.</summary>
  public List<string> ServiceClients { get; set; } = [];

  /// <summary>The admin API client, when <see cref="MembershipSource"/> is <see cref="Core.Security.MembershipSource.Keycloak"/>.</summary>
  public KeycloakMembershipOptions? Keycloak { get; set; }

  /// <summary>The subject claims in effect.</summary>
  public IReadOnlyList<string> EffectiveSubjectClaims => SubjectClaims.Count > 0 ? SubjectClaims : [DefaultSubjectClaim];

  /// <summary>The groups claim in effect.</summary>
  public string EffectiveGroupsClaim => string.IsNullOrWhiteSpace(GroupsClaim) ? DefaultGroupsClaim : GroupsClaim;
}