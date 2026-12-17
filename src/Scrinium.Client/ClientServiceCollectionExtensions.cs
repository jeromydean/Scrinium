using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client;

/// <summary>Registers the client's services.</summary>
public static class ClientServiceCollectionExtensions
{
  /// <summary>How long one API call may take before it counts as unreachable.</summary>
  public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

  /// <summary>
  /// Adds the API client (which sends the signed-in user's token), the authentication service and
  /// the view models. The host must also register an <see cref="ISignInFlow"/>.
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="settings">The settings from <see cref="ClientArguments.Parse"/>.</param>
  /// <returns><paramref name="services"/>.</returns>
  public static IServiceCollection AddScriniumClient(this IServiceCollection services, ClientSettings settings)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(settings);

    services.Configure<ScriniumClientOptions>(o =>
    {
      o.ApiBaseUrl = BaseAddress.Create(settings.ApiBaseUrl.ToString());
      o.Authority = settings.Authority;
    });
    services.TryAddSingleton(TimeProvider.System);
    services.AddSingleton<ITokenStore, InMemoryTokenStore>();
    services.AddSingleton<IAuthenticationService, AuthenticationService>();
    services.AddTransient<BearerTokenHandler>();
    services.AddHttpClient<IScriniumApiClient, ScriniumApiClient>((provider, client) =>
    {
      client.BaseAddress = provider.GetRequiredService<IOptions<ScriniumClientOptions>>().Value.ApiBaseUrl;
      client.Timeout = ApiTimeout;
    })
      .AddHttpMessageHandler<BearerTokenHandler>();
    services.AddTransient<MainWindowViewModel>();
    return services;
  }
}