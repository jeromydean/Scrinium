namespace Scrinium.Client.Api;

/// <summary>A bundle's ACL entries counted by kind, in <see cref="BundleDetails"/>. No names: those are for Manage (SEC-1).</summary>
/// <param name="Roles">Entries for roles.</param>
/// <param name="Departments">Entries for departments.</param>
/// <param name="People">Entries for single people.</param>
/// <param name="Other">Entries of any other kind.</param>
public sealed record AccessSummary(int Roles, int Departments, int People, int Other);