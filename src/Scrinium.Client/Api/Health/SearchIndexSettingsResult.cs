namespace Scrinium.Client.Api.Health;

/// <summary>What <c>PUT /api/admin/search-index/settings</c> returns (ADMIN-1).</summary>
/// <param name="Index">The index changed.</param>
/// <param name="Replicas">Its replicas now.</param>
/// <param name="RefreshInterval">Its refresh interval now.</param>
/// <param name="Warning">Why the cluster can't place every replica, or <c>null</c>.</param>
public sealed record SearchIndexSettingsResult(string Index, int Replicas, string RefreshInterval, string? Warning);