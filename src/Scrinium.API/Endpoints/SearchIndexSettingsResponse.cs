namespace Scrinium.API.Endpoints;

/// <summary>The answer of <c>PUT /api/admin/search-index/settings</c> (ADMIN-1).</summary>
/// <param name="Index">The concrete index that changed.</param>
/// <param name="Replicas">Its replicas now.</param>
/// <param name="RefreshInterval">Its refresh interval now.</param>
/// <param name="Warning">Set when the cluster can't place every replica and will stay yellow.</param>
public sealed record SearchIndexSettingsResponse(string Index, int Replicas, string RefreshInterval, string? Warning);