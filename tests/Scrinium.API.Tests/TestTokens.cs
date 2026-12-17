using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Scrinium.API.Tests;

/// <summary>Builds signed access tokens shaped like the ones the dev Keycloak realm issues.</summary>
public static class TestTokens
{
  /// <summary>The issuer the dev realm puts in tokens requested from the host machine.</summary>
  public const string Issuer = "http://localhost:8180/realms/scrinium";

  /// <summary>The API's audience.</summary>
  public const string Audience = "scrinium-api";

  /// <summary>A fixed <c>sub</c> for the synthetic dev user.</summary>
  public const string DevUserSubject = "c3756dd4-0000-4000-8000-000000000001";

  // Fixed times instead of the real clock: valid from 2000 until 2099.
  private static readonly DateTime ValidFrom = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
  private static readonly DateTime ValidUntil = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

  /// <summary>Creates a fresh RS256 signing key (Keycloak signs with RS256).</summary>
  public static RsaSecurityKey CreateSigningKey()
  {
    return new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-signing-key" };
  }

  /// <summary>
  /// The claims of a real <c>get-dev-token.ps1</c> token for <c>devuser</c> (checked against the
  /// local Keycloak): <c>aud</c> is a single string, realm roles and groups arrive as JSON arrays,
  /// and the roles are repeated inside a nested <c>realm_access</c> object.
  /// </summary>
  public static Dictionary<string, object> DevUserClaims()
  {
    return new Dictionary<string, object>
    {
      ["sub"] = DevUserSubject,
      ["preferred_username"] = "devuser",
      ["azp"] = "scrinium-dev",
      ["typ"] = "Bearer",
      ["aud"] = Audience,
      ["role"] = new List<string> { "document:read", "user", "document:write" },
      ["department"] = new List<string> { "engineering" },
      ["realm_access"] = new Dictionary<string, object>
      {
        ["roles"] = new List<string> { "document:read", "user", "document:write" },
      },
    };
  }

  /// <summary>Signs <paramref name="claims"/> into a compact JWT.</summary>
  public static string Create(SecurityKey key, IDictionary<string, object> claims, bool expired = false)
  {
    DateTime notBefore = expired ? ValidFrom.AddDays(-2) : ValidFrom;
    DateTime expires = expired ? ValidFrom.AddDays(-1) : ValidUntil;

    SecurityTokenDescriptor descriptor = new()
    {
      Issuer = Issuer,
      Claims = claims,
      IssuedAt = notBefore,
      NotBefore = notBefore,
      Expires = expires,
      SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
    };

    return new JsonWebTokenHandler().CreateToken(descriptor);
  }
}