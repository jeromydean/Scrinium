namespace Scrinium.Core.Security;

/// <summary>One of Scrinium's roles: its key (the role principal's external id), its name and its permissions.</summary>
/// <param name="Key">The stable key, e.g. <c>contributor</c>.</param>
/// <param name="DisplayName">The name shown to people, e.g. "Contributor".</param>
/// <param name="Permissions">What the role allows (see <see cref="Security.Permissions"/>).</param>
public sealed record RoleDefinition(string Key, string DisplayName, IReadOnlySet<string> Permissions);