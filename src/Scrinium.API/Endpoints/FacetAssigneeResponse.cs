namespace Scrinium.API.Endpoints;

/// <summary>An assignee option's count, with the name to show (WORK-1).</summary>
/// <param name="PrincipalId">The user or group, the value of the <c>assignedTo</c> filter; <c>null</c> for "Unassigned".</param>
/// <param name="Kind"><c>user</c> or <c>group</c>; <c>null</c> for "Unassigned" and an unknown principal.</param>
/// <param name="DisplayName">Its name; empty for "Unassigned".</param>
/// <param name="IsMe">Whether it is the caller.</param>
/// <param name="IsMyGroup">Whether it is one of the caller's groups.</param>
/// <param name="Count">How many documents match with this assignee.</param>
public sealed record FacetAssigneeResponse(Guid? PrincipalId, string? Kind, string DisplayName, bool IsMe, bool IsMyGroup, long Count);