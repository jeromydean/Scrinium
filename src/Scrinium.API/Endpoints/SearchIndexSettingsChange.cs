namespace Scrinium.API.Endpoints;

/// <summary>The payload of a <c>SearchIndexSettingsChanged</c> event (ADMIN-1): the old and new values.</summary>
/// <param name="Index">The concrete index that changed.</param>
/// <param name="OldReplicas">Replicas before.</param>
/// <param name="NewReplicas">Replicas after.</param>
/// <param name="OldRefreshInterval">Refresh interval before.</param>
/// <param name="NewRefreshInterval">Refresh interval after.</param>
public sealed record SearchIndexSettingsChange(string Index, int OldReplicas, int NewReplicas, string OldRefreshInterval, string NewRefreshInterval);