using Scrinium.Core.Security;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.API.Authentication;

/// <summary>Checks <see cref="ScriniumAuthenticationOptions"/> at startup: an invalid list stops the API.</summary>
public static class ScriniumAuthenticationValidation
{
  /// <summary>Returns every problem found; empty when the options are usable.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
  public static IReadOnlyList<string> Validate(ScriniumAuthenticationOptions options)
  {
    ArgumentNullException.ThrowIfNull(options);

    List<string> errors = [];
    if (options.Providers.Count == 0)
    {
      errors.Add("Authentication:Providers must list at least one identity provider.");
    }

    HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
    HashSet<string> issuers = new(StringComparer.Ordinal);
    for (int i = 0; i < options.Providers.Count; i++)
    {
      IdentityProviderOptions provider = options.Providers[i];
      string at = $"Authentication:Providers:{i}";
      if (string.IsNullOrWhiteSpace(provider.Name))
      {
        errors.Add($"{at}:Name must be set.");
      }
      else if (!names.Add(provider.Name))
      {
        errors.Add($"{at}:Name '{provider.Name}' is used twice.");
      }

      if (!Uri.TryCreate(provider.Issuer, UriKind.Absolute, out Uri? issuer) || (issuer.Scheme != Uri.UriSchemeHttps && issuer.Scheme != Uri.UriSchemeHttp))
      {
        errors.Add($"{at}:Issuer must be an absolute http(s) URL.");
      }
      else if (!issuers.Add(provider.Issuer))
      {
        errors.Add($"{at}:Issuer '{provider.Issuer}' is used twice.");
      }

      if (string.IsNullOrWhiteSpace(provider.Audience))
      {
        errors.Add($"{at}:Audience must be set.");
      }

      if (provider.SubjectClaims.Any(string.IsNullOrWhiteSpace))
      {
        errors.Add($"{at}:SubjectClaims cannot contain a blank claim.");
      }

      if (provider.SubjectClaims.Any(c => string.Equals(c, "email", StringComparison.OrdinalIgnoreCase) || string.Equals(c, provider.EmailClaim, StringComparison.OrdinalIgnoreCase)))
      {
        errors.Add($"{at}:SubjectClaims cannot use the email: it changes and can be reassigned.");
      }

      switch (provider.MembershipSource)
      {
        case MembershipSource.Claims:
          break;
        case MembershipSource.Keycloak:
          if (string.IsNullOrWhiteSpace(provider.Keycloak?.ClientId) || string.IsNullOrWhiteSpace(provider.Keycloak.ClientSecret))
          {
            errors.Add($"{at}:Keycloak:ClientId and ClientSecret must be set for the Keycloak membership source (the secret from user-secrets or the environment).");
          }

          if (!KeycloakRealm.IsRealmIssuer(provider.Issuer))
          {
            errors.Add($"{at}:Issuer must be a Keycloak realm URL (…/realms/<name>) for the Keycloak membership source.");
          }

          break;
        default:
          errors.Add($"{at}:MembershipSource must be Claims or Keycloak.");
          break;
      }
    }

    for (int i = 0; i < options.RoleMappings.Count; i++)
    {
      RoleMappingOptions mapping = options.RoleMappings[i];
      string at = $"Authentication:RoleMappings:{i}";
      IdentityProviderOptions? provider = FindProvider(options, mapping.Provider);
      if (provider is null)
      {
        errors.Add($"{at}:Provider '{mapping.Provider}' is not a configured provider.");
      }

      bool hasGroup = !string.IsNullOrWhiteSpace(mapping.GroupId);
      bool hasClient = !string.IsNullOrWhiteSpace(mapping.ClientId);
      if (hasGroup == hasClient)
      {
        errors.Add($"{at} must name exactly one of GroupId and ClientId.");
      }
      else if (hasClient && provider is not null && !provider.ServiceClients.Contains(mapping.ClientId!.Trim(), StringComparer.Ordinal))
      {
        errors.Add($"{at}:ClientId '{mapping.ClientId}' is not one of the provider's ServiceClients.");
      }

      if (mapping.Roles.Count == 0)
      {
        errors.Add($"{at}:Roles must list at least one role.");
      }

      foreach (string role in mapping.Roles)
      {
        RoleDefinition? known = DefaultRoles.Find(role);
        if (known is null)
        {
          errors.Add($"{at}:Roles names an unknown role '{role}' (known: {string.Join(", ", DefaultRoles.All.Select(r => r.Key))}).");
        }
        else if (known == DefaultRoles.User)
        {
          errors.Add($"{at}:Roles can't map '{role}': every signed-in person has it, and services never do.");
        }
      }
    }

    for (int i = 0; i < options.ServiceDefaults.Count; i++)
    {
      ServiceDefaultOptions service = options.ServiceDefaults[i];
      string at = $"Authentication:ServiceDefaults:{i}";
      IdentityProviderOptions? provider = FindProvider(options, service.Provider);
      if (provider is null)
      {
        errors.Add($"{at}:Provider '{service.Provider}' is not a configured provider.");
      }
      else if (!provider.ServiceClients.Contains(service.ClientId.Trim(), StringComparer.Ordinal))
      {
        errors.Add($"{at}:ClientId '{service.ClientId}' is not one of the provider's ServiceClients.");
      }

      if (string.IsNullOrWhiteSpace(service.GroupId))
      {
        errors.Add($"{at}:GroupId must be set.");
      }
    }

    return errors;
  }

  private static IdentityProviderOptions? FindProvider(ScriniumAuthenticationOptions options, string? name) =>
    options.Providers.FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
}