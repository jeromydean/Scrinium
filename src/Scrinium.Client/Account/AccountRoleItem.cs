namespace Scrinium.Client.Account;

/// <summary>A row of "My roles" in "My account" (UI-33).</summary>
/// <param name="Name">The role's name.</param>
/// <param name="ThroughText">"through scrinium-users", or empty when no current mapping explains the role.</param>
public sealed record AccountRoleItem(string Name, string ThroughText);