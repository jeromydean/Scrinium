using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Infrastructure.Health;

/// <summary>Registers the health checks and heartbeats of a process (ADMIN-1).</summary>
public static class HealthServiceCollectionExtensions
{
  /// <summary>
  /// Registers <see cref="HealthOptions"/> (section <see cref="HealthOptions.SectionName"/>), the heartbeat repository, <see cref="CurrentWork"/> and the
  /// <see cref="HeartbeatService"/> of this process, and ASP.NET Core's health checks. Add the process's checks to
  /// the returned builder. Needs a <see cref="TimeProvider"/> and the database context.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The app's configuration.</param>
  /// <param name="service">Which process this is.</param>
  /// <param name="instanceId">The process's id, as on the leases it takes.</param>
  /// <param name="prunesHeartbeats">Whether this process deletes old heartbeats (the Worker only).</param>
  /// <returns>The builder for the process's checks.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="instanceId"/> is blank.</exception>
  public static ScriniumHealthChecks AddScriniumHealth(
    this IServiceCollection services,
    IConfiguration configuration,
    ServiceKind service,
    string instanceId,
    bool prunesHeartbeats = false)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);
    ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);

    services.Configure<HealthOptions>(configuration.GetSection(HealthOptions.SectionName));
    services.AddSingleton(sp => new HeartbeatIdentity(
      service,
      instanceId,
      Environment.MachineName,
      HeartbeatIdentity.VersionOf(Assembly.GetEntryAssembly()),
      sp.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime,
      prunesHeartbeats));
    services.TryAddSingleton<CurrentWork>();
    services.AddScoped<IHeartbeatRepository, HeartbeatRepository>();
    services.AddHostedService<HeartbeatService>();
    HealthOptions options = configuration.GetSection(HealthOptions.SectionName).Get<HealthOptions>() ?? new HealthOptions();
    return new ScriniumHealthChecks(services.AddHealthChecks(), options.CheckTimeout);
  }
}