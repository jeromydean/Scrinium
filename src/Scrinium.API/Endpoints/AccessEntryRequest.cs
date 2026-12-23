namespace Scrinium.API.Endpoints;

/// <summary>One entry of <see cref="AccessUpdateRequest"/>.</summary>
/// <param name="PrincipalId">A user or group.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c>.</param>
public sealed record AccessEntryRequest(Guid? PrincipalId, string? Level);