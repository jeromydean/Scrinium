namespace Scrinium.Core.Security;

/// <summary>A group as a membership source reports it: the provider's id, and a name for display only.</summary>
/// <param name="ExternalId">The provider's group id.</param>
/// <param name="DisplayName">A name to show, or <c>null</c> when the source gives none (a groups claim holds only ids).</param>
public sealed record ExternalGroup(string ExternalId, string? DisplayName);