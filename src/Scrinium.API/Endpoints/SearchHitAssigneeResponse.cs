namespace Scrinium.API.Endpoints;

/// <summary>The user or group a search hit is assigned to (WORK-1).</summary>
/// <param name="Id">The principal's id.</param>
/// <param name="Kind"><c>user</c> or <c>group</c>.</param>
/// <param name="DisplayName">Its name.</param>
public sealed record SearchHitAssigneeResponse(Guid Id, string Kind, string DisplayName);