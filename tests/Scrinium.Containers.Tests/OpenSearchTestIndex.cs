namespace Scrinium.Containers.Tests;

/// <summary>One test class's own OpenSearch index name on the run's node; the index is created by the test (initializer).</summary>
public sealed class OpenSearchTestIndex
{
  /// <summary>Creates the handle.</summary>
  public OpenSearchTestIndex(Uri nodeUrl, string name)
  {
    ArgumentNullException.ThrowIfNull(nodeUrl);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    NodeUrl = nodeUrl;
    Name = name;
  }

  /// <summary>The node's base address, ending in <c>/</c>.</summary>
  public Uri NodeUrl { get; }

  /// <summary>The index name (lower case, unique per test class).</summary>
  public string Name { get; }

  /// <summary>A new client whose base address is the node; the caller disposes it.</summary>
  public HttpClient CreateClient() => new() { BaseAddress = NodeUrl };
}