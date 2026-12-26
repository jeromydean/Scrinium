namespace Scrinium.API.Endpoints;

/// <summary>The user or group a bundle is assigned to (WORK-1).</summary>
/// <param name="Id">The principal's id, the value of the search's <c>assignedTo</c> filter.</param>
/// <param name="Kind"><c>user</c> or <c>group</c>.</param>
/// <param name="DisplayName">Its name.</param>
/// <param name="IsMe">Whether it is the caller.</param>
/// <param name="MayOpen">
/// Whether they, or one of their groups as of their last sign-in, are on the access list. <c>null</c> when the caller may not know:
/// it needs Write on the document.
/// </param>
public sealed record BundleAssigneeResponse(Guid Id, string Kind, string DisplayName, bool IsMe, bool? MayOpen);