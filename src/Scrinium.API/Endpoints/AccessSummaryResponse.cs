namespace Scrinium.API.Endpoints;

/// <summary>
/// A bundle's ACL entries counted by kind, in the JSON of <c>GET /api/bundles/{bundleId}</c>. People with
/// Manage will see the entries themselves (SEC-1); this summary has no names and no token values.
/// </summary>
/// <param name="Roles">Entries for roles.</param>
/// <param name="Departments">Entries for departments.</param>
/// <param name="People">Entries for single people.</param>
/// <param name="Other">Entries of any other kind.</param>
public sealed record AccessSummaryResponse(int Roles, int Departments, int People, int Other);