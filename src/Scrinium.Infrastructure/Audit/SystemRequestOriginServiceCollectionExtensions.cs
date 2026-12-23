using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Audit;

/// <summary>Registers a background process's origin (AUDIT-0).</summary>
public static class SystemRequestOriginServiceCollectionExtensions
{
  /// <summary>
  /// Registers <see cref="SystemRequestOrigin"/> for the process as a singleton and as the
  /// <see cref="IRequestOrigin"/> of everything the process does. Needs an <see cref="IPrincipalRepository"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
  public static IServiceCollection AddSystemRequestOrigin(this IServiceCollection services, string clientId, string displayName)
  {
    ArgumentNullException.ThrowIfNull(services);
    services.AddSingleton(provider => new SystemRequestOrigin(provider.GetRequiredService<IServiceScopeFactory>(), clientId, displayName));
    services.AddSingleton<IRequestOrigin>(provider => provider.GetRequiredService<SystemRequestOrigin>());
    return services;
  }
}