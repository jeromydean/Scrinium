using Microsoft.IdentityModel.JsonWebTokens;

namespace Scrinium.API.Authentication;

/// <summary>
/// Names the authentication schemes and picks one per request (SEC-3): one JWT bearer scheme per provider,
/// chosen by the token's <c>iss</c>, read without validating; that provider's scheme then validates everything.
/// </summary>
public static class ProviderSchemes
{
  /// <summary>The default scheme: a policy scheme that forwards to a provider's scheme.</summary>
  public const string Policy = "Scrinium";

  /// <summary>The scheme for a token whose issuer is not configured: it always fails (401).</summary>
  public const string UnknownIssuer = "UnknownIssuer";

  private const string BearerPrefix = "Bearer ";

  /// <summary>The JWT bearer scheme of the provider named <paramref name="providerName"/>.</summary>
  public static string For(string providerName)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
    return "Provider:" + providerName;
  }

  /// <summary>
  /// Returns the scheme for a request's <c>Authorization</c> header: the matching provider's for a token from
  /// a configured issuer, <see cref="UnknownIssuer"/> for any other bearer token (or one that isn't a JWT), and
  /// the first provider's when there is no bearer token (it answers the challenge with 401).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="providers"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="providers"/> is empty.</exception>
  public static string Select(string? authorization, IReadOnlyList<IdentityProviderOptions> providers)
  {
    ArgumentNullException.ThrowIfNull(providers);
    if (providers.Count == 0)
    {
      throw new ArgumentException("At least one provider is required.", nameof(providers));
    }

    if (authorization is null || !authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
    {
      return For(providers[0].Name);
    }

    string? issuer = ReadIssuer(authorization[BearerPrefix.Length..].Trim());
    IdentityProviderOptions? provider = issuer is null ? null : providers.FirstOrDefault(p => string.Equals(p.Issuer, issuer, StringComparison.Ordinal));
    return provider is null ? UnknownIssuer : For(provider.Name);
  }

  /// <summary>Returns the provider whose issuer is <paramref name="issuer"/>, or <c>null</c>.</summary>
  public static IdentityProviderOptions? FindByIssuer(string? issuer, IReadOnlyList<IdentityProviderOptions> providers)
  {
    ArgumentNullException.ThrowIfNull(providers);
    return issuer is null ? null : providers.FirstOrDefault(p => string.Equals(p.Issuer, issuer, StringComparison.Ordinal));
  }

  // Only routes the request: the chosen scheme validates the signature, issuer, audience and lifetime.
  private static string? ReadIssuer(string token)
  {
    try
    {
      JsonWebToken jwt = new(token);
      return jwt.TryGetPayloadValue("iss", out string? issuer) ? issuer : null;
    }
    catch (ArgumentException)
    {
      return null;
    }
  }
}