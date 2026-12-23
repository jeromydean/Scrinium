namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>PUT /api/admin/access-tags/{id}/delegates</c> (POC-5b): the tag's delegation, replacing the current one.</summary>
/// <param name="AddedBy">Groups that may add the tag without Manage; empty means only people with Manage.</param>
/// <param name="RemovedBy">Groups that may remove the tag without Manage; empty means only people with Manage.</param>
public sealed record AccessTagDelegatesRequest(IReadOnlyList<Guid>? AddedBy, IReadOnlyList<Guid>? RemovedBy);
