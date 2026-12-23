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

  /// <summary>The alias search and the indexer use (ADMIN-1); the concrete indexes behind it are named <c>&lt;alias&gt;-&lt;yyyyMMddHHmmss&gt;</c>.</summary>
  public string Index { get; set; } = DefaultIndex;

  /// <summary>Primary shards of the very first index (a rebuild picks its own; changing it needs a rebuild).</summary>
  public int Shards { get; set; } = 1;

  /// <summary>Replicas of each primary of the very first index (later changed on the live index). A single dev node can hold none.</summary>
  public int Replicas { get; set; }
}