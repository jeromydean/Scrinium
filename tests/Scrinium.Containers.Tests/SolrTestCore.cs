using Scrinium.Infrastructure.Http;

namespace Scrinium.Containers.Tests;

/// <summary>One test class's own Solr core: an empty core from Solr's <c>_default</c> configset, with its own managed schema.</summary>
public sealed class SolrTestCore
{
  /// <summary>Creates the handle for a core that already exists.</summary>
  public SolrTestCore(Uri solrBaseUrl, string name)
  {
    ArgumentNullException.ThrowIfNull(solrBaseUrl);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Name = name;
    CoreUrl = BaseAddress.Create(new Uri(solrBaseUrl, Uri.EscapeDataString(name)).ToString());
  }

  /// <summary>The core's name.</summary>
  public string Name { get; }

  /// <summary>The core's base address, ending in <c>/</c>, as the Worker configures <c>Search:Solr:BaseUrl</c>.</summary>
  public Uri CoreUrl { get; }

  /// <summary>A new client whose base address is the core; the caller disposes it.</summary>
  public HttpClient CreateClient() => new() { BaseAddress = CoreUrl };
}