namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>Where the search index lives. Bound from the <c>Search:OpenSearch</c> configuration section.</summary>
public sealed class OpenSearchOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Search:OpenSearch";

  /// <summary>The default index name.</summary>
  public const string DefaultIndex = "scrinium";

  /// <summary>The node's URL, e.g. <c>http://localhost:9200/</c>. Required.</summary>
  public string? BaseUrl { get; set; }

  /// <summary>The index name.</summary>
  public string Index { get; set; } = DefaultIndex;

  /// <summary>Primary shards when the index is created (fixed afterwards; changing it needs a rebuild).</summary>
  public int Shards { get; set; } = 1;

  /// <summary>Replicas of each primary when the index is created. A single dev node can hold none.</summary>
  public int Replicas { get; set; }
}