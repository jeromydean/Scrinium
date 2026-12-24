using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>Registers the OpenSearch implementations of the search interfaces.</summary>
public static class OpenSearchServiceCollectionExtensions
{
  /// <summary>
  /// Registers <see cref="ISearchService"/>, <see cref="ISearchIndexAdmin"/>, <see cref="ISearchClusterReader"/> (and, with <paramref name="withIndexInitializer"/>,
  /// <see cref="ISearchSchemaInitializer"/>) as typed clients of the node in <see cref="OpenSearchOptions"/>,
  /// read from <paramref name="configuration"/>'s <see cref="OpenSearchOptions.SectionName"/> section,
  /// with the standard resilience of <see cref="HttpResilience.SearchSection"/>. Also registers the one
  /// <see cref="SearchActivity"/> the searches are recorded in (ADMIN-4).
  /// </summary>
  /// <param name="services">The service collection.</param>
  /// <param name="configuration">The app's configuration.</param>
  /// <param name="withIndexInitializer">Whether to register the index initializer too (only the Worker creates the index).</param>
  /// <returns><paramref name="services"/>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
  /// <exception cref="InvalidOperationException">The section has no <c>BaseUrl</c>, or its numbers are out of range.</exception>
  public static IServiceCollection AddOpenSearch(this IServiceCollection services, IConfiguration configuration, bool withIndexInitializer = false)
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(configuration);

    OpenSearchOptions options = Read(configuration);
    Uri baseAddress = BaseAddress.Create(options.BaseUrl ?? string.Empty);

    services.AddMetrics();
    services.TryAddSingleton(sp => new SearchActivity(ClockOf(sp), sp.GetRequiredService<IMeterFactory>()));
    services.AddHttpClient<ISearchService, OpenSearchSearchService>((client, sp) =>
    {
      client.BaseAddress = baseAddress;
      return new OpenSearchSearchService(client, options.Index, sp.GetRequiredService<SearchActivity>(), ClockOf(sp));
    }).AddScriniumResilience(configuration, HttpResilience.SearchSection);

    services.AddHttpClient<ISearchIndexAdmin, OpenSearchIndexAdmin>(client =>
    {
      client.BaseAddress = baseAddress;
      return new OpenSearchIndexAdmin(client, options.Index);
    }).AddScriniumResilience(configuration, HttpResilience.SearchSection);

    services.AddHttpClient<ISearchClusterReader, OpenSearchClusterReader>(client =>
    {
      client.BaseAddress = baseAddress;
      return new OpenSearchClusterReader(client, options.Index);
    }).AddScriniumResilience(configuration, HttpResilience.SearchSection);

    if (withIndexInitializer)
    {
      services.AddHttpClient<ISearchSchemaInitializer, OpenSearchIndexInitializer>((client, sp) =>
      {
        client.BaseAddress = baseAddress;
        return new OpenSearchIndexInitializer(client, options.Index, ClockOf(sp), options.Shards, options.Replicas);
      }).AddScriniumResilience(configuration, HttpResilience.SearchSection);
    }

    return services;
  }

  /// <summary>Reads and checks the <see cref="OpenSearchOptions.SectionName"/> section.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
  /// <exception cref="InvalidOperationException">The section has no <c>BaseUrl</c>, a blank <c>Index</c>, fewer than one shard or negative replicas.</exception>
  public static OpenSearchOptions Read(IConfiguration configuration)
  {
    ArgumentNullException.ThrowIfNull(configuration);

    IConfigurationSection section = configuration.GetSection(OpenSearchOptions.SectionName);
    OpenSearchOptions options = new()
    {
      BaseUrl = section["BaseUrl"],
      Index = section["Index"] ?? OpenSearchOptions.DefaultIndex,
      Shards = ReadInt(section, "Shards", 1),
      Replicas = ReadInt(section, "Replicas", 0),
    };

    if (string.IsNullOrWhiteSpace(options.BaseUrl))
    {
      throw new InvalidOperationException(OpenSearchOptions.SectionName + ":BaseUrl not configured.");
    }

    if (string.IsNullOrWhiteSpace(options.Index) || options.Shards < 1 || options.Replicas < 0)
    {
      throw new InvalidOperationException(OpenSearchOptions.SectionName + " needs a non-blank Index, at least 1 shard and no negative Replicas.");
    }

    return options;
  }

  private static TimeProvider ClockOf(IServiceProvider provider) => provider.GetService<TimeProvider>() ?? TimeProvider.System;

  private static int ReadInt(IConfigurationSection section, string key, int fallback)
  {
    string? text = section[key];
    if (text is null)
    {
      return fallback;
    }

    return int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value)
      ? value
      : throw new InvalidOperationException(OpenSearchOptions.SectionName + ":" + key + " is not a whole number.");
  }
}