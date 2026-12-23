using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Health;
using Scrinium.Infrastructure.Health.Checks;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Adds a process's dependency checks to ASP.NET Core's health checks (ADMIN-1), each under its
/// <see cref="DependencyCheckNames"/> name with <see cref="HealthOptions.CheckTimeout"/>. Made by
/// <see cref="HealthServiceCollectionExtensions.AddScriniumHealth"/>.
/// </summary>
public sealed class ScriniumHealthChecks
{
  private readonly IHealthChecksBuilder _checks;
  private readonly TimeSpan _timeout;

  /// <summary>Creates the builder.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="checks"/> is null.</exception>
  public ScriniumHealthChecks(IHealthChecksBuilder checks, TimeSpan timeout)
  {
    ArgumentNullException.ThrowIfNull(checks);
    _checks = checks;
    _timeout = timeout;
  }

  /// <summary>The services the checks are registered in.</summary>
  public IServiceCollection Services => _checks.Services;

  /// <summary>Adds the PostgreSQL check.</summary>
  public ScriniumHealthChecks AddPostgres(params string[] tags) => Add<PostgresCheck>(DependencyCheckNames.PostgreSql, tags);

  /// <summary>Adds the blob storage check (needs an <c>IStorageService</c>).</summary>
  public ScriniumHealthChecks AddBlobStorage(params string[] tags) => Add<BlobStorageCheck>(DependencyCheckNames.BlobStorage, tags);

  /// <summary>Adds the OpenSearch cluster check against the node <paramref name="baseUrl"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="baseUrl"/> isn't an absolute URL.</exception>
  public ScriniumHealthChecks AddOpenSearch(string baseUrl, params string[] tags)
  {
    Uri node = BaseAddress.Create(baseUrl);
    Services.AddHttpClient<OpenSearchCheck>(client => client.BaseAddress = node);
    return Add<OpenSearchCheck>(DependencyCheckNames.OpenSearch, tags);
  }

  /// <summary>Adds the Tika check against <paramref name="baseUrl"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="baseUrl"/> isn't an absolute URL.</exception>
  public ScriniumHealthChecks AddTika(string baseUrl)
  {
    Uri address = BaseAddress.Create(baseUrl);
    Services.AddHttpClient<TikaCheck>(client => client.BaseAddress = address);
    return Add<TikaCheck>(DependencyCheckNames.Tika, []);
  }

  /// <summary>Adds the Gotenberg check against <paramref name="baseUrl"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="baseUrl"/> isn't an absolute URL.</exception>
  public ScriniumHealthChecks AddGotenberg(string baseUrl)
  {
    Uri address = BaseAddress.Create(baseUrl);
    Services.AddHttpClient<GotenbergCheck>(client => client.BaseAddress = address);
    return Add<GotenbergCheck>(DependencyCheckNames.Gotenberg, []);
  }

  /// <summary>Adds the Worker's <c>LISTEN</c> connection check (needs a <c>PostgresNotifySignal</c>).</summary>
  public ScriniumHealthChecks AddNotifyListener() => Add<NotifyListenerCheck>(DependencyCheckNames.OutboxListener, []);

  /// <summary>Adds the search index mapping check (the Worker's <see cref="Search.SearchMappingState"/>, which must be registered).</summary>
  public ScriniumHealthChecks AddIndexMapping() => Add<IndexMappingCheck>(DependencyCheckNames.IndexMapping, []);

  /// <summary>Adds an identity provider check, with a named client of its own.</summary>
  /// <exception cref="ArgumentException"><paramref name="providerName"/> or <paramref name="issuer"/> is blank.</exception>
  public ScriniumHealthChecks AddIdentityProvider(string providerName, string issuer)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
    string name = DependencyCheckNames.IdentityProvider(providerName);
    Services.AddHttpClient(name);
    _checks.Add(new HealthCheckRegistration(
      name,
      sp => new IdentityProviderCheck(sp.GetRequiredService<IHttpClientFactory>().CreateClient(name), issuer),
      HealthStatus.Unhealthy,
      [],
      _timeout));
    return this;
  }

  private ScriniumHealthChecks Add<TCheck>(string name, string[] tags)
    where TCheck : class, IHealthCheck
  {
    _checks.AddCheck<TCheck>(name, HealthStatus.Unhealthy, tags, _timeout);
    return this;
  }
}