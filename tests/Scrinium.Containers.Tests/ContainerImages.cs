namespace Scrinium.Containers.Tests;

/// <summary>
/// The images the container tests run. They must equal the dev stack's in <c>docker-compose.yml</c>
/// (<see cref="ContainerImagesTests"/> checks it): change both together.
/// </summary>
public static class ContainerImages
{
  /// <summary>The <c>postgres</c> service's image.</summary>
  public const string Postgres = "postgres:19-alpine";

  /// <summary>The <c>solr</c> service's image.</summary>
  public const string Solr = "solr:10.1";

  /// <summary>The <c>opensearch</c> service's image (SEARCH-12 spike, behind a compose profile).</summary>
  public const string OpenSearch = "opensearchproject/opensearch:3.10.1";

  /// <summary>The <c>seaweedfs</c> service's image.</summary>
  public const string SeaweedFs = "chrislusf/seaweedfs:4.58";

  /// <summary>The <c>gotenberg</c> service's image (CONV-1).</summary>
  public const string Gotenberg = "gotenberg/gotenberg:8.40.0";

  /// <summary>The <c>tika</c> service's image (ING-5; 4.x since OPS-6).</summary>
  public const string Tika = "apache/tika:4.3.0-full";
}