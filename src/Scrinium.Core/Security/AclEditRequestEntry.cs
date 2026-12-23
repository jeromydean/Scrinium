namespace Scrinium.Core.Security;

/// <summary>One entry a person sets on a bundle's ACL.</summary>
/// <param name="Token">The principal token.</param>
/// <param name="Level">The level to give it.</param>
public sealed record AclEditRequestEntry(string Token, AccessLevel Level);