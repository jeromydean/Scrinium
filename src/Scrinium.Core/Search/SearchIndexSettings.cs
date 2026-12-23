namespace Scrinium.Core.Search;

/// <summary>The live search index's concrete name and settings (ADMIN-1).</summary>
/// <param name="Index">The concrete index behind the alias.</param>
/// <param name="Shards">Primary shards (fixed; a rebuild changes them).</param>
/// <param name="Replicas">Replicas of each primary.</param>
/// <param name="RefreshInterval">How often new writes become searchable, e.g. <c>1s</c>.</param>
/// <param name="CreatedAt">When the index was created (UTC), when OpenSearch says.</param>
public sealed record SearchIndexSettings(string Index, int Shards, int Replicas, string RefreshInterval, DateTime? CreatedAt);