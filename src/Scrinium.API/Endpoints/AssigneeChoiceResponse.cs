namespace Scrinium.API.Endpoints;

/// <summary>A user or group a document can be assigned to, as <c>GET /api/bundles/{id}/assignees</c> lists it (WORK-1).</summary>
/// <param name="Id">The principal.</param>
/// <param name="Kind"><c>user</c> or <c>group</c>.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="IsMe">Whether it is the caller.</param>
/// <param name="MayOpen">Whether they, or one of their groups as of their last sign-in, are on the document's access list.</param>
public sealed record AssigneeChoiceResponse(Guid Id, string Kind, string DisplayName, bool IsMe, bool MayOpen);