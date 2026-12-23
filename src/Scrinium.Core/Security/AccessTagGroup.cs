namespace Scrinium.Core.Security;

/// <summary>A group named by an Access tag's grants or delegation, with its display name.</summary>
/// <param name="Token">The group's principal token.</param>
/// <param name="Name">Its display name.</param>
public sealed record AccessTagGroup(string Token, string Name);