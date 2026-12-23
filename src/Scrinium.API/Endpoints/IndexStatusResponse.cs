namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/status/index</c> (UI-29).</summary>
/// <param name="PendingChanges">Changes waiting for the search index.</param>
/// <param name="FailedChanges">Changes that could not be indexed (repaired by admins, ADMIN-1).</param>
/// <param name="UpToDate"><c>true</c> when no change waits.</param>
/// <param name="NeedsRebuild"><c>true</c> when the index's mapping is out of date: new changes wait for an admin's rebuild (ADMIN-1).</param>
public sealed record IndexStatusResponse(int PendingChanges, int FailedChanges, bool UpToDate, bool NeedsRebuild);