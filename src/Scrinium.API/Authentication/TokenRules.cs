using System.Security.Claims;
using System.Text.Json;

namespace Scrinium.API.Authentication;

/// <summary>
/// The token checks the JWT handler doesn't make (SEC-3): the subject from the provider's subject claims,
/// the tenant allowlist, refusing an Entra group overage, and telling machines from people. Pure, so it is
/// tested without a host.
/// </summary>
public static class TokenRules
{
  /// <summary>The claim naming the OAuth client a token was issued to.</summary>
  public const string ClientIdClaim = "azp";

  /// <summary>The Entra ID tenant claim.</summary>
  public const string TenantClaim = "tid";

  /// <summary>Entra ID sets this instead of listing groups when a user has too many (implicit flow).</summary>
  public const string HasGroupsClaim = "hasgroups";

  /// <summary>Entra ID's distributed-claims marker: groups left out of the token, to be fetched elsewhere.</summary>
  public const string ClaimNamesClaim = "_claim_names";

  /// <summary>What separates the values of several subject claims (<c>tid</c> + <c>oid</c>).</summary>
  public const string SubjectSeparator = "/";

  /// <summary>
  /// Returns why a validated token is still refused, or <c>null</c> when it is accepted: a subject claim is
  /// missing, the tenant isn't allowed, or the groups overflowed the token (an overage can't be trusted to
  /// be complete, and a partial group list could wrongly drop or keep access).
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static string? FindRejection(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    if (!IsService(claims, provider) && FindSubject(claims, provider) is null)
    {
      return "The token has no subject.";
    }

    if (provider.AllowedTenants.Count > 0)
    {
      string? tenant = First(claims, TenantClaim);
      if (tenant is null || !provider.AllowedTenants.Contains(tenant, StringComparer.OrdinalIgnoreCase))
      {
        return "The token's tenant is not allowed.";
      }
    }

    if (HasGroupOverage(claims, provider.EffectiveGroupsClaim))
    {
      return "The token's groups overflowed (group overage); configure the provider to send group ids, or a membership source.";
    }

    return null;
  }

  /// <summary>
  /// Returns the subject: the provider's subject claims' values joined by <see cref="SubjectSeparator"/>, or
  /// <c>null</c> when any of them is missing or blank.
  /// </summary>
  public static string? FindSubject(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    List<string> parts = [];
    foreach (string claim in provider.EffectiveSubjectClaims)
    {
      string? value = First(claims, claim);
      if (value is null)
      {
        return null;
      }

      parts.Add(value);
    }

    return string.Join(SubjectSeparator, parts);
  }

  /// <summary>Returns <c>true</c> when the token was issued to one of the provider's service clients.</summary>
  public static bool IsService(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    string? clientId = First(claims, ClientIdClaim);
    return clientId is not null && provider.ServiceClients.Contains(clientId, StringComparer.Ordinal);
  }

  /// <summary>Returns the token's client id (<c>azp</c>), or <c>null</c>.</summary>
  public static string? FindClientId(IReadOnlyCollection<Claim> claims)
  {
    ArgumentNullException.ThrowIfNull(claims);
    return First(claims, ClientIdClaim);
  }

  /// <summary>Returns the distinct non-blank values of the provider's groups claim, in token order.</summary>
  public static IReadOnlyList<string> FindGroupIds(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    string type = provider.EffectiveGroupsClaim;
    return claims
      .Where(c => c.Type == type)
      .Select(c => c.Value.Trim())
      .Where(v => v.Length > 0)
      .Distinct(StringComparer.Ordinal)
      .ToList();
  }

  /// <summary>Returns the first non-blank value of <paramref name="type"/>, trimmed, or <c>null</c>.</summary>
  public static string? First(IReadOnlyCollection<Claim> claims, string type)
  {
    ArgumentNullException.ThrowIfNull(claims);
    return claims.Where(c => c.Type == type).Select(c => c.Value.Trim()).FirstOrDefault(v => v.Length > 0);
  }

  private static bool HasGroupOverage(IReadOnlyCollection<Claim> claims, string groupsClaim)
  {
    if (claims.Any(c => c.Type == HasGroupsClaim && string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase)))
    {
      return true;
    }

    string? claimNames = First(claims, ClaimNamesClaim);
    if (claimNames is null)
    {
      return false;
    }

    // _claim_names is a JSON object naming the claims left out of the token, e.g. {"groups":"src1"}.
    try
    {
      using (JsonDocument document = JsonDocument.Parse(claimNames))
      {
        return document.RootElement.ValueKind != JsonValueKind.Object || document.RootElement.TryGetProperty(groupsClaim, out _);
      }
    }
    catch (JsonException)
    {
      return true;
    }
  }
}