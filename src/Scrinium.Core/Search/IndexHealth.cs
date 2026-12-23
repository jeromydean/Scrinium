namespace Scrinium.Core.Search;

/// <summary>OpenSearch's health colour of an index or the cluster, best first (ADMIN-1).</summary>
public enum IndexHealth
{
  /// <summary>Every primary and replica is placed.</summary>
  Green = 0,

  /// <summary>Every primary is placed, some replicas aren't.</summary>
  Yellow = 1,

  /// <summary>A primary isn't placed: some documents can't be searched.</summary>
  Red = 2,
}