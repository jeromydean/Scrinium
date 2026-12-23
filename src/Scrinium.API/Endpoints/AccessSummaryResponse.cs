namespace Scrinium.API.Endpoints;

/// <summary>
/// A bundle's ACL entries counted by kind, in the JSON of <c>GET /api/bundles/{bundleId}</c>. People with
/// Manage see the entries themselves (SEC-1); this summary has no names and no token values.
/// </summary>
/// <param name="People">Entries for single people.</param>
/// <param name="Groups">Entries for groups.</param>
/// <param name="Roles">Entries for roles.</param>
/// <param name="Other">Entries of any other kind.</param>
public sealed record AccessSummaryResponse(int People, int Groups, int Roles, int Other);