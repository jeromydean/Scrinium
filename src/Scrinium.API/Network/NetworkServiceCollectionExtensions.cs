using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;

namespace Scrinium.API.Network;

/// <summary>Registers how the API reads callers' addresses (AUDIT-0).</summary>
public static class NetworkServiceCollectionExtensions
{
  /// <summary>Binds <see cref="NetworkOptions"/> and applies <see cref="ForwardedHeadersSetup"/>; use with <c>app.UseForwardedHeaders()</c>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IServiceCollection AddScriniumNetwork(this IServiceCollection services, IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);
    services.AddOptions<NetworkOptions>().Bind(configuration.GetSection(NetworkOptions.SectionName));
    services.AddOptions<ForwardedHeadersOptions>()
      .Configure<IOptions<NetworkOptions>>((forwarded, network) => ForwardedHeadersSetup.Apply(forwarded, network.Value));
    return services;
  }
}