using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client;

/// <summary>Registers the client's services.</summary>
public static class ClientServiceCollectionExtensions
{
  /// <summary>How long one API call may take before it counts as unreachable.</summary>
  public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

  /// <summary>Adds the API client and the view models.</summary>
  /// <param name="services">The service collection.</param>
  /// <param name="apiBaseUrl">The API's base address (see <see cref="ClientArguments.Parse"/>).</param>
  /// <returns><paramref name="services"/>.</returns>
  public static IServiceCollection AddScriniumClient(this IServiceCollection services, Uri apiBaseUrl)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(apiBaseUrl);

    services.Configure<ScriniumClientOptions>(o => o.ApiBaseUrl = BaseAddress.Create(apiBaseUrl.ToString()));
    services.AddHttpClient<IScriniumApiClient, ScriniumApiClient>((provider, client) =>
    {
      client.BaseAddress = provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.ApiBaseUrl;
      client.Timeout = ApiTimeout;
    });
    services.AddTransient<MainWindowViewModel>();
    return services;
  }
}