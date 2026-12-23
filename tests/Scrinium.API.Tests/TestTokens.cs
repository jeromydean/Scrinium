using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Scrinium.API.Tests;

/// <summary>Builds signed access tokens shaped like the ones the dev Keycloak realm issues.</summary>
public static class TestTokens
{
  /// <summary>The issuer the dev realm puts in tokens requested from the host machine.</summary>
  public const string Issuer = "http://localhost:8180/realms/scrinium";

  /// <summary>An issuer no provider is configured for.</summary>
  public const string UnknownIssuer = "https://idp.example.test/realms/elsewhere";

  /// <summary>The API's audience.</summary>
  public const string Audience = "scrinium-api";

  /// <summary>The test provider's name (its scheme is <c>Provider:test</c>).</summary>
  public const string ProviderName = "test";

  /// <summary>A fixed <c>sub</c> for the synthetic dev user.</summary>
  public const string DevUserSubject = "c3756dd4-0000-4000-8000-000000000001";

  /// <summary>A fixed <c>sub</c> for a second synthetic user.</summary>
  public const string OtherUserSubject = "c3756dd4-0000-4000-8000-000000000002";

  /// <summary>The provider's id of the group the dev user is in (the test provider reads groups from claims).</summary>
  public const string StaffGroupId = "57aff000-0000-4000-8000-0000000000aa";

  /// <summary>The provider's id of the group the test configuration maps to Contributor.</summary>
  public const string ContributorsGroupId = "c0471b00-0000-4000-8000-0000000000aa";

  /// <summary>The provider's id of the group the test configuration maps to System and Access administrator.</summary>
  public const string AdminsGroupId = "ad415000-0000-4000-8000-0000000000aa";

  /// <summary>The provider's id of the Import service's default group in the test configuration.</summary>
  public const string ImportsGroupId = "1a907000-0000-4000-8000-0000000000aa";

  /// <summary>The client id of the dev tools' password-grant client.</summary>
  public const string DevClientId = "scrinium-dev";

  // Fixed times instead of the real clock: valid from 2000 until 2099.
  private static readonly DateTime ValidFrom = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
  private static readonly DateTime ValidUntil = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

  /// <summary>Creates a fresh RS256 signing key (Keycloak signs with RS256).</summary>
  public static RsaSecurityKey CreateSigningKey()
  {
    return new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-signing-key" };
  }

  /// <summary>Creates a fresh P-256 key for ES256 tokens.</summary>
  public static ECDsaSecurityKey CreateEcSigningKey()
  {
    return new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-ec-signing-key" };
  }

  /// <summary>
  /// The claims of a token for the synthetic dev user: <c>aud</c> is a single string, and <c>groups</c> a
  /// JSON array of group ids. A fresh <c>jti</c> each time, like every real token.
  /// </summary>
  public static Dictionary<string, object> DevUserClaims() => UserClaims(DevUserSubject, "user", [StaffGroupId, ContributorsGroupId]);

  /// <summary>The claims of a token for a user with <paramref name="subject"/> in <paramref name="groupIds"/>.</summary>
  public static Dictionary<string, object> UserClaims(string subject, string username, IReadOnlyList<string> groupIds)
  {
    return new Dictionary<string, object>
    {
      ["sub"] = subject,
      ["jti"] = Guid.NewGuid().ToString(),
      ["preferred_username"] = username,
      ["email"] = username + "@example.test",
      ["azp"] = DevClientId,
      ["typ"] = "Bearer",
      ["aud"] = Audience,
      ["groups"] = groupIds.ToList(),
    };
  }

  /// <summary>
  /// The claims of a client-credentials token for the machine client <paramref name="clientId"/>: Keycloak gives
  /// its service account a <c>sub</c>, and the client id is in <c>azp</c>.
  /// </summary>
  public static Dictionary<string, object> ServiceClaims(string clientId)
  {
    return new Dictionary<string, object>
    {
      ["sub"] = "service-account-" + clientId,
      ["jti"] = Guid.NewGuid().ToString(),
      ["azp"] = clientId,
      ["typ"] = "Bearer",
      ["aud"] = Audience,
    };
  }

  /// <summary>Signs <paramref name="claims"/> into a compact JWT.</summary>
  public static string Create(SecurityKey key, IDictionary<string, object> claims, bool expired = false, string issuer = Issuer, string algorithm = SecurityAlgorithms.RsaSha256)
  {
    DateTime notBefore = expired ? ValidFrom.AddDays(-2) : ValidFrom;
    DateTime expires = expired ? ValidFrom.AddDays(-1) : ValidUntil;

    SecurityTokenDescriptor descriptor = new()
    {
      Issuer = issuer,
      Claims = claims,
      IssuedAt = notBefore,
      NotBefore = notBefore,
      Expires = expires,
      SigningCredentials = new SigningCredentials(key, algorithm),
    };

    return new JsonWebTokenHandler().CreateToken(descriptor);
  }

  /// <summary>Signs <paramref name="claims"/> into a compact JWT that has no <c>exp</c> (nor <c>iat</c> or <c>nbf</c>).</summary>
  public static string CreateWithoutExpiry(SecurityKey key, IDictionary<string, object> claims)
  {
    SecurityTokenDescriptor descriptor = new()
    {
      Issuer = Issuer,
      Claims = claims,
      SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
    };

    return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
  }
}