namespace Scrinium.Client.Api;

/// <summary>One entry of an ACL change: a person or group and the level to give it.</summary>
/// <param name="PrincipalId">The person or group.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c>.</param>
public sealed record AccessChange(Guid PrincipalId, string Level);