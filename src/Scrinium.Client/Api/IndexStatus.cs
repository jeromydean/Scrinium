namespace Scrinium.Client.Api;

/// <summary>How far the search index has caught up, as <c>GET /api/status/index</c> returns it (UI-29).</summary>
/// <param name="PendingChanges">Changes waiting for the search index.</param>
/// <param name="FailedChanges">Changes that could not be indexed; admins repair them (ADMIN-1).</param>
/// <param name="UpToDate"><c>true</c> when no change waits.</param>
/// <param name="NeedsRebuild"><c>true</c> when the index's mapping is out of date and new changes wait for an admin's rebuild (ADMIN-1).</param>
public sealed record IndexStatus(int PendingChanges, int FailedChanges, bool UpToDate, bool NeedsRebuild = false);