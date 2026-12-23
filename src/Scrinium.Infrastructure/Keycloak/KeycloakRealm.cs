namespace Scrinium.Infrastructure.Keycloak;

/// <summary>
/// A Keycloak realm whose group memberships are read through its admin API, and the client-credentials
/// client that may read them (only <c>view-users</c> of <c>realm-management</c>).
/// </summary>
/// <param name="Issuer">The realm's issuer, e.g. <c>http://localhost:8180/realms/scrinium</c>.</param>
/// <param name="ClientId">The membership client's id.</param>
/// <param name="ClientSecret">The membership client's secret, from user-secrets or the environment.</param>
public sealed record KeycloakRealm(string Issuer, string ClientId, string ClientSecret)
{
  private const string RealmsSegment = "/realms/";

  /// <summary>
  /// Returns <c>true</c> when <paramref name="issuer"/> is an absolute HTTP(S) URL ending in <c>/realms/{name}</c>,
  /// the only shape the admin API's address can be derived from.
  /// </summary>
  public static bool IsRealmIssuer(string? issuer) => TrySplit(issuer, out _, out _);

  /// <summary>The token endpoint the membership client signs in at.</summary>
  /// <exception cref="InvalidOperationException"><see cref="Issuer"/> is not a realm issuer.</exception>
  public Uri TokenEndpoint
  {
    get
    {
      Split(out Uri issuer, out _);
      return new Uri(issuer.AbsoluteUri.TrimEnd('/') + "/protocol/openid-connect/token");
    }
  }

  /// <summary>The admin API address of one page of a user's groups.</summary>
  /// <exception cref="InvalidOperationException"><see cref="Issuer"/> is not a realm issuer.</exception>
  public Uri UserGroupsEndpoint(string userId, int first, int max)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(userId);
    Split(out Uri issuer, out string realm);
    string root = issuer.GetLeftPart(UriPartial.Authority) + issuer.AbsolutePath[..issuer.AbsolutePath.IndexOf(RealmsSegment, StringComparison.Ordinal)];
    return new Uri(
      root + "/admin/realms/" + Uri.EscapeDataString(realm)
      + "/users/" + Uri.EscapeDataString(userId)
      + "/groups?briefRepresentation=true&first=" + first.ToString(System.Globalization.CultureInfo.InvariantCulture)
      + "&max=" + max.ToString(System.Globalization.CultureInfo.InvariantCulture));
  }

  private void Split(out Uri issuer, out string realm)
  {
    if (!TrySplit(Issuer, out Uri? parsed, out string? name))
    {
      throw new InvalidOperationException($"'{Issuer}' is not a Keycloak realm issuer (…/realms/<name>).");
    }

    issuer = parsed;
    realm = name;
  }

  private static bool TrySplit(string? issuer, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? realm)
  {
    uri = null;
    realm = null;
    if (!Uri.TryCreate(issuer, UriKind.Absolute, out Uri? parsed) || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
    {
      return false;
    }

    string path = parsed.AbsolutePath.TrimEnd('/');
    int at = path.LastIndexOf(RealmsSegment, StringComparison.Ordinal);
    if (at < 0)
    {
      return false;
    }

    string name = Uri.UnescapeDataString(path[(at + RealmsSegment.Length)..]);
    if (name.Length == 0 || name.Contains('/', StringComparison.Ordinal))
    {
      return false;
    }

    uri = parsed;
    realm = name;
    return true;
  }
}