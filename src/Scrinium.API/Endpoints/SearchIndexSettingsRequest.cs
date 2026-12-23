namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>PUT /api/admin/search-index/settings</c> (ADMIN-1).</summary>
/// <param name="Replicas">Replicas of each primary, 0 or more.</param>
/// <param name="RefreshInterval">How often new writes become searchable: a number with <c>ms</c>, <c>s</c> or <c>m</c>, or <c>-1</c> for never.</param>
public sealed record SearchIndexSettingsRequest(int Replicas, string RefreshInterval);