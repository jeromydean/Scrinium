using Microsoft.Extensions.Options;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>
/// At startup (POC-3 slice 2): creates the role principals that are missing, makes the configuration role
/// mappings match <c>Authentication:RoleMappings</c>, and fills <see cref="AccessDirectory"/>.
/// </summary>
public sealed partial class AccessSetupService : IHostedService
{
  private readonly IServiceScopeFactory _scopes;
  private readonly AccessDirectory _directory;
  private readonly IOptions<ScriniumAuthenticationOptions> _authentication;
  private readonly IOptions<AccessOptions> _access;
  private readonly ILogger<AccessSetupService> _logger;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AccessSetupService(IServiceScopeFactory scopes, AccessDirectory directory, IOptions<ScriniumAuthenticationOptions> authentication, IOptions<AccessOptions> access, ILogger<AccessSetupService> logger)
  {
    ArgumentNullException.ThrowIfNull(scopes);
    ArgumentNullException.ThrowIfNull(directory);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(access);
    ArgumentNullException.ThrowIfNull(logger);
    _scopes = scopes;
    _directory = directory;
    _authentication = authentication;
    _access = access;
    _logger = logger;
  }

  /// <inheritdoc />
  public async Task StartAsync(CancellationToken cancellationToken)
  {
    using (IServiceScope scope = _scopes.CreateScope())
    {
      IPrincipalRepository principals = scope.ServiceProvider.GetRequiredService<IPrincipalRepository>();
      IRoleMappingRepository mappings = scope.ServiceProvider.GetRequiredService<IRoleMappingRepository>();
      ScriniumAuthenticationOptions options = _authentication.Value;

      Dictionary<string, Identity> roleIds = new(StringComparer.Ordinal);
      foreach (RoleDefinition role in DefaultRoles.All)
      {
        Principal principal = await principals.ResolveRoleAsync(role.Key, role.DisplayName, cancellationToken);
        roleIds[role.Key] = principal.Id;
      }

      List<(Identity RoleId, Identity PrincipalId)> configured = [];
      foreach (RoleMappingOptions mapping in options.RoleMappings)
      {
        string issuer = IssuerOf(options, mapping.Provider);
        Principal target = string.IsNullOrWhiteSpace(mapping.GroupId)
          ? await principals.ResolveServiceAsync(issuer, mapping.ClientId!.Trim(), mapping.ClientId.Trim(), cancellationToken) // Validation requires one of the two.
          : await principals.ResolveGroupAsync(issuer, mapping.GroupId.Trim(), null, cancellationToken);
        foreach (string role in mapping.Roles)
        {
          // Validation rejects unknown roles.
          configured.Add((roleIds[DefaultRoles.Find(role)!.Key], target.Id));
        }
      }

      int changed = await mappings.SyncConfigurationAsync(configured.Distinct().ToList(), cancellationToken);

      Identity? defaultGroup = null;
      if (_access.Value.DefaultGroup is { } group && !string.IsNullOrWhiteSpace(group.GroupId))
      {
        defaultGroup = (await principals.ResolveGroupAsync(IssuerOf(options, group.Provider), group.GroupId.Trim(), null, cancellationToken)).Id;
      }

      Dictionary<Identity, Identity> serviceDefaults = [];
      foreach (ServiceDefaultOptions service in options.ServiceDefaults)
      {
        string issuer = IssuerOf(options, service.Provider);
        Principal client = await principals.ResolveServiceAsync(issuer, service.ClientId.Trim(), service.ClientId.Trim(), cancellationToken);
        Principal serviceGroup = await principals.ResolveGroupAsync(issuer, service.GroupId.Trim(), null, cancellationToken);
        serviceDefaults[client.Id] = serviceGroup.Id;
      }

      _directory.Set(roleIds.ToDictionary(e => e.Value, e => e.Key), defaultGroup, serviceDefaults);
      LogAccessReady(_logger, configured.Count, changed, defaultGroup is not null);
    }
  }

  /// <inheritdoc />
  public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

  private static string IssuerOf(ScriniumAuthenticationOptions options, string providerName) =>
    options.Providers.FirstOrDefault(p => string.Equals(p.Name, providerName.Trim(), StringComparison.OrdinalIgnoreCase))?.Issuer
      ?? throw new InvalidOperationException($"Provider '{providerName}' is not configured.");

  [LoggerMessage(Level = LogLevel.Information, Message = "Access ready: {Configured} configuration role mapping(s), {Changed} changed; default upload group set: {HasDefaultGroup}")]
  private static partial void LogAccessReady(ILogger logger, int configured, int changed, bool hasDefaultGroup);
}